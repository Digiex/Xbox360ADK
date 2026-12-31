// H.264 video decoded on the console's GPU (FFmpeg-xenon's xsdk/gpu), for adk_media.c: progressive 8-bit 4:2:0, which is
// nearly every file. The decoder's threads read the bitstream, the GPU makes the samples, and the frames are linear
// textures in memory both see, which the app draws where they lie. The PC's build has none of it (test/host.c).
#ifndef ADK_GPU_VIDEO_H
#define ADK_GPU_VIDEO_H

#include <stdbool.h>
#include <stdint.h>

#include "libavcodec/avcodec.h"

typedef struct GpuVideo GpuVideo;

// A frame of the GPU's: where its planes begin with their borders, and what's in a plane before the picture's first sample.
typedef struct {
	uint8_t *planes[3];
	int pitch[2];     // luma's and chroma's, bytes
	int rows[2];
	int border[2];    // samples left of the picture, and rows above it
} GpuFrame;

// The host's table (adk_gpu.h); false when it's of another version.
bool adk_gpu_set(const void *table);
bool adk_gpu_ready(void);
void adk_gpu_lock(void *opaque);
void adk_gpu_unlock(void *opaque);

// Before avcodec_open2: the context decodes on the GPU, with thread_count threads set; NULL when it can't, and nothing is
// changed.
GpuVideo *adk_gpu_video_open(AVCodecContext *context);
// Until the frame's samples are made: 0, or an AVERROR for one that's damaged.
int adk_gpu_video_wait(GpuVideo *video, const AVFrame *frame);
// Why the stream has to be decoded on the CPU after all, or 0.
int adk_gpu_video_refused(GpuVideo *video);
// After avcodec_free_context. Its frames stay good until they're let go.
void adk_gpu_video_close(GpuVideo *video);
// Whether a frame is the GPU's, any player's, and where its planes are then.
bool adk_gpu_video_frame(const AVFrame *frame, GpuFrame *out);

#endif
