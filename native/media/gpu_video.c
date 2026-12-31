#include "gpu_video.h"

#include <pthread.h>
#include <stdlib.h>

#include "libavutil/avutil.h"
#include "libavutil/pixdesc.h"
#include "xsdk/gpu/h264_queue.h"
#include "xsdk/log.h"

enum {
	// Of the threads the decoder has, the queue's own runs here: it makes the GPU's lists (FFmpeg-xenon's xsdk/README.md).
	QUEUE_HARDWARE_THREAD = 5,
	// Pictures parsed and not yet made, past those the decoder's threads are on.
	PICTURES_WAITING = 2,
};

struct GpuVideo {
	H264Queue queue;
	GpuVideo *next;
};

// Every queue with frames that may still be shown, the closed ones among them.
static pthread_mutex_t videos_lock = PTHREAD_MUTEX_INITIALIZER;
static GpuVideo *videos;

static void closed(void *opaque)
{
	GpuVideo *const video = opaque;
	pthread_mutex_lock(&videos_lock);
	for (GpuVideo **link = &videos; *link; link = &(*link)->next) {
		if (*link == video) {
			*link = video->next;
			break;
		}
	}
	pthread_mutex_unlock(&videos_lock);
	free(video);
}

GpuVideo *adk_gpu_video_open(AVCodecContext *c)
{
	if (!adk_gpu_ready() || c->codec_id != AV_CODEC_ID_H264 || c->width <= 0 || c->height <= 0 ||
		(c->pix_fmt != AV_PIX_FMT_YUV420P && c->pix_fmt != AV_PIX_FMT_YUVJ420P) ||
		(c->field_order != AV_FIELD_PROGRESSIVE && c->field_order != AV_FIELD_UNKNOWN))
		return NULL;
	GpuVideo *const video = calloc(1, sizeof(*video));
	if (!video)
		return NULL;
	const H264QueueOptions options = {
		.pictures = FFMIN(c->thread_count + PICTURES_WAITING, H264_QUEUE_PICTURES),
		.hardware_thread = QUEUE_HARDWARE_THREAD,
		.lock = adk_gpu_lock,
		.unlock = adk_gpu_unlock,
		.opaque = video,
	};
	if (!h264_queue_open(&video->queue, (c->width + 15) / 16, (c->height + 15) / 16, &options)) {
		xsdk_log_write("adk_media: no GPU decoding of %dx%d video: not enough memory", c->width, c->height);
		free(video);
		return NULL;
	}
	video->queue.options.closed = closed;
	pthread_mutex_lock(&videos_lock);
	video->next = videos;
	videos = video;
	pthread_mutex_unlock(&videos_lock);
	h264_queue_attach(&video->queue, c);
	return video;
}

int adk_gpu_video_wait(GpuVideo *video, const AVFrame *frame)
{
	return h264_queue_wait(&video->queue, frame);
}

int adk_gpu_video_refused(GpuVideo *video)
{
	return h264_queue_refused(&video->queue);
}

void adk_gpu_video_close(GpuVideo *video)
{
	if (video)
		h264_queue_close(&video->queue);
}

bool adk_gpu_video_frame(const AVFrame *frame, GpuFrame *out)
{
	bool found = false;
	pthread_mutex_lock(&videos_lock);
	for (const GpuVideo *video = videos; video && !found; video = video->next) {
		const H264Gpu *const g = &video->queue.gpu;
		volatile uint32_t *memory;
		if (!h264_queue_owns(&video->queue, frame, &memory))
			continue;
		found = true;
		uint8_t *const first = (uint8_t *)memory;
		*out = (GpuFrame){
			.pitch = { (int)g->luma_pitch, (int)g->chroma_pitch },
			.rows = { g->height * 16 + 2 * JX_LUMA_PAD, g->height * 8 + 2 * JX_CHROMA_PAD },
			.border = { JX_LUMA_PAD, JX_CHROMA_PAD },
		};
		out->planes[0] = first;
		out->planes[1] = first + g->cb_first - JX_CHROMA_PAD * g->chroma_pitch - JX_CHROMA_PAD;
		out->planes[2] = first + g->cr_first - JX_CHROMA_PAD * g->chroma_pitch - JX_CHROMA_PAD;
	}
	pthread_mutex_unlock(&videos_lock);
	return found;
}
