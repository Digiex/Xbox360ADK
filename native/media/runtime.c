// The C runtime adkmedia.dll runs FFmpeg on: what xsdk's title start sets up (xsdk src/start.c), set up instead by
// adk_media_init, as a DLL has no start of its own. The title that loads it is an xsdk title too, the ADK's .NET host,
// with an xsdk of its own: the two share the process but nothing else. Each has its own locks, pthread records (in
// TLS slots of its own) and heap. This heap is bounded, as the host's grows into all the title's free memory at its
// first growth (xsdk src/sbrk.c); FFmpeg's large blocks, its frames, are mapped apart and given back as they're freed.
// This is the runtime Https360's src/runtime.c sets up for https360.dll, with the log sent to the host's.
#include <errno.h>
#include <stdarg.h>
#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>
#include <stdio.h>
#include <sys/types.h>
#include <time.h>

#include "runtime.h"
#include "xsdk/kernel.h"
#include "xsdk/log.h"

enum {
	HEAP_COMMIT_BYTES = 64 * 1024,
	LOG_LINE_BYTES = 512,
};

// xsdk's start-up pieces (xsdk src/lock_private.h, pthread_private.h, reent_private.h). Not xsdk_microcode_init: its
// lock is for GPU shaders, which nothing here loads.
void xsdk_lock_init(void);
void xsdk_pthread_init(void);
void xsdk_reent_init(void);

// Bounds that adkmedia.ld defines.
extern void (*__preinit_array_start[])(void);
extern void (*__preinit_array_end[])(void);
extern void (*__init_array_start[])(void);
extern void (*__init_array_end[])(void);

// __cxa_atexit names the image by this. Defined here, so xsdk's start.o, which wants a main, isn't linked.
void *__dso_handle = &__dso_handle;

void *sbrk(ptrdiff_t increment);
// newlib's malloc maps blocks of 256 KB and more apart through these (xsdk tools/toolchain/newlib-xsdk.patch).
void *__xsdk_heap_map(size_t size_bytes);
int __xsdk_heap_unmap(void *base);

static uintptr_t heap_base;
static uintptr_t heap_end;
static uintptr_t heap_break;
static uintptr_t heap_committed;
// MEM_LARGE_PAGES where the heap is in the 64 KB pages' range; commits there need it too.
static uint32_t heap_pages;
static int started;

static NTSTATUS reserve_heap(uint32_t size_bytes)
{
	size_bytes = (size_bytes + HEAP_COMMIT_BYTES - 1) & ~(uint32_t)(HEAP_COMMIT_BYTES - 1);
	void *base = NULL;
	NTSTATUS status = NtAllocateVirtualMemory(&base, &size_bytes, MEM_RESERVE, PAGE_READWRITE, 0);
	if (!NT_SUCCESS(status)) {
		// The 4 KB pages' range has the app's C heap, as large as the title's memory, and .NET's: after a while in an app
		// it can have no free piece this large. The 64 KB pages' range, 1 GB, is nearly empty.
		base = NULL;
		heap_pages = MEM_LARGE_PAGES;
		status = NtAllocateVirtualMemory(&base, &size_bytes, MEM_RESERVE | MEM_LARGE_PAGES, PAGE_READWRITE, 0);
	}
	if (!NT_SUCCESS(status))
		return status;
	heap_base = (uintptr_t)base;
	heap_end = heap_base + size_bytes;
	heap_break = heap_base;
	heap_committed = heap_base;
	return status;
}

// As xsdk's sbrk, in the room adk_media_init reserved; the pages above the break are given back as it falls.
void *sbrk(ptrdiff_t increment)
{
	if (!heap_base || (increment > 0 && (uintptr_t)increment > heap_end - heap_break)) {
		errno = ENOMEM;
		return (void *)-1;
	}
	if (increment < 0 && 0 - (uintptr_t)increment > heap_break - heap_base) {
		errno = EINVAL;
		return (void *)-1;
	}
	const uintptr_t new_break = heap_break + increment;
	if (new_break > heap_committed) {
		void *base = (void *)heap_committed;
		uint32_t bytes = (new_break - heap_committed + HEAP_COMMIT_BYTES - 1) & ~(uint32_t)(HEAP_COMMIT_BYTES - 1);
		if (!NT_SUCCESS(NtAllocateVirtualMemory(&base, &bytes, MEM_COMMIT | heap_pages, PAGE_READWRITE, 0))) {
			errno = ENOMEM;
			return (void *)-1;
		}
		heap_committed += bytes;
	}
	const uintptr_t kept_end = (new_break + HEAP_COMMIT_BYTES - 1) & ~(uintptr_t)(HEAP_COMMIT_BYTES - 1);
	if (kept_end < heap_committed) {
		void *base = (void *)kept_end;
		uint32_t bytes = heap_committed - kept_end;
		if (NT_SUCCESS(NtFreeVirtualMemory(&base, &bytes, MEM_DECOMMIT, 0)))
			heap_committed = kept_end;
	}
	void *old_break = (void *)heap_break;
	heap_break = new_break;
	return old_break;
}

