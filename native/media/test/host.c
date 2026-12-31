// What adk_media.c has from xsdk and the DLL's runtime on the console, for the PC: an audio device that plays in real
// time to nowhere, keeping the last seconds of what it played, and the log to stderr.
#include <errno.h>
#include <pthread.h>
#include <stdarg.h>
#include <stdbool.h>
#include <stdio.h>
#include <string.h>
#include <time.h>

#include "gpu_video.h"
#include "host.h"
#include "runtime.h"
#include "xsdk/audio.h"
#include "xsdk/log.h"

enum { FRAMES = 8 };

static pthread_mutex_t lock = PTHREAD_MUTEX_INITIALIZER;
static pthread_cond_t changed = PTHREAD_COND_INITIALIZER;
static pthread_t device;
static bool open, started;
static float frames[FRAMES][XSDK_AUDIO_FRAME_FLOATS];
static int head, count;
static XsdkAudioStats stats;
static float heard[HEARD_SAMPLES];
static int64_t heard_count;

static void add_ns(struct timespec *t, long ns)
{
	t->tv_nsec += ns;
	t->tv_sec += t->tv_nsec / 1000000000;
	t->tv_nsec %= 1000000000;
}

static void *device_main(void *arg)
{
	(void)arg;
	struct timespec at;
	clock_gettime(CLOCK_MONOTONIC, &at);
	pthread_mutex_lock(&lock);
	while (open) {
		pthread_mutex_unlock(&lock);
		add_ns(&at, 1000000000LL * XSDK_AUDIO_FRAME_SAMPLES / XSDK_AUDIO_RATE_HZ);
		clock_nanosleep(CLOCK_MONOTONIC, TIMER_ABSTIME, &at, NULL);
		pthread_mutex_lock(&lock);
		if (count) {
			for (int i = 0; i < XSDK_AUDIO_FRAME_SAMPLES; i++)
				heard[heard_count++ % HEARD_SAMPLES] =
					frames[head][i] + frames[head][2 * XSDK_AUDIO_FRAME_SAMPLES + i];
			head = (head + 1) % FRAMES;
			count--;
			stats.played++;
			pthread_cond_broadcast(&changed);
		} else if (started) {
			stats.silent++;
		}
	}
	pthread_mutex_unlock(&lock);
	return NULL;
}

NTSTATUS xsdk_audio_open(uint32_t frames_ahead)
{
	(void)frames_ahead;
	pthread_mutex_lock(&lock);
	if (open) {
		pthread_mutex_unlock(&lock);
		fprintf(stderr, "host: the audio is open already\n");
		return STATUS_INVALID_HANDLE;
	}
	open = true;
	started = false;
	head = count = 0;
	memset(&stats, 0, sizeof(stats));
	pthread_mutex_unlock(&lock);
	pthread_create(&device, NULL, device_main, NULL);
	return STATUS_SUCCESS;
}

NTSTATUS xsdk_audio_next_frame(uint32_t timeout_ms, float **frame)
{
	struct timespec until;
	clock_gettime(CLOCK_MONOTONIC, &until);
	add_ns(&until, (long)timeout_ms * 1000000);
	NTSTATUS status = STATUS_SUCCESS;
	pthread_mutex_lock(&lock);
	while (open && count == FRAMES && status == STATUS_SUCCESS)
		if (pthread_cond_clockwait(&changed, &lock, CLOCK_MONOTONIC, &until) == ETIMEDOUT)
			status = STATUS_IO_TIMEOUT;
	if (!open)
		status = STATUS_INVALID_HANDLE;
	*frame = frames[(head + count) % FRAMES];
	pthread_mutex_unlock(&lock);
	return status;
}

void xsdk_audio_queue_frame(void)
{
	pthread_mutex_lock(&lock);
	count++;
	started = true;
	pthread_mutex_unlock(&lock);
}

void xsdk_audio_stats(XsdkAudioStats *out)
{
	pthread_mutex_lock(&lock);
	*out = stats;
	pthread_mutex_unlock(&lock);
}

NTSTATUS xsdk_audio_close(void)
{
	pthread_mutex_lock(&lock);
	open = false;
	pthread_cond_broadcast(&changed);
	pthread_mutex_unlock(&lock);
	pthread_join(device, NULL);
	return STATUS_SUCCESS;
}

int host_heard(float *out, int samples)
{
	pthread_mutex_lock(&lock);
	const int n = heard_count < samples ? (int)heard_count : samples;
	for (int i = 0; i < n; i++)
		out[i] = heard[(heard_count - n + i) % HEARD_SAMPLES];
	pthread_mutex_unlock(&lock);
	return n;
}

void xsdk_log_write(const char *format, ...)
{
	va_list args;
	va_start(args, format);
	vfprintf(stderr, format, args);
	va_end(args);
	fputc('\n', stderr);
}

int32_t adk_media_runtime_start(uint32_t heap_bytes, void (*sink)(const char *line))
{
	(void)heap_bytes;
	(void)sink;
	return 0;
}

// The PC has room enough.
uint32_t adk_media_runtime_free_bytes(void)
{
	return UINT32_MAX;
}

// No GPU here: the player decodes on the CPU.
bool adk_gpu_set(const void *table)
{
	(void)table;
	return false;
}

GpuVideo *adk_gpu_video_open(AVCodecContext *context)
{
	(void)context;
	return NULL;
}

int adk_gpu_video_wait(GpuVideo *video, const AVFrame *frame)
{
	(void)video;
	(void)frame;
	return 0;
}

int adk_gpu_video_refused(GpuVideo *video)
{
	(void)video;
	return 0;
}

void adk_gpu_video_close(GpuVideo *video)
{
	(void)video;
}

bool adk_gpu_video_frame(const AVFrame *frame, GpuFrame *out)
{
	(void)frame;
	(void)out;
	return false;
}
