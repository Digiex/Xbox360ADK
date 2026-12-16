#ifndef ADK_MEDIA_RUNTIME_H
#define ADK_MEDIA_RUNTIME_H

#include <stdint.h>

// Sets up the C runtime (runtime.c) once: a heap of up to heap_bytes reserved, the locks, pthreads, the C library's
// per-thread state and the constructors. Log lines go to sink, which may be NULL. 0, or the NTSTATUS that failed.
int32_t adk_media_runtime_start(uint32_t heap_bytes, void (*sink)(const char *line));

// The memory the title has free; 0 when the kernel doesn't say.
uint32_t adk_media_runtime_free_bytes(void);

#endif