// A large block mapped apart, as xsdk's (xsdk src/sbrk.c): committed pages come zeroed, which calloc counts on, and
// free gives the whole region back. Defined here with sbrk, so xsdk's sbrk.o, which has all three, isn't linked.
void *__xsdk_heap_map(size_t size_bytes)
{
	void *base = NULL;
	uint32_t bytes = size_bytes;
	const NTSTATUS status = NtAllocateVirtualMemory(&base, &bytes, MEM_RESERVE | MEM_COMMIT, PAGE_READWRITE, 0);
	if (!NT_SUCCESS(status)) {
		xsdk_log_write(
			"adkmedia: NtAllocateVirtualMemory(%u KB) failed: 0x%08X", (unsigned)(bytes >> 10), (unsigned)status);
		return NULL;
	}
	return base;
}

int __xsdk_heap_unmap(void *base)
{
	uint32_t bytes = 0;
	const NTSTATUS status = NtFreeVirtualMemory(&base, &bytes, MEM_RELEASE, 0);
	if (!NT_SUCCESS(status)) {
		xsdk_log_write("adkmedia: NtFreeVirtualMemory(release) failed: 0x%08X", (unsigned)status);
		return -1;
	}
	return 0;
}

// The log. xsdk's (xsdk src/log.c) would create <title>.log afresh, the file the host already writes, so the lines go
// to the host's log through the sink adk_media_init was given instead, or nowhere without one. stdout and stderr end
// here too (xsdk src/file.c). Each of log.o's functions is defined, so log.o isn't linked.
static void (*log_sink)(const char *line);

void xsdk_log_write(const char *format, ...)
{
	void (*const sink)(const char *) = log_sink;
	if (!sink)
		return;
	char line[LOG_LINE_BYTES];
	va_list args;
	va_start(args, format);
	(void)vsnprintf(line, sizeof line, format, args);
	va_end(args);
	sink(line);
}

// Bytes written to stdout or stderr, a line a call: the host's log ends each line itself.
void xsdk_log_write_bytes(const char *bytes, size_t length_bytes)
{
	while (length_bytes && (bytes[length_bytes - 1] == '\n' || bytes[length_bytes - 1] == '\r'))
		length_bytes--;
	if (length_bytes)
		xsdk_log_write("%.*s", (int)(length_bytes < LOG_LINE_BYTES ? length_bytes : LOG_LINE_BYTES - 1), bytes);
}

NTSTATUS xsdk_log_open(void)
{
	return STATUS_SUCCESS;
}

void xsdk_log_close(void)
{
}

bool xsdk_log_set_dbgprint(bool on)
{
	(void)on;
	return false;
}

const char *xsdk_log_path(void)
{
	return NULL;
}

uint32_t adk_media_runtime_free_bytes(void)
{
	// The kernel counts 4 KB pages, whatever the pages' own size.
	enum { PAGE_BYTES = 4096 };
	MM_QUERY_STATISTICS_RESULT statistics = { .size = sizeof(statistics) };
	return NT_SUCCESS(MmQueryStatistics(&statistics)) ? statistics.title.available_pages * PAGE_BYTES : 0;
}

int32_t adk_media_runtime_start(uint32_t heap_bytes, void (*sink)(const char *line))
{
	if (started)
		return 0;
	log_sink = sink;
	const NTSTATUS status = reserve_heap(heap_bytes);
	if (!NT_SUCCESS(status)) {
		xsdk_log_write("adkmedia: reserving a heap of %u MB failed: 0x%08X", (unsigned)(heap_bytes >> 20),
			(unsigned)status);
		return status;
	}
	xsdk_lock_init();
	xsdk_pthread_init();
	xsdk_reent_init();
	// No time zone, which xsdk's start sets (xsdk src/system.c): FFmpeg keeps its times without one.
	for (void (**function)(void) = __preinit_array_start; function < __preinit_array_end; function++)
		(*function)();
	for (void (**function)(void) = __init_array_start; function < __init_array_end; function++)
		(*function)();
	started = 1;
	xsdk_log_write("adkmedia: started, a heap of up to %u MB at 0x%08X", (unsigned)((heap_end - heap_base) >> 20),
		(unsigned)heap_base);
	return 0;
}

// newlib's exit and abort end in these. xsdk's take the title back to the dashboard (xsdk src/exit.c), and the title
// here is the app, so a fatal error in the DLL parks the thread it happened on instead, and the log says why.
enum {
	PROCESS_ID = 1,
};

void _exit(int status)
{
	xsdk_log_write("adkmedia: exit %d; this thread stops here", status);
	for (;;) {
		struct timespec hour = { .tv_sec = 3600 };
		(void)nanosleep(&hour, NULL);
	}
}

pid_t getpid(void)
{
	return PROCESS_ID;
}

int kill(pid_t pid, int signal)
{
	if (pid != PROCESS_ID) {
		errno = ESRCH;
		return -1;
	}
	xsdk_log_write("adkmedia: signal %d", signal);
	_exit(128 + signal);
}

// The loader calls this as DllMain, as the DLL loads and unloads and as each thread starts and ends (xsdk
// docs/GUIDE.md, "DLLs"). Nothing starts here: the app calls adk_media_init, outside the loader.
uint32_t adk_media_dll_main(void *module, uint32_t reason, void *reserved)
{
	(void)module;
	(void)reason;
	(void)reserved;
	return 1;
}
