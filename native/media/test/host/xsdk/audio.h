// xsdk's audio for the PC (native/media/test): the same calls, over a pretend device in host.c that takes a frame every
// 256 samples at 48 kHz and keeps what it took.
#ifndef XSDK_AUDIO_H
#define XSDK_AUDIO_H

#include "xsdk/kernel.h"

enum {
	XSDK_AUDIO_CHANNELS = 6,
	XSDK_AUDIO_FRAME_SAMPLES = 256,
	XSDK_AUDIO_RATE_HZ = 48000,
	XSDK_AUDIO_FRAME_FLOATS = XSDK_AUDIO_CHANNELS * XSDK_AUDIO_FRAME_SAMPLES,
};
enum {
	XSDK_AUDIO_FRONT_LEFT,
	XSDK_AUDIO_FRONT_RIGHT,
	XSDK_AUDIO_CENTER,
	XSDK_AUDIO_LOW_FREQUENCY,
	XSDK_AUDIO_BACK_LEFT,
	XSDK_AUDIO_BACK_RIGHT,
};

typedef struct {
	uint32_t played, silent, fewest_queued, longest_wait_us;
} XsdkAudioStats;

NTSTATUS xsdk_audio_open(uint32_t frames_ahead);
NTSTATUS xsdk_audio_next_frame(uint32_t timeout_ms, float **frame);
void xsdk_audio_queue_frame(void);
void xsdk_audio_stats(XsdkAudioStats *stats);
NTSTATUS xsdk_audio_close(void);

#endif
