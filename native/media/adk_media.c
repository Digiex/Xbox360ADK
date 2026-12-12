// The kit's media playback: a file or a URL played through FFmpeg (Digiex/FFmpeg-xenon), its video as frames for the
// app to show and its sound through xsdk's audio. Library\Adk360.Platform's MediaPlayer P/Invokes it.
//
// One player at a time: xsdk's audio has one client a title. A player runs three threads of its own beside FFmpeg's:
// - the demuxer (av_read_frame) fills a packet queue for each stream, a few MB ahead, and seeks;
// - the audio thread decodes, converts with libswresample to xsdk's frames (256 samples of 6 channels at 48 kHz,
//   planar float) and queues them (xsdk_audio_next_frame); the frames the kernel has taken (xsdk_audio_stats) say
//   which samples are playing, and that sets the clock;
// - the video thread decodes, waits for each frame's time on the clock and hands it out: converted to BGRA with
//   libswscale (adk_media_lock_frame), or as its Y, U and V planes for the GPU to convert as it draws
//   (adk_media_set_output, adk_media_lock_planes); a frame already late is dropped unconverted. Falling behind, it
//   skips the loop filter and then the frames nothing refers to, and stops skipping once it keeps up again
//   (set_skip_level).
// The clock runs on the time it was last set at and the wall clock from then: the audio sets it as each frame plays,
// so it follows the audio, and goes on without it where there is none, or none left.
//
// The functions, exported by ordinal from adkmedia.dll (the list at the end) and P/Invoked by MediaPlayer as
// [DllImport("adkmedia.dll", EntryPoint = "#n")], take and return ints and pointers alone; times are in milliseconds.
// Errors are FFmpeg's (negative AVERROR codes). adk_media_init (ordinal 1) comes first: it sets up the DLL's own C
// runtime (runtime.c). native\media\Makefile builds the DLL; the runtime loads it the first time a P/Invoke needs it.
// Nothing here calls into managed code: the app polls (adk_media_state, adk_media_lock_frame) once a frame, and a
// player of callback I/O (adk_media_open_io) has a thread of the app's wait for its fetches.

#include <errno.h>
#include <inttypes.h>
#include <limits.h>
#include <malloc.h>
#include <pthread.h>
#include <stdarg.h>
#include <stdbool.h>
#include <stdint.h>
#include <stdio.h>
#include <string.h>
#include <time.h>

#include <altivec.h>

#include <libavcodec/avcodec.h>
#include <libavformat/avio.h>
#include <libavformat/avformat.h>
#include <libavutil/aes.h>
#include <libavutil/channel_layout.h>
#include <libavutil/imgutils.h>
#include <libavutil/opt.h>
#include <libavutil/pixdesc.h>
#include <libavutil/time.h>
#include <libavutil/xsdk.h>
#include <libswresample/swresample.h>
#include <libswscale/swscale.h>

#include "runtime.h"
#include "xsdk/audio.h"
#include "xsdk/export.h"
#include "xsdk/log.h"
#include "xsdk/net.h"
#include "xsdk/thread.h"

// The DLL has its own xsdk, which starts XAM's network for FFmpeg's sockets with its own settings: the host's
// (dotnet-runtime-xenon's tests/host.c), so whichever of the two starts it, the title gets 128 stream sockets, 32
// datagram and 63 KB receive buffers, not XAM's 32, 8 and 16 KB.
const XsdkNetworkLimits xsdk_network_limits = { .stream_sockets = 128, .datagram_sockets = 32, .receive_kb = 63 };

// A network stream's receive buffer, its TCP window. From a server 15 ms away a socket read 1.15 MB/s with 16 KB, 4.2
// with 63 KB and 10.4 with 255 KB, the most SO_RCVBUF takes (dotnet-runtime-xenon's CONSOLE.md, "Sockets"). But XAM
// keeps whatever a title's sockets have received and not read in one pool of about 270 KB for all of them, and drops
// what finds no room (xsdk's docs/HARDWARE.md, "XAM's network memory"): a player that stops reading while its queues
// are full would leave 255 KB there, and the title's other connections, the ACKs they send among it, would stall.
// 128 KB is a window per round trip, about 1.3 MB/s from a server 100 ms away; on the devkit one socket of 128 or
// 255 KB among three of 63 KB, all read with pauses, ran without stalling, where four of 128 KB read with long pauses
// starved two of them (docs/media.md, "Network memory"). FFmpeg's HLS demuxer doesn't pass it on to its segments, which get the title's 63 KB. Not on
// loopback, nor with callback I/O, whose sockets are the app's.
#define NETWORK_RECEIVE_BUFFER "131072"


enum {
	// adk_media_state's answers.
	STATE_PAUSED = 1,
	STATE_PLAYING = 2,
	STATE_ENDED = 3,
	STATE_FAILED = 4,
	// Where the threads run. The app's UI thread is on hardware thread 0 and its render on 2 (XboxApp.cs): the
	// demuxer and the audio, which need little, go on 1, the video thread on 3, and FFmpeg's decoding threads on all
	// six, one each. While a video plays the UI does little, and the render and the demuxer, sharing theirs with a
	// decoding thread, little more: H.264 High at 1080p and 15 Mbit/s decodes at 25 frames a second on five (1 to 5),
	// 29 on six.
	DEMUX_HARDWARE_THREAD = 1,
	AUDIO_HARDWARE_THREAD = 1,
	VIDEO_HARDWARE_THREAD = 3,
	// The present thread (present_main): mostly waiting for a frame's time; it converts 10-bit frames.
	PRESENT_HARDWARE_THREAD = 1,
	DECODER_HARDWARE_THREADS = 0x3F,
	DECODER_THREADS = 6,
	THREAD_STACK_BYTES = 256 * 1024,
	// The packet queues: the demuxer waits once the video has this much queued, or the audio, alone, this much.
	VIDEO_QUEUE_BYTES = 8 * 1024 * 1024,
	AUDIO_QUEUE_BYTES = 1024 * 1024,
	// The audio thread's samples converted and not yet queued, each channel's; and the times of the frames queued.
	AUDIO_FIFO_SAMPLES = 16384,
	AUDIO_TIMES = 64,
	AUDIO_WAIT_MS = 50,
	// Frames handed out: one the app has, one ready, one being converted.
	VIDEO_BUFFERS = 3,
	// A frame this late on the clock is dropped, its conversion skipped, when a newer one is decoded already (and
	// counts as late for the skip level either way); a frame this early is waited for in steps.
	LATE_US = 40000,
	WAIT_STEP_US = 5000,
	// The conversion to BGRA in slices on this many threads: at 1080p it took longer than the decode on one.
	SCALE_THREADS = 3,
	// Falling behind, counted as two for each frame late and less one for each on time (so it grows while more than a
	// third come late): this much skips the loop filter, and this much more the non-reference frames too, which
	// halves the frame rate, so only to catch up (present): until the frames come on time again, for as long as each
	// CATCH_UP_US brings them CATCH_UP_GAIN_US nearer. Where only the reference frames are left to decode, frame
	// threading has little to run at once (HEVC's references each wait for the one before), and the decoder may not
	// catch up that way at all: after a catch-up that didn't, the next waits CATCH_UP_WAIT_US, twice that after each
	// other one, up to CATCH_UP_WAIT_MAX_US. Frames more than RESYNC_US late, as a decoder slower than the video's rate
	// leaves them in the end, make the video thread jump to a key frame among the packets queued (resync), at most
	// RESYNC_AHEAD_US past the clock and RESYNC_GAIN_US or more past the next packet: the picture holds a moment and
	// then runs nearer the sound; with none queued yet, it asks again RESYNC_AGAIN_US later. The loop filter comes
	// back once the decoder has kept the FIFO at least half full for a while: CAUGHT_UP_US at first, twice that each
	// time it had to be skipped again within FAILED_UNDO_US, up to CAUGHT_UP_MAX_US.
	BEHIND_SKIP_FILTER = 6,
	BEHIND_SKIP_FRAMES = 24,
	// Frames decoded ahead of their time (video_main): what covers a run of frames slower to decode than their rate,
	// as a high bit rate scene is. As many as fit in DECODE_AHEAD_BYTES, from 4 to DECODE_AHEAD: at 1080p 16, two
	// thirds of a second, at 8 bits (3 MB a frame), 7 at 10 (6 MB).
	DECODE_AHEAD = 16,
	DECODE_AHEAD_BYTES = 48 * 1024 * 1024,
	// adk_media_set_output's choices: what the video thread makes of each frame.
	OUTPUT_BGRA = 0,
	OUTPUT_PLANES = 1,
	// What a buffer holds, either or both: the first frame after opening or a seek, made BGRA, keeps its planes too,
	// so that an app switching to planes right after opening has a frame to show while paused.
	HOLDS_BGRA = 1,
	HOLDS_PLANES = 2,
};
#define CAUGHT_UP_US 3000000
#define CAUGHT_UP_MAX_US 30000000
#define FAILED_UNDO_US 10000000
#define CATCH_UP_US 2000000
#define CATCH_UP_GAIN_US 200000
#define RESYNC_US 750000
#define RESYNC_AGAIN_US 1000000
#define RESYNC_GAIN_US 500000
#define RESYNC_AHEAD_US 500000
#define CATCH_UP_WAIT_US 10000000
#define CATCH_UP_WAIT_MAX_US 60000000

typedef struct Packet {
	AVPacket *packet; // NULL marks the end of the stream
	int serial;
	struct Packet *next;
} Packet;

typedef struct {
	Packet *first, *last;
	int count;
	int64_t bytes;
} PacketQueue;

// The frames the video thread decoded ahead of their time, oldest first, for the present thread (under lock).
typedef struct {
	AVFrame *frames[DECODE_AHEAD];
	int64_t pts[DECODE_AHEAD];
	int serial[DECODE_AHEAD];
	int first, count;
	int limit;        // the frames it holds at most, from DECODE_AHEAD_BYTES and the video's size
	int ended_serial; // the serial whose last frame the decoder gave, -1 for none
} FrameFifo;

typedef struct {
	int id;
	AVFormatContext *format;
	int video_index, audio_index;
	AVCodecContext *video, *audio;
	pthread_t demux_thread, video_thread, present_thread, audio_thread;
	bool demux_started, video_started, present_started, audio_started;
	FrameFifo decoded;

	// Everything below is under lock; changed is broadcast on every change.
	pthread_mutex_t lock;
	pthread_cond_t changed;
	bool quit;
	bool playing;
	bool failed;
	PacketQueue video_queue, audio_queue;
	// Bumped by each seek: packets and frames of an older serial are dropped.
	int serial;
	bool seek_requested;
	int64_t seek_us;
	bool demux_ended, video_ended, audio_ended;
	// The audio thread stopped short (its decoder or the audio output failed): the rest plays without sound.
	bool audio_gone;
	// The clock: clock_us at clock_time (av_gettime_relative), running while playing.
	int64_t clock_us, clock_time;
	// After a seek, the time decoded frames and samples are dropped before.
	int64_t skip_before_us;
	int volume; // per mille

	// The frames handed out: BGRA at the video's size (buffers, allocated once needed), or 8-bit 4:2:0 planes (planes:
	// the decoder's frame itself when it's in that format, else libswscale's conversion of it). kinds says what a
	// buffer holds (HOLDS_BGRA, HOLDS_PLANES), and output which the video thread makes (OUTPUT_BGRA, OUTPUT_PLANES).
	uint8_t *buffers[VIDEO_BUFFERS];
	AVFrame *planes[VIDEO_BUFFERS];
	// The buffers 10-bit frames are converted into (planes_from_10), conv_size bytes each.
	AVBufferPool *conv_pool;
	int conv_size;
	int kinds[VIDEO_BUFFERS];
	int output;
	int width, height, pitch;
	int ready, locked; // indexes, -1 for none
	int frame_number;  // of the frame in ready
	int ready_number[VIDEO_BUFFERS];

	// Counts, for adk_media_stats.
	int frames_decoded, frames_shown, frames_dropped;
	int dropped_no_buffer; // of frames_dropped, those on time with no buffer free
	int audio_frames_queued;
	// For adk_media_details: bytes of packets read, the decoder's skip level (set_skip_level) and the time of the
	// frame shown last.
	int64_t bytes_read;
	int skip_level;
	int64_t shown_us;
	// The present thread asks the video thread to jump to a key frame queued nearer the clock (resync); resyncs counts
	// the jumps.
	bool resync_wanted;
	int resyncs;
	bool audio_open;
} Player;

static Player *player;
static int next_id = 1;
static pthread_mutex_t players_lock = PTHREAD_MUTEX_INITIALIZER;

static int64_t now_us(void)
{
	return av_gettime_relative();
}

// Under lock.
static int64_t clock_now(Player *p)
{
	return p->playing ? p->clock_us + (now_us() - p->clock_time) : p->clock_us;
}

static void set_clock(Player *p, int64_t us)
{
	p->clock_us = us;
	p->clock_time = now_us();
}

static void queue_clear(PacketQueue *q)
{
	for (Packet *n = q->first, *next; n; n = next) {
		next = n->next;
		av_packet_free(&n->packet);
		av_free(n);
	}
	memset(q, 0, sizeof(*q));
}

// Under lock. Takes the packet (NULL for the stream's end).
static int queue_put(PacketQueue *q, AVPacket *packet, int serial)
{
	Packet *n = av_mallocz(sizeof(*n));
	if (!n)
		return AVERROR(ENOMEM);
	n->packet = packet;
	n->serial = serial;
	if (q->last)
		q->last->next = n;
	else
		q->first = n;
	q->last = n;
	q->count++;
	q->bytes += packet ? packet->size + (int64_t)sizeof(*n) : 0;
	return 0;
}

// Under lock: waits for a packet of the player's serial, dropping older ones. 1 with a packet (*packet NULL at the
// stream's end), 0 when the player is quitting.
static int queue_get(Player *p, PacketQueue *q, AVPacket **packet, int *serial)
{
	for (;;) {
		if (p->quit)
			return 0;
		Packet *n = q->first;
		if (n) {
			q->first = n->next;
			if (!q->first)
				q->last = NULL;
			q->count--;
			q->bytes -= n->packet ? n->packet->size + (int64_t)sizeof(*n) : 0;
			pthread_cond_broadcast(&p->changed);
			if (n->serial != p->serial) {
				av_packet_free(&n->packet);
				av_free(n);
				continue;
			}
			*packet = n->packet;
			*serial = n->serial;
			av_free(n);
			return 1;
		}
		pthread_cond_wait(&p->changed, &p->lock);
	}
}

static int64_t to_us(int64_t ts, AVRational time_base)
{
	return ts == AV_NOPTS_VALUE ? AV_NOPTS_VALUE : av_rescale_q(ts, time_base, AV_TIME_BASE_Q);
}

static int64_t start_us(Player *p)
{
	return p->format->start_time == AV_NOPTS_VALUE ? 0 : p->format->start_time;
}

static void place(pthread_t thread, int hardware_thread)
{
	xsdk_thread_place(xsdk_pthread_handle(thread), (uint32_t)hardware_thread);
}

static void *demux_main(void *arg)
{
	Player *p = arg;
	AVPacket *packet = av_packet_alloc();
	pthread_mutex_lock(&p->lock);
	while (!p->quit) {
		if (p->seek_requested) {
			int64_t target = p->seek_us + start_us(p);
			p->seek_requested = false;
			p->serial++;
			queue_clear(&p->video_queue);
			queue_clear(&p->audio_queue);
			p->demux_ended = p->video_ended = false;
			p->audio_ended = p->audio_gone;
			p->skip_before_us = target;
			set_clock(p, p->seek_us);
			pthread_mutex_unlock(&p->lock);
			int r = avformat_seek_file(p->format, -1, INT64_MIN, target, target, 0);
			if (r < 0)
				av_log(NULL, AV_LOG_ERROR, "adk_media: seek to %lld us failed (%d)\n", (long long)target, r);
			pthread_mutex_lock(&p->lock);
			pthread_cond_broadcast(&p->changed);
			continue;
		}
		bool full = p->video_queue.bytes > VIDEO_QUEUE_BYTES ||
			(p->audio_queue.bytes > AUDIO_QUEUE_BYTES && (p->video_index < 0 || p->video_queue.count > 0));
		if (p->demux_ended || full) {
			pthread_cond_wait(&p->changed, &p->lock);
			continue;
		}
		pthread_mutex_unlock(&p->lock);
		int r = av_read_frame(p->format, packet);
		pthread_mutex_lock(&p->lock);
		if (r == AVERROR(EAGAIN))
			continue;
		if (r < 0) {
			// The end, or an error reading: either way the streams end here.
			if (r != AVERROR_EOF) {
				av_log(NULL, AV_LOG_ERROR, "adk_media: reading stopped (%d)\n", r);
				p->failed = !p->quit;
			}
			p->demux_ended = true;
			if (p->video_index >= 0)
				queue_put(&p->video_queue, NULL, p->serial);
			if (p->audio_index >= 0)
				queue_put(&p->audio_queue, NULL, p->serial);
			pthread_cond_broadcast(&p->changed);
			continue;
		}
		p->bytes_read += packet->size;
		PacketQueue *q = packet->stream_index == p->video_index ? &p->video_queue :
			packet->stream_index == p->audio_index && !p->audio_gone ? &p->audio_queue : NULL;
		if (!q || p->seek_requested) {
			av_packet_unref(packet);
			continue;
		}
		AVPacket *copy = av_packet_alloc();
		if (copy)
			av_packet_move_ref(copy, packet);
		if (!copy || queue_put(q, copy, p->serial) < 0) {
			av_packet_free(&copy);
			av_packet_unref(packet);
		}
		pthread_cond_broadcast(&p->changed);
	}
	pthread_mutex_unlock(&p->lock);
	av_packet_free(&packet);
	return NULL;
}

// Under lock: a buffer neither handed out nor ready.
static int free_buffer(Player *p)
{
	for (int i = 0; i < VIDEO_BUFFERS; i++) {
		if (i != p->ready && i != p->locked)
			return i;
	}
	return -1;
}

// How much of its work the video decoder skips to keep up: nothing, the loop filter (deblocking, and SAO in HEVC),
// or that and the frames nothing refers to. A console core decodes 1080p HEVC at a fraction of its frame rate.
// Under lock: the present thread sets it, the video thread gives it to the decoder (apply_skip_level) before its next
// packet.
static void set_skip_level(Player *p, int level)
{
	static const char *const names[] = { "nothing", "the loop filter", "the loop filter and non-reference frames" };
	xsdk_log_write("adk_media: video %s, skipping %s at %lld ms (%d of %d frames ahead, %lld KB of video queued)",
		level > p->skip_level ? "behind" : "caught up", names[level], (long long)(clock_now(p) / 1000),
		p->decoded.count, p->decoded.limit, (long long)(p->video_queue.bytes / 1024));
	p->skip_level = level;
}

// On the video thread: the decoder skips what set_skip_level asked for.
static void apply_skip_level(Player *p, int level)
{
	p->video->skip_loop_filter = level >= 1 ? AVDISCARD_ALL : AVDISCARD_DEFAULT;
	p->video->skip_frame = level >= 2 ? AVDISCARD_NONREF : AVDISCARD_DEFAULT;
}

// A frame into buffers[target] as BGRA at the video's size. The scaler, used without being set up, sets itself up for
// each frame's format and size, and converts in slices on its threads.
static bool to_bgra(Player *p, struct SwsContext *sws, AVFrame *out, int target, const AVFrame *frame)
{
	if (!sws || !out)
		return false;
	if (!p->buffers[target]) {
		p->buffers[target] = av_mallocz((size_t)p->pitch * p->height);
		if (!p->buffers[target])
			return false;
	}
	out->format = AV_PIX_FMT_BGRA;
	out->width = p->width;
	out->height = p->height;
	out->data[0] = p->buffers[target];
	out->linesize[0] = p->pitch;
	int r = sws_scale_frame(sws, out, frame);
	if (r < 0)
		av_log(NULL, AV_LOG_ERROR, "adk_media: converting a frame failed (%d)\n", r);
	out->data[0] = NULL;
	return r >= 0;
}

// 10-bit 4:2:0 (HEVC Main 10, VP9 profile 2), the console's big-endian 16-bit samples, to 8-bit planes: (x + 2) >> 2,
// clamped, 16 samples a vector where the rows are 16-byte aligned (FFmpeg's frames and the pool's are), else a sample
// at a time. libswscale took most of a frame's time at 1080p for this on the video thread.
static void planes_10_to_8(AVFrame *out, const AVFrame *in)
{
	const vector unsigned short two = vec_splat_u16(2);
	for (int plane = 0; plane < 3; plane++) {
		const int w = plane ? AV_CEIL_RSHIFT(in->width, 1) : in->width;
		const int h = plane ? AV_CEIL_RSHIFT(in->height, 1) : in->height;
		for (int y = 0; y < h; y++) {
			const uint16_t *s = (const uint16_t *)(in->data[plane] + (ptrdiff_t)y * in->linesize[plane]);
			uint8_t *d = out->data[plane] + (ptrdiff_t)y * out->linesize[plane];
			int x = 0;
			if (!(((uintptr_t)s | (uintptr_t)d) & 15)) {
				for (; x + 16 <= w; x += 16) {
					vector unsigned short a = vec_ld(0, s + x), b = vec_ld(16, s + x);
					a = vec_sr(vec_add(a, two), two);
					b = vec_sr(vec_add(b, two), two);
					vec_st(vec_packsu(a, b), 0, d + x);
				}
			}
			for (; x < w; x++) {
				const int v = (s[x] + 2) >> 2;
				d[x] = v > 255 ? 255 : v;
			}
		}
	}
}

// A 10-bit frame into slot as 8-bit 4:2:0, in a buffer of the player's pool (rows 32-byte aligned), so converting a
// frame doesn't allocate and free its 3 MB at 1080p.
static bool planes_from_10(Player *p, AVFrame *slot, const AVFrame *frame)
{
	const int cw = AV_CEIL_RSHIFT(frame->width, 1), ch = AV_CEIL_RSHIFT(frame->height, 1);
	const int luma = FFALIGN(frame->width, 32), chroma = FFALIGN(cw, 32);
	const int size = luma * frame->height + 2 * chroma * ch;
	if (!p->conv_pool || p->conv_size != size) {
		av_buffer_pool_uninit(&p->conv_pool);
		p->conv_pool = av_buffer_pool_init(size, av_buffer_alloc);
		p->conv_size = size;
		if (!p->conv_pool)
			return false;
	}
	AVBufferRef *buffer = av_buffer_pool_get(p->conv_pool);
	if (!buffer)
		return false;
	slot->buf[0] = buffer;
	slot->format = AV_PIX_FMT_YUV420P;
	slot->width = frame->width;
	slot->height = frame->height;
	slot->data[0] = buffer->data;
	slot->data[1] = buffer->data + luma * frame->height;
	slot->data[2] = slot->data[1] + chroma * ch;
	slot->linesize[0] = luma;
	slot->linesize[1] = slot->linesize[2] = chroma;
	if (av_frame_copy_props(slot, frame) < 0) {
		av_frame_unref(slot);
		return false;
	}
	planes_10_to_8(slot, frame);
	return true;
}

// A frame into planes[target] as 8-bit 4:2:0: the frame itself, its reference moved, when it's in that format (as
// H.264, HEVC, VP8, VP9, MPEG-1, -2 and -4 at 8 bits and most files are), 10-bit 4:2:0 converted on the vector unit
// (planes_from_10), else libswscale's conversion at its size.
static bool to_planes(Player *p, struct SwsContext *sws, int target, AVFrame *frame)
{
	AVFrame *slot = p->planes[target];
	if (!slot)
		return false;
	av_frame_unref(slot);
	if (frame->format == AV_PIX_FMT_YUV420P || frame->format == AV_PIX_FMT_YUVJ420P) {
		av_frame_move_ref(slot, frame);
		return true;
	}
	if (frame->format == AV_PIX_FMT_YUV420P10)
		return planes_from_10(p, slot, frame);
	if (!sws)
		return false;
	slot->format = AV_PIX_FMT_YUV420P;
	slot->width = frame->width;
	slot->height = frame->height;
	int r = av_frame_get_buffer(slot, 0);
	if (r >= 0)
		r = av_frame_copy_props(slot, frame);
	if (r >= 0)
		r = sws_scale_frame(sws, slot, frame);
	if (r < 0) {
		av_log(NULL, AV_LOG_ERROR, "adk_media: converting a frame to planes failed (%d)\n", r);
		av_frame_unref(slot);
	}
	return r >= 0;
}

static void fifo_clear(FrameFifo *f)
{
	for (int i = 0; i < f->count; i++)
		av_frame_unref(f->frames[(f->first + i) % DECODE_AHEAD]);
	f->first = f->count = 0;
}

// What the present thread keeps between frames.
typedef struct {
	struct SwsContext *sws;
	AVFrame *out, *taken; // taken: the frame being handed out, moved out of the FIFO
	int skip_level, behind; // behind: see BEHIND_SKIP_FILTER
	int64_t ahead_since;  // since when the FIFO has been at least half full, AV_NOPTS_VALUE while it isn't
	int64_t undone_at;    // when a step was last undone, AV_NOPTS_VALUE for never
	int64_t caught_up_us; // how long the FIFO must stay half full to undo a step
	int64_t catch_up_since, catch_up_after; // when the non-reference frames were skipped; not again before
	int64_t catch_up_wait; // the wait after a catch-up that didn't
	int64_t catch_up_lag;  // how late the frames were when the catch-up started, or its last CATCH_UP_US did
	int64_t resync_after;  // not asking for a resync before
	int serial;
	bool first_after_seek;
} Presenter;

// Under lock, which it gives up while converting: a decoded frame at its time (the first after opening or a seek at
// once): dropped when it's late and a newer one is decoded already, or there's no buffer free, else converted and made
// the ready one (a late frame with none newer is still newer than the one showing). Late frames raise the decoder's
// skip level; the decoder keeping ahead (the FIFO half full) for caught_up_us lowers it a step.
static void present(Player *p, Presenter *v, AVFrame *frame, int64_t pts)
{
	const int64_t lag = pts != AV_NOPTS_VALUE && !v->first_after_seek ? clock_now(p) - pts : 0;
	bool late = lag > LATE_US;
	if (!v->first_after_seek) {
		const int64_t now = av_gettime_relative();
		if (late && lag > RESYNC_US && now >= v->resync_after) {
			// Too far behind to catch up: the video thread jumps to a key frame it has nearer the clock.
			p->resync_wanted = true;
			pthread_cond_broadcast(&p->changed);
			v->resync_after = now + RESYNC_AGAIN_US;
		}
		if (v->skip_level == 2 && late && now - v->catch_up_since >= CATCH_UP_US) {
			if (lag < v->catch_up_lag - CATCH_UP_GAIN_US) {
				// Nearer: another CATCH_UP_US.
				v->catch_up_since = now;
				v->catch_up_lag = lag;
			} else {
				// No nearer: back to the loop filter alone, and wait before trying again.
				set_skip_level(p, --v->skip_level);
				v->catch_up_after = now + v->catch_up_wait;
				v->catch_up_wait = FFMIN(2 * v->catch_up_wait, CATCH_UP_WAIT_MAX_US);
				v->behind = 0;
			}
		}
		if (late) {
			v->ahead_since = AV_NOPTS_VALUE;
			v->behind = FFMIN(v->behind + 2, 2 * BEHIND_SKIP_FRAMES);
			if (v->skip_level < 2 &&
				v->behind >= (v->skip_level == 0 ? BEHIND_SKIP_FILTER : BEHIND_SKIP_FRAMES) &&
				(v->skip_level == 0 || now >= v->catch_up_after)) {
				// The loop filter skipped again soon after it was let back: wait twice as long before the next try.
				if (v->skip_level == 0 && v->undone_at != AV_NOPTS_VALUE && now - v->undone_at < FAILED_UNDO_US)
					v->caught_up_us = FFMIN(2 * v->caught_up_us, CAUGHT_UP_MAX_US);
				v->undone_at = AV_NOPTS_VALUE;
				set_skip_level(p, ++v->skip_level);
				v->behind = 0;
				v->catch_up_since = now;
				v->catch_up_lag = lag;
			}
		} else {
			v->behind = FFMAX(v->behind - 1, 0);
			const bool half_full = 2 * p->decoded.count >= p->decoded.limit;
			if (v->skip_level == 2) {
				// Caught up: back to the loop filter alone.
				set_skip_level(p, --v->skip_level);
				v->ahead_since = half_full ? now : AV_NOPTS_VALUE;
				v->catch_up_wait = CATCH_UP_WAIT_US;
			} else if (!half_full)
				v->ahead_since = AV_NOPTS_VALUE;
			else if (v->ahead_since == AV_NOPTS_VALUE)
				v->ahead_since = now;
			else if (v->skip_level > 0 && now - v->ahead_since >= v->caught_up_us) {
				set_skip_level(p, --v->skip_level);
				v->ahead_since = AV_NOPTS_VALUE;
				v->undone_at = now;
			}
		}
	}
	int target = free_buffer(p);
	if ((late && p->decoded.count > 0) || target < 0) {
		p->frames_dropped++;
		if (!late)
			p->dropped_no_buffer++;
		av_frame_unref(frame);
		return;
	}
	int output = p->output;
	pthread_mutex_unlock(&p->lock);
	int holds = output == OUTPUT_PLANES ? HOLDS_PLANES : HOLDS_BGRA;
	bool converted;
	if (output == OUTPUT_PLANES) {
		converted = to_planes(p, v->sws, target, frame);
	} else {
		converted = to_bgra(p, v->sws, v->out, target, frame);
		av_frame_unref(p->planes[target]);
		if (converted && v->first_after_seek && (frame->format == AV_PIX_FMT_YUV420P ||
			frame->format == AV_PIX_FMT_YUVJ420P) && av_frame_ref(p->planes[target], frame) >= 0)
			holds |= HOLDS_PLANES;
	}
	av_frame_unref(frame);
	pthread_mutex_lock(&p->lock);
	if (converted && v->serial == p->serial) {
		p->kinds[target] = holds;
		p->ready = target;
		p->ready_number[target] = ++p->frame_number;
		p->frames_shown++;
		p->shown_us = pts;
		// The first frame after opening or a seek is shown at once: it sets where the clock starts when there's no
		// audio to.
		if (v->first_after_seek && p->audio_index < 0 && pts != AV_NOPTS_VALUE)
			set_clock(p, pts);
	}
	v->first_after_seek = false;
}

// The present thread: takes the decoded frames from the FIFO at their time and hands them out (present). Apart from
// the decoding, so that a frame goes out on time while the decoder waits for one of its frame threads.
static void *present_main(void *arg)
{
	Player *p = arg;
	FrameFifo *f = &p->decoded;
	Presenter v = { .out = av_frame_alloc(), .taken = av_frame_alloc(), .sws = sws_alloc_context(),
		.ahead_since = AV_NOPTS_VALUE, .undone_at = AV_NOPTS_VALUE, .caught_up_us = CAUGHT_UP_US,
		.catch_up_wait = CATCH_UP_WAIT_US,
		.serial = -1, .first_after_seek = true };
	if (v.sws) {
		av_opt_set_int(v.sws, "threads", SCALE_THREADS, 0);
		av_opt_set_int(v.sws, "sws_flags", SWS_BILINEAR, 0);
	}
	pthread_mutex_lock(&p->lock);
	while (v.out && v.taken && !p->quit) {
		if (!f->count) {
			// The decoder's last frame of the serial played: the video has ended.
			if (f->ended_serial >= 0 && f->ended_serial == p->serial && !p->video_ended) {
				p->video_ended = true;
				pthread_cond_broadcast(&p->changed);
			}
			pthread_cond_wait(&p->changed, &p->lock);
			continue;
		}
		const int head = f->first;
		if (f->serial[head] != p->serial) {
			av_frame_unref(f->frames[head]);
			f->first = (head + 1) % DECODE_AHEAD;
			f->count--;
			pthread_cond_broadcast(&p->changed);
			continue;
		}
		if (f->serial[head] != v.serial) {
			v.serial = f->serial[head];
			v.first_after_seek = true;
		}
		const int64_t pts = f->pts[head];
		const int64_t ahead = pts == AV_NOPTS_VALUE || v.first_after_seek ? 0 : pts - clock_now(p);
		if (ahead > 0) {
			pthread_mutex_unlock(&p->lock);
			av_usleep((unsigned)FFMIN(ahead, WAIT_STEP_US));
			pthread_mutex_lock(&p->lock);
			continue;
		}
		AVFrame *frame = f->frames[head];
		f->first = (head + 1) % DECODE_AHEAD;
		f->count--;
		pthread_cond_broadcast(&p->changed);
		// The FIFO's frame is moved out so that it can take another while this one converts.
		av_frame_move_ref(v.taken, frame);
		present(p, &v, v.taken, pts);
	}
	pthread_mutex_unlock(&p->lock);
	sws_free_context(&v.sws);
	av_frame_free(&v.out);
	av_frame_free(&v.taken);
	return NULL;
}

// Under lock, on the video thread: the jump a resync asks for. The last key frame among the video packets queued of
// the player's serial, at most RESYNC_AHEAD_US past the clock, if it's RESYNC_GAIN_US or more past the first: the
// packets before it are dropped, and the frames decoded ahead with them. True when it jumped; the decoder is flushed
// next, so that it starts afresh at the key frame.
static bool resync(Player *p, AVRational time_base)
{
	const int64_t clock = clock_now(p), start = start_us(p);
	int64_t first = AV_NOPTS_VALUE, at = AV_NOPTS_VALUE;
	Packet *key = NULL;
	for (Packet *n = p->video_queue.first; n && n->packet; n = n->next) {
		if (n->serial != p->serial)
			continue;
		const int64_t ts = n->packet->pts != AV_NOPTS_VALUE ? n->packet->pts : n->packet->dts;
		const int64_t us = ts == AV_NOPTS_VALUE ? AV_NOPTS_VALUE : to_us(ts, time_base) - start;
		if (us == AV_NOPTS_VALUE)
			continue;
		if (first == AV_NOPTS_VALUE)
			first = us;
		if (us > clock + RESYNC_AHEAD_US)
			break;
		if (n->packet->flags & AV_PKT_FLAG_KEY) {
			key = n;
			at = us;
		}
	}
	if (!key || first == AV_NOPTS_VALUE || at - first < RESYNC_GAIN_US) {
		xsdk_log_write("adk_media: video %lld ms behind at %lld ms, no key frame queued to jump to",
			(long long)((clock - p->shown_us) / 1000), (long long)(clock / 1000));
		return false;
	}
	PacketQueue *q = &p->video_queue;
	while (q->first != key) {
		Packet *n = q->first;
		q->first = n->next;
		q->count--;
		q->bytes -= n->packet ? n->packet->size + (int64_t)sizeof(*n) : 0;
		av_packet_free(&n->packet);
		av_free(n);
	}
	fifo_clear(&p->decoded);
	p->resyncs++;
	pthread_cond_broadcast(&p->changed);
	xsdk_log_write("adk_media: video %lld ms behind at %lld ms, jumped %lld ms ahead to a key frame",
		(long long)((clock - p->shown_us) / 1000), (long long)(clock / 1000), (long long)((at - first) / 1000));
	return true;
}

// The video thread: decodes ahead of the clock into the FIFO of DECODE_AHEAD frames, waiting only while it's full, so
// that the decoder (its frame threads) keeps working while a frame waits for its time, and a run of frames slower to
// decode than their rate draws on what's queued instead of coming late. The present thread hands them out.
static void *video_main(void *arg)
{
	Player *p = arg;
	FrameFifo *f = &p->decoded;
	AVFrame *frame = av_frame_alloc();
	AVRational time_base = p->format->streams[p->video_index]->time_base;
	int serial = -1, skip_level = 0;
	pthread_mutex_lock(&p->lock);
	while (frame && !p->quit) {
		AVPacket *packet;
		int packet_serial;
		const bool jumped = p->resync_wanted && resync(p, time_base);
		p->resync_wanted = false;
		if (!queue_get(p, &p->video_queue, &packet, &packet_serial))
			break;
		const int wanted = p->skip_level;
		pthread_mutex_unlock(&p->lock);
		if (wanted != skip_level)
			apply_skip_level(p, skip_level = wanted);
		if (packet_serial != serial || jumped) {
			if (serial >= 0)
				avcodec_flush_buffers(p->video);
			serial = packet_serial;
		}
		int r = avcodec_send_packet(p->video, packet);
		av_packet_free(&packet);
		if (r < 0 && r != AVERROR_EOF && r != AVERROR(EAGAIN))
			av_log(NULL, AV_LOG_ERROR, "adk_media: video packet refused (%d)\n", r);
		for (;;) {
			r = avcodec_receive_frame(p->video, frame);
			if (r == AVERROR_EOF) {
				pthread_mutex_lock(&p->lock);
				f->ended_serial = serial;
				pthread_cond_broadcast(&p->changed);
				pthread_mutex_unlock(&p->lock);
				avcodec_flush_buffers(p->video);
				break;
			}
			if (r < 0)
				break;
			int64_t pts = to_us(frame->best_effort_timestamp, time_base);
			pts = pts == AV_NOPTS_VALUE ? AV_NOPTS_VALUE : pts - start_us(p);
			pthread_mutex_lock(&p->lock);
			p->frames_decoded++;
			while (f->count >= f->limit && serial == p->serial && !p->quit)
				pthread_cond_wait(&p->changed, &p->lock);
			bool stale = serial != p->serial || p->quit;
			bool before = pts != AV_NOPTS_VALUE && pts + start_us(p) < p->skip_before_us - 1000;
			if (stale || before || f->count >= f->limit) {
				pthread_mutex_unlock(&p->lock);
				av_frame_unref(frame);
				continue;
			}
			const int at = (f->first + f->count) % DECODE_AHEAD;
			av_frame_move_ref(f->frames[at], frame);
			f->pts[at] = pts;
			f->serial[at] = serial;
			f->count++;
			pthread_cond_broadcast(&p->changed);
			pthread_mutex_unlock(&p->lock);
		}
		pthread_mutex_lock(&p->lock);
	}
	pthread_mutex_unlock(&p->lock);
	av_frame_free(&frame);
	return NULL;
}

typedef struct {
	float *channels[XSDK_AUDIO_CHANNELS];
	int count;       // samples held
	int64_t head_us; // the time of the first, AV_NOPTS_VALUE if not known
} AudioFifo;

static bool audio_fifo_alloc(AudioFifo *f)
{
	for (int c = 0; c < XSDK_AUDIO_CHANNELS; c++) {
		f->channels[c] = av_malloc(AUDIO_FIFO_SAMPLES * sizeof(float));
		if (!f->channels[c])
			return false;
	}
	f->count = 0;
	f->head_us = AV_NOPTS_VALUE;
	return true;
}

static void audio_fifo_free(AudioFifo *f)
{
	for (int c = 0; c < XSDK_AUDIO_CHANNELS; c++)
		av_freep(&f->channels[c]);
}

static void audio_fifo_drop(AudioFifo *f, int samples)
{
	samples = FFMIN(samples, f->count);
	for (int c = 0; c < XSDK_AUDIO_CHANNELS; c++)
		memmove(f->channels[c], f->channels[c] + samples, (f->count - samples) * sizeof(float));
	f->count -= samples;
	if (f->head_us != AV_NOPTS_VALUE)
		f->head_us += av_rescale(samples, AV_TIME_BASE, XSDK_AUDIO_RATE_HZ);
}

static struct SwrContext *audio_resampler(Player *p)
{
	struct SwrContext *swr = NULL;
	AVChannelLayout out = AV_CHANNEL_LAYOUT_5POINT1_BACK;
	if (swr_alloc_set_opts2(&swr, &out, AV_SAMPLE_FMT_FLTP, XSDK_AUDIO_RATE_HZ, &p->audio->ch_layout,
			p->audio->sample_fmt, p->audio->sample_rate, 0, NULL) < 0 || swr_init(swr) < 0) {
		swr_free(&swr);
		return NULL;
	}
	return swr;
}

// Decodes until the fifo has a frame's samples, or the stream ends (*ended). 0 when it does, or the stream ended;
// -1 when the player is quitting or the audio can't go on.
static int audio_fill(Player *p, AudioFifo *fifo, struct SwrContext **swr, AVFrame *frame, int *serial, bool *ended)
{
	AVRational time_base = p->format->streams[p->audio_index]->time_base;
	while (fifo->count < XSDK_AUDIO_FRAME_SAMPLES && !*ended) {
		int r = avcodec_receive_frame(p->audio, frame);
		if (r == AVERROR(EAGAIN)) {
			AVPacket *packet;
			int packet_serial;
			pthread_mutex_lock(&p->lock);
			int got = queue_get(p, &p->audio_queue, &packet, &packet_serial);
			pthread_mutex_unlock(&p->lock);
			if (!got)
				return -1;
			if (packet_serial != *serial) {
				// A seek: start over from what comes after it.
				avcodec_flush_buffers(p->audio);
				swr_free(swr);
				*swr = audio_resampler(p);
				fifo->count = 0;
				fifo->head_us = AV_NOPTS_VALUE;
				*serial = packet_serial;
			}
			r = avcodec_send_packet(p->audio, packet);
			av_packet_free(&packet);
			if (r < 0 && r != AVERROR_EOF && r != AVERROR(EAGAIN))
				av_log(NULL, AV_LOG_ERROR, "adk_media: audio packet refused (%d)\n", r);
			continue;
		}
		if (r == AVERROR_EOF) {
			avcodec_flush_buffers(p->audio);
			*ended = true;
			break;
		}
		if (r < 0 || !*swr)
			return -1;
		int64_t pts = to_us(frame->best_effort_timestamp, time_base);
		if (fifo->count == 0 && pts != AV_NOPTS_VALUE)
			fifo->head_us = pts - start_us(p) - swr_get_delay(*swr, AV_TIME_BASE);
		int room = AUDIO_FIFO_SAMPLES - fifo->count;
		uint8_t *out[XSDK_AUDIO_CHANNELS];
		for (int c = 0; c < XSDK_AUDIO_CHANNELS; c++)
			out[c] = (uint8_t *)(fifo->channels[c] + fifo->count);
		int converted = swr_convert(*swr, out, room, (const uint8_t **)frame->extended_data, frame->nb_samples);
		av_frame_unref(frame);
		if (converted > 0)
			fifo->count += converted;
		// After a seek, the samples before its time go.
		pthread_mutex_lock(&p->lock);
		int64_t skip = p->skip_before_us - start_us(p);
		pthread_mutex_unlock(&p->lock);
		if (fifo->head_us != AV_NOPTS_VALUE && fifo->head_us < skip) {
			int64_t drop = av_rescale(skip - fifo->head_us, XSDK_AUDIO_RATE_HZ, AV_TIME_BASE);
			audio_fifo_drop(fifo, (int)FFMIN(drop, fifo->count));
		}
	}
	return 0;
}

// Short sounds, such as a UI's clicks (adk_media_sound). The title has one audio client: while a player has it, its
// audio thread mixes them in; otherwise a thread of their own (sounds_main) opens the audio for them and closes it
// once they're over. A player opening stops that thread and takes the audio, the sounds playing on in its. A player
// paused holds the audio and queues nothing, so sounds made meanwhile wait till it plays or closes.
enum {
	SOUND_VOICES = 8,
	// The longest sound, 10 seconds.
	SOUND_MAX_SAMPLES = XSDK_AUDIO_RATE_HZ * 10,
	// The frames of silence the sounds thread plays after the last sound before it closes the audio (128 ms).
	SOUND_TAIL_FRAMES = 24,
};

typedef struct {
	float *left, *right;
	int count, at;
	bool used;
} Voice;

static Voice voices[SOUND_VOICES];
static int sounds_volume = 1000;
// voices, sounds_volume and sounds_done.
static pthread_mutex_t sounds_lock = PTHREAD_MUTEX_INITIALIZER;
// The sounds thread, under players_lock: started and not yet joined; told to stop.
static pthread_t sounds_thread;
static bool sounds_started, sounds_quit;
// Set by the thread, under sounds_lock, as it decides it's done: nothing more to play. It then closes the audio.
static bool sounds_done;

// Adds the sounds' next frame to a frame of xsdk's, in front left and right. Whether any sound is still playing.
static bool sounds_mix(float *out)
{
	bool playing = false;
	float *left = out + XSDK_AUDIO_FRONT_LEFT * XSDK_AUDIO_FRAME_SAMPLES;
	float *right = out + XSDK_AUDIO_FRONT_RIGHT * XSDK_AUDIO_FRAME_SAMPLES;
	pthread_mutex_lock(&sounds_lock);
	float gain = sounds_volume / 1000.0f;
	for (int v = 0; v < SOUND_VOICES; v++) {
		Voice *voice = &voices[v];
		if (!voice->used)
			continue;
		int n = FFMIN(XSDK_AUDIO_FRAME_SAMPLES, voice->count - voice->at);
		const float *l = voice->left + voice->at, *r = voice->right + voice->at;
		for (int i = 0; i < n; i++) {
			left[i] += l[i] * gain;
			right[i] += r[i] * gain;
		}
		voice->at += n;
		if (voice->at >= voice->count) {
			av_freep(&voice->left);
			av_freep(&voice->right);
			voice->used = false;
		} else {
			playing = true;
		}
	}
	pthread_mutex_unlock(&sounds_lock);
	return playing;
}

static bool sounds_waiting(void)
{
	for (int v = 0; v < SOUND_VOICES; v++)
		if (voices[v].used)
			return true;
	return false;
}

static void *audio_main(void *arg)
{
	Player *p = arg;
	AVFrame *frame = av_frame_alloc();
	struct SwrContext *swr = audio_resampler(p);
	AudioFifo fifo = { 0 };
	int64_t times[AUDIO_TIMES];
	int serials[AUDIO_TIMES];
	int serial = -1;
	bool ended = false;
	if (!frame || !swr || !audio_fifo_alloc(&fifo)) {
		av_log(NULL, AV_LOG_ERROR, "adk_media: no memory for the audio\n");
		goto done;
	}
	for (;;) {
		pthread_mutex_lock(&p->lock);
		while (!p->quit && (!p->playing || (ended && serial == p->serial)))
			pthread_cond_wait(&p->changed, &p->lock);
		bool quit = p->quit;
		int volume = p->volume;
		if (ended && serial != p->serial)
			ended = false;
		pthread_mutex_unlock(&p->lock);
		if (quit)
			break;
		if (audio_fill(p, &fifo, &swr, frame, &serial, &ended) < 0)
			break;
		if (fifo.count < XSDK_AUDIO_FRAME_SAMPLES) {
			// The stream ended: what's left of it, if anything, is padded with silence, and the audio is done.
			if (fifo.count == 0) {
				pthread_mutex_lock(&p->lock);
				if (serial == p->serial)
					p->audio_ended = true;
				pthread_cond_broadcast(&p->changed);
				pthread_mutex_unlock(&p->lock);
				continue;
			}
			for (int c = 0; c < XSDK_AUDIO_CHANNELS; c++)
				memset(fifo.channels[c] + fifo.count, 0, (XSDK_AUDIO_FRAME_SAMPLES - fifo.count) * sizeof(float));
			fifo.count = XSDK_AUDIO_FRAME_SAMPLES;
		}
		float *out;
		NTSTATUS status = xsdk_audio_next_frame(AUDIO_WAIT_MS, &out);
		if (status == STATUS_IO_TIMEOUT)
			continue;
		if (status != STATUS_SUCCESS)
			break;
		float gain = volume / 1000.0f;
		for (int c = 0; c < XSDK_AUDIO_CHANNELS; c++) {
			float *to = out + c * XSDK_AUDIO_FRAME_SAMPLES, *from = fifo.channels[c];
			for (int i = 0; i < XSDK_AUDIO_FRAME_SAMPLES; i++)
				to[i] = from[i] * gain;
		}
		sounds_mix(out);
		int index = p->audio_frames_queued % AUDIO_TIMES;
		times[index] = fifo.head_us;
		serials[index] = serial;
		xsdk_audio_queue_frame();
		audio_fifo_drop(&fifo, XSDK_AUDIO_FRAME_SAMPLES);
		XsdkAudioStats stats;
		xsdk_audio_stats(&stats);
		pthread_mutex_lock(&p->lock);
		p->audio_frames_queued++;
		// The stream's last samples are queued: the audio is done (the loop then waits for a seek).
		if (ended && fifo.count == 0 && serial == p->serial)
			p->audio_ended = true;
		pthread_cond_broadcast(&p->changed);
		// The frame playing now, if it's one of this serial's: the clock is where it is.
		if (stats.played > 0 && stats.played <= (uint32_t)p->audio_frames_queued &&
			(uint32_t)p->audio_frames_queued - stats.played < AUDIO_TIMES) {
			int playing = (stats.played - 1) % AUDIO_TIMES;
			if (serials[playing] == p->serial && times[playing] != AV_NOPTS_VALUE && p->playing)
				set_clock(p, times[playing]);
		}
		pthread_mutex_unlock(&p->lock);
	}
done:
	// Whatever ended the loop, the audio is over: unless the player is closing, the rest plays without it.
	pthread_mutex_lock(&p->lock);
	if (!p->quit)
		av_log(NULL, AV_LOG_ERROR, "adk_media: the audio stopped; playing on without it\n");
	p->audio_gone = p->audio_ended = true;
	queue_clear(&p->audio_queue);
	pthread_cond_broadcast(&p->changed);
	pthread_mutex_unlock(&p->lock);
	audio_fifo_free(&fifo);
	swr_free(&swr);
	av_frame_free(&frame);
	return NULL;
}

static int open_decoder(AVFormatContext *format, int index, bool video, AVCodecContext **out)
{
	AVStream *stream = format->streams[index];
	const AVCodec *codec = avcodec_find_decoder(stream->codecpar->codec_id);
	if (!codec)
		return AVERROR_DECODER_NOT_FOUND;
	AVCodecContext *c = avcodec_alloc_context3(codec);
	if (!c)
		return AVERROR(ENOMEM);
	int r = avcodec_parameters_to_context(c, stream->codecpar);
	if (r >= 0) {
		c->pkt_timebase = stream->time_base;
		if (video) {
			c->thread_count = DECODER_THREADS;
			c->thread_type = FF_THREAD_FRAME | FF_THREAD_SLICE;
		}
		r = avcodec_open2(c, codec, NULL);
	}
	if (r < 0) {
		avcodec_free_context(&c);
		return r;
	}
	*out = c;
	return 0;
}

// Callback I/O's lock and the closing flag of its player (below).
static pthread_mutex_t io_lock;
static volatile bool *io_quit;

static void player_free(Player *p)
{
	pthread_mutex_lock(&p->lock);
	__atomic_store_n(&p->quit, true, __ATOMIC_RELAXED);
	pthread_cond_broadcast(&p->changed);
	pthread_mutex_unlock(&p->lock);
	if (p->audio_open)
		xsdk_audio_close(); // a thread waiting for a frame returns
	if (p->demux_started)
		pthread_join(p->demux_thread, NULL);
	if (p->video_started)
		pthread_join(p->video_thread, NULL);
	if (p->present_started)
		pthread_join(p->present_thread, NULL);
	fifo_clear(&p->decoded);
	for (int i = 0; i < DECODE_AHEAD; i++)
		av_frame_free(&p->decoded.frames[i]);
	if (p->audio_started)
		pthread_join(p->audio_thread, NULL);
	queue_clear(&p->video_queue);
	queue_clear(&p->audio_queue);
	avcodec_free_context(&p->video);
	avcodec_free_context(&p->audio);
	avformat_close_input(&p->format);
	pthread_mutex_lock(&io_lock);
	if (io_quit == (volatile bool *)&p->quit)
		io_quit = NULL;
	pthread_mutex_unlock(&io_lock);
	for (int i = 0; i < VIDEO_BUFFERS; i++) {
		av_free(p->buffers[i]);
		av_frame_free(&p->planes[i]);
	}
	av_buffer_pool_uninit(&p->conv_pool);
	pthread_cond_destroy(&p->changed);
	pthread_mutex_destroy(&p->lock);
	av_free(p);
}

static int start_thread(pthread_t *thread, void *(*main)(void *), Player *p, int hardware_thread)
{
	pthread_attr_t attr;
	pthread_attr_init(&attr);
	pthread_attr_setstacksize(&attr, THREAD_STACK_BYTES);
	int r = pthread_create(thread, &attr, main, p);
	pthread_attr_destroy(&attr);
	if (r)
		return AVERROR(r);
	place(*thread, hardware_thread);
	return 0;
}

// The sounds thread: opens the audio, plays the sounds and silence after them, and closes it.
static void *sounds_main(void *arg)
{
	(void)arg;
	bool open = xsdk_audio_open(0) == STATUS_SUCCESS;
	if (!open)
		av_log(NULL, AV_LOG_ERROR, "adk_media: the audio output didn't open for the sounds\n");
	int quiet = 0;
	for (;;) {
		pthread_mutex_lock(&sounds_lock);
		bool quit = __atomic_load_n(&sounds_quit, __ATOMIC_RELAXED) || !open;
		if (quit || (quiet >= SOUND_TAIL_FRAMES && !sounds_waiting())) {
			// Without the audio, what's waiting is dropped; a player taking it over plays the rest.
			for (int v = 0; v < SOUND_VOICES && !open; v++) {
				av_freep(&voices[v].left);
				av_freep(&voices[v].right);
				voices[v].used = false;
			}
			sounds_done = true;
			pthread_mutex_unlock(&sounds_lock);
			break;
		}
		pthread_mutex_unlock(&sounds_lock);
		float *out;
		NTSTATUS status = xsdk_audio_next_frame(AUDIO_WAIT_MS, &out);
		if (status == STATUS_IO_TIMEOUT)
			continue;
		if (status != STATUS_SUCCESS) {
			open = false;
			continue;
		}
		memset(out, 0, XSDK_AUDIO_FRAME_FLOATS * sizeof(float));
		quiet = sounds_mix(out) ? 0 : quiet + 1;
		xsdk_audio_queue_frame();
	}
	if (open)
		xsdk_audio_close();
	return NULL;
}

// Under players_lock: the sounds thread joined if it's done, or stopped and joined if stop; false if it still runs.
static bool sounds_join(bool stop)
{
	if (!sounds_started)
		return true;
	pthread_mutex_lock(&sounds_lock);
	bool done = sounds_done;
	pthread_mutex_unlock(&sounds_lock);
	if (!done && !stop)
		return false;
	__atomic_store_n(&sounds_quit, true, __ATOMIC_RELAXED);
	pthread_join(sounds_thread, NULL);
	sounds_started = false;
	return true;
}

// Under players_lock: the sounds waiting played, by the player's audio if it has it, or else by the sounds thread.
static void sounds_start(void)
{
	if (player && player->audio_open)
		return;
	if (!sounds_join(false))
		return;
	pthread_mutex_lock(&sounds_lock);
	bool waiting = sounds_waiting();
	sounds_done = false;
	pthread_mutex_unlock(&sounds_lock);
	if (!waiting)
		return;
	__atomic_store_n(&sounds_quit, false, __ATOMIC_RELAXED);
	sounds_started = start_thread(&sounds_thread, sounds_main, NULL, AUDIO_HARDWARE_THREAD) >= 0;
}

// FFmpeg's messages, to the host's log (runtime.c), a line each.
static void log_line(void *avcl, int level, const char *format, va_list args)
{
	(void)avcl;
	if (level > av_log_get_level())
		return;
	char line[512];
	vsnprintf(line, sizeof(line), format, args);
	size_t length = strlen(line);
	while (length && line[length - 1] == '\n')
		line[--length] = '\0';
	if (length)
		xsdk_log_write("ffmpeg: %s", line);
}

// Callback I/O (adk_media_open_io): FFmpeg reads the media, and every playlist, segment and key an HLS stream names,
// from the app instead of the network. Each URL FFmpeg opens is a stream here; opening it, or seeking it, posts a fetch
// that the app takes on a thread of its own (adk_media_io_next) and answers by writing the bytes from that offset on
// (adk_media_io_start, adk_media_io_write, adk_media_io_end). Nothing calls into managed code: the app's thread waits
// in adk_media_io_next. A stream holds at most IO_RING_BYTES the player hasn't read, and adk_media_io_write waits for
// room, so the app reads its source no faster than the player plays: no socket on loopback, and nothing left unread
// in XAM's network memory, one pool of about 270 KB for all the title's sockets (dotnet-runtime-xenon's CONSOLE.md,
// "Sockets"), but what the app's own upstream connection holds. AES-128 segments (crypto+ URLs) are decrypted here.
enum {
	IO_RING_BYTES = 256 * 1024,
	IO_BUFFER_BYTES = 32 * 1024,
	IO_URL_BYTES = 4096,
	IO_REQUESTS = 64,
	IO_WAIT_MS = 50,
	// Fetches again in a row from the same place before a read fails.
	IO_RESUMES = 3,
	// An open the app hasn't answered by then fails.
	IO_OPEN_TIMEOUT_MS = 30000,
	// adk_media_io_next's answers.
	IO_NONE = 0,
	IO_FETCH = 1,
	IO_CANCEL = 2,
	AES_BLOCK = 16,
};

typedef struct IoStream {
	int id;
	// Bumped by each seek: a write or start for an older one is refused, which tells the app to drop that fetch.
	int generation;
	char url[IO_URL_BYTES];
	// Where the current fetch starts and where it should end (exclusive, -1 for the end), the offset of the next byte
	// the player reads, and the whole size (-1 while not known).
	int64_t start, end, pos, size;
	bool started, eof, closed;
	int error;
	// Fetches again from where the player is, after one failed or ended short: a server drops a connection the
	// player, paused, hasn't read from for a while.
	int resumes;
	uint8_t *ring;
	int head, count;
	// crypto+: AES-128-CBC, the key and IV as HLS gave them; the decrypted bytes not yet read.
	struct AVAES *aes;
	uint8_t iv[AES_BLOCK];
	uint8_t plain[IO_BUFFER_BYTES];
	int plain_at, plain_count;
	struct IoStream *next;
} IoStream;

typedef struct {
	int type, stream, generation;
	int64_t offset, end;
} IoRequest;

static pthread_mutex_t io_lock = PTHREAD_MUTEX_INITIALIZER;
// Waited on with the monotonic clock: the console's time of day jumps when an app sets it.
static pthread_cond_t io_changed = PTHREAD_COND_INITIALIZER;
static IoStream *io_streams;
static int io_next_id = 1;
static IoRequest io_requests[IO_REQUESTS];
static int io_request_head, io_request_count;
// Set while a player of callback I/O is open, and its reads end once it closes.
static volatile bool *io_quit;

static void io_timeout(struct timespec *at, int ms)
{
	clock_gettime(CLOCK_MONOTONIC, at);
	// long is 32 bits: 30 s in nanoseconds doesn't fit.
	at->tv_sec += ms / 1000;
	at->tv_nsec += (long)(ms % 1000) * 1000000;
	at->tv_sec += at->tv_nsec / 1000000000;
	at->tv_nsec %= 1000000000;
}

static void io_wait(int ms)
{
	struct timespec at;
	io_timeout(&at, ms);
	pthread_cond_clockwait(&io_changed, &io_lock, CLOCK_MONOTONIC, &at);
}

static bool io_quitting(void)
{
	return io_quit && __atomic_load_n(io_quit, __ATOMIC_RELAXED);
}

static IoStream *io_find(int id)
{
	for (IoStream *s = io_streams; s; s = s->next)
		if (s->id == id)
			return s;
	return NULL;
}

// Under io_lock. The oldest request goes if the queue is full: a fetch the app never saw just times out.
static void io_post(int type, const IoStream *s)
{
	if (io_request_count == IO_REQUESTS) {
		io_request_head = (io_request_head + 1) % IO_REQUESTS;
		io_request_count--;
	}
	IoRequest *r = &io_requests[(io_request_head + io_request_count++) % IO_REQUESTS];
	*r = (IoRequest){ type, s->id, s->generation, s->start, s->end };
	pthread_cond_broadcast(&io_changed);
}

// Under io_lock: drops what the stream holds and asks for it again from offset.
static void io_refetch(IoStream *s, int64_t offset)
{
	if (s->generation >= 0)
		io_post(IO_CANCEL, s);
	s->generation++;
	s->start = s->pos = offset;
	s->started = s->eof = false;
	s->error = 0;
	s->head = s->count = 0;
	io_post(IO_FETCH, s);
}

// Under io_lock: moves up to bytes of what the ring holds to out.
static int io_take(IoStream *s, uint8_t *out, int bytes)
{
	int n = FFMIN(bytes, s->count);
	int first = FFMIN(n, IO_RING_BYTES - s->head);
	memcpy(out, s->ring + s->head, first);
	memcpy(out + first, s->ring, n - first);
	s->head = (s->head + n) % IO_RING_BYTES;
	s->count -= n;
	if (n)
		pthread_cond_broadcast(&io_changed);
	return n;
}

// Under io_lock: waits until the stream has bytes, has ended or failed, or the player closes. 0 once there are bytes.
static int io_wait_data(IoStream *s, int want)
{
	while (s->count < want) {
		if (s->error)
			return s->error;
		if (s->eof)
			return s->count ? 0 : AVERROR_EOF;
		if (io_quitting())
			return AVERROR_EXIT;
		io_wait(IO_WAIT_MS);
	}
	return 0;
}

// Decrypts what has come, holding back the last block until the end, whose padding (PKCS#7) goes.
static int io_read_crypto(IoStream *s, uint8_t *buf, int size)
{
	while (s->plain_count == 0) {
		int r = io_wait_data(s, 2 * AES_BLOCK);
		if (r < 0 && r != AVERROR_EOF)
			return r;
		int blocks = s->count / AES_BLOCK;
		if (!s->eof && r == 0)
			blocks--;
		blocks = FFMIN(blocks, (int)sizeof(s->plain) / AES_BLOCK);
		if (blocks <= 0)
			return s->eof ? AVERROR_EOF : AVERROR(EIO);
		uint8_t cipher[sizeof(s->plain)];
		io_take(s, cipher, blocks * AES_BLOCK);
		av_aes_crypt(s->aes, s->plain, cipher, blocks, s->iv, 1);
		s->plain_at = 0;
		s->plain_count = blocks * AES_BLOCK;
		if (s->eof && s->count < AES_BLOCK) {
			int pad = s->plain[s->plain_count - 1];
			if (pad >= 1 && pad <= AES_BLOCK && pad <= s->plain_count)
				s->plain_count -= pad;
			if (s->plain_count == 0)
				return AVERROR_EOF;
		}
	}
	int n = FFMIN(size, s->plain_count);
	memcpy(buf, s->plain + s->plain_at, n);
	s->plain_at += n;
	s->plain_count -= n;
	return n;
}

static int io_read(void *opaque, uint8_t *buf, int size)
{
	int id = (int)(intptr_t)opaque;
	pthread_mutex_lock(&io_lock);
	IoStream *s = io_find(id);
	int r = AVERROR(EINVAL);
	if (s && s->aes) {
		r = io_read_crypto(s, buf, size);
	} else if (s) {
		while ((r = io_wait_data(s, 1)) < 0 && r != AVERROR_EXIT && s->size > 0 && s->pos < s->size &&
			   (s->end < 0 || s->pos < s->end) && s->resumes < IO_RESUMES) {
			s->resumes++;
			av_log(NULL, AV_LOG_WARNING, "adkmedia: %s ended at %lld of %lld (%s), fetching from there again\n",
				   s->url, (long long)s->pos, (long long)s->size, av_err2str(r));
			io_refetch(s, s->pos);
		}
		if (r == 0) {
			r = io_take(s, buf, size);
			s->pos += r;
			if (r)
				s->resumes = 0;
		}
	}
	pthread_mutex_unlock(&io_lock);
	return r;
}

static int64_t io_seek(void *opaque, int64_t offset, int whence)
{
	int id = (int)(intptr_t)opaque;
	pthread_mutex_lock(&io_lock);
	IoStream *s = io_find(id);
	int64_t r = AVERROR(EINVAL);
	if (s && (whence & AVSEEK_SIZE)) {
		r = s->size >= 0 ? s->size : AVERROR(ENOSYS);
	} else if (s && !s->aes) {
		int64_t to = (whence & ~AVSEEK_FORCE) == SEEK_SET ? offset :
			(whence & ~AVSEEK_FORCE) == SEEK_CUR ? s->pos + offset :
			(whence & ~AVSEEK_FORCE) == SEEK_END && s->size >= 0 ? s->size + offset : -1;
		if (to < 0) {
			r = AVERROR(EINVAL);
		} else if (to >= s->pos && to - s->pos <= s->count) {
			// Ahead within what has come: skip to it.
			int skip = (int)(to - s->pos);
			s->head = (s->head + skip) % IO_RING_BYTES;
			s->count -= skip;
			s->pos = to;
			pthread_cond_broadcast(&io_changed);
			r = to;
		} else {
			io_refetch(s, to);
			r = to;
		}
	} else if (s) {
		r = AVERROR(ENOSYS);
	}
	pthread_mutex_unlock(&io_lock);
	return r;
}

static int64_t io_option(AVDictionary *options, const char *key, int64_t fallback)
{
	AVDictionaryEntry *e = av_dict_get(options, key, NULL, 0);
	return e ? strtoll(e->value, NULL, 10) : fallback;
}

static bool io_hex(const char *hex, uint8_t out[AES_BLOCK])
{
	if (!hex || strlen(hex) != 2 * AES_BLOCK)
		return false;
	for (int i = 0; i < AES_BLOCK; i++) {
		unsigned v;
		if (sscanf(hex + 2 * i, "%2x", &v) != 1)
			return false;
		out[i] = (uint8_t)v;
	}
	return true;
}

static void io_free(IoStream *s)
{
	av_free(s->aes);
	av_free(s->ring);
	av_free(s);
}

static int io_open(AVFormatContext *format, AVIOContext **pb, const char *url, int flags, AVDictionary **options)
{
	(void)format;
	if (flags & AVIO_FLAG_WRITE)
		return AVERROR(ENOSYS);
	IoStream *s = av_mallocz(sizeof(*s));
	if (!s)
		return AVERROR(ENOMEM);
	s->ring = av_malloc(IO_RING_BYTES);
	// HLS's AES-128 segments: crypto+<url> or crypto:<url>, the key and IV in the options.
	const char *inner = url;
	if (!strncmp(url, "crypto+", 7) || !strncmp(url, "crypto:", 7)) {
		uint8_t key[AES_BLOCK];
		inner = url + 7;
		s->aes = av_aes_alloc();
		if (!options || !io_hex(av_dict_get(*options, "key", NULL, 0) ? av_dict_get(*options, "key", NULL, 0)->value : NULL, key) ||
			!io_hex(av_dict_get(*options, "iv", NULL, 0) ? av_dict_get(*options, "iv", NULL, 0)->value : NULL, s->iv) ||
			!s->aes || av_aes_init(s->aes, key, 128, 1) < 0) {
			io_free(s);
			return AVERROR(EINVAL);
		}
	}
	if (!s->ring || strlen(inner) >= IO_URL_BYTES) {
		io_free(s);
		return AVERROR(ENOMEM);
	}
	strcpy(s->url, inner);
	s->size = -1;
	s->end = options ? io_option(*options, "end_offset", -1) : -1;
	if (s->end == 0)
		s->end = -1;
	int64_t offset = options ? io_option(*options, "offset", 0) : 0;

	pthread_mutex_lock(&io_lock);
	s->id = io_next_id++;
	s->next = io_streams;
	io_streams = s;
	s->generation = -1;
	io_refetch(s, offset);
	// Waits for the app to answer, so that a URL it can't fetch fails here, as FFmpeg's own would.
	struct timespec deadline;
	io_timeout(&deadline, IO_OPEN_TIMEOUT_MS);
	int r = 0;
	// An empty answer (adk_media_io_end without a start) opens too, and reads as the end.
	while (!s->started && !s->error && !s->eof) {
		if (io_quitting()) {
			r = AVERROR_EXIT;
			break;
		}
		struct timespec now;
		clock_gettime(CLOCK_MONOTONIC, &now);
		if (now.tv_sec > deadline.tv_sec || (now.tv_sec == deadline.tv_sec && now.tv_nsec >= deadline.tv_nsec)) {
			r = AVERROR(ETIMEDOUT);
			break;
		}
		io_wait(IO_WAIT_MS);
	}
	if (!r && s->error && !s->started)
		r = s->error;
	int id = s->id;
	bool seekable = s->size > 0 && !s->aes;
	if (r < 0) {
		io_post(IO_CANCEL, s);
		IoStream **link = &io_streams;
		while (*link != s)
			link = &(*link)->next;
		*link = s->next;
		io_free(s);
	}
	pthread_mutex_unlock(&io_lock);
	if (r < 0)
		return r;
	uint8_t *buffer = av_malloc(IO_BUFFER_BYTES);
	*pb = buffer ? avio_alloc_context(buffer, IO_BUFFER_BYTES, 0, (void *)(intptr_t)id, io_read, NULL, io_seek) : NULL;
	if (!*pb) {
		av_free(buffer);
		pthread_mutex_lock(&io_lock);
		IoStream **link = &io_streams;
		while (*link && (*link)->id != id)
			link = &(*link)->next;
		if (*link) {
			IoStream *dead = *link;
			io_post(IO_CANCEL, dead);
			*link = dead->next;
			io_free(dead);
		}
		pthread_mutex_unlock(&io_lock);
		return AVERROR(ENOMEM);
	}
	(*pb)->seekable = seekable ? AVIO_SEEKABLE_NORMAL : 0;
	return 0;
}

static int io_close(AVFormatContext *format, AVIOContext *pb)
{
	(void)format;
	if (!pb)
		return 0;
	int id = (int)(intptr_t)pb->opaque;
	pthread_mutex_lock(&io_lock);
	IoStream **link = &io_streams;
	while (*link && (*link)->id != id)
		link = &(*link)->next;
	if (*link) {
		IoStream *s = *link;
		io_post(IO_CANCEL, s);
		*link = s->next;
		io_free(s);
	}
	pthread_mutex_unlock(&io_lock);
	av_freep(&pb->buffer);
	avio_context_free(&pb);
	return 0;
}

// The app's side. Waits up to timeout_ms for a request: IO_FETCH, the stream's bytes from out[0] on, to out[1]
// (exclusive, -1 for the end), its URL from adk_media_io_url, answered with adk_media_io_start and then the bytes; or
// IO_CANCEL, the fetch for that stream and generation no longer wanted. 0 for none yet.
int adk_media_io_next(int timeout_ms, int32_t *stream_generation, int64_t *out)
{
	pthread_mutex_lock(&io_lock);
	if (io_request_count == 0 && timeout_ms > 0)
		io_wait(timeout_ms);
	int type = IO_NONE;
	if (io_request_count) {
		IoRequest r = io_requests[io_request_head];
		io_request_head = (io_request_head + 1) % IO_REQUESTS;
		io_request_count--;
		type = r.type;
		stream_generation[0] = r.stream;
		stream_generation[1] = r.generation;
		out[0] = r.offset;
		out[1] = r.end;
	}
	pthread_mutex_unlock(&io_lock);
	return type;
}

// The URL of a stream, NUL-terminated, into buffer. 0, or AVERROR(ENOENT) for a stream closed since.
int adk_media_io_url(int stream, char *buffer, int bytes)
{
	pthread_mutex_lock(&io_lock);
	IoStream *s = io_find(stream);
	int r = AVERROR(ENOENT);
	if (s && bytes > 0) {
		snprintf(buffer, bytes, "%s", s->url);
		r = 0;
	}
	pthread_mutex_unlock(&io_lock);
	return r;
}

// A fetch begins: size the stream's whole size (-1 if not known), or error (negative, an AVERROR) if it can't be
// fetched. 0, or AVERROR(ESTALE) for a fetch no longer wanted.
int adk_media_io_start(int stream, int generation, int64_t size, int error)
{
	pthread_mutex_lock(&io_lock);
	IoStream *s = io_find(stream);
	int r = AVERROR(ESTALE);
	if (s && s->generation == generation) {
		if (error < 0)
			s->error = error;
		else
			s->started = true;
		if (size >= 0)
			s->size = size;
		pthread_cond_broadcast(&io_changed);
		r = 0;
	}
	pthread_mutex_unlock(&io_lock);
	return r;
}

// Hands over up to bytes of the fetch's data, waiting up to timeout_ms for room: the count taken, 0 if none was free,
// or AVERROR(ESTALE) once the fetch is no longer wanted (the stream closed or sought elsewhere): stop then.
int adk_media_io_write(int stream, int generation, const uint8_t *data, int bytes, int timeout_ms)
{
	pthread_mutex_lock(&io_lock);
	int r = AVERROR(ESTALE);
	struct timespec deadline;
	io_timeout(&deadline, timeout_ms);
	for (;;) {
		IoStream *s = io_find(stream);
		if (!s || s->generation != generation || io_quitting()) {
			r = AVERROR(ESTALE);
			break;
		}
		int room = IO_RING_BYTES - s->count;
		if (room > 0) {
			int n = FFMIN(room, bytes);
			int tail = (s->head + s->count) % IO_RING_BYTES;
			int first = FFMIN(n, IO_RING_BYTES - tail);
			memcpy(s->ring + tail, data, first);
			memcpy(s->ring, data + first, n - first);
			s->count += n;
			pthread_cond_broadcast(&io_changed);
			r = n;
			break;
		}
		if (pthread_cond_clockwait(&io_changed, &io_lock, CLOCK_MONOTONIC, &deadline) == ETIMEDOUT) {
			r = 0;
			break;
		}
	}
	pthread_mutex_unlock(&io_lock);
	return r;
}

// The fetch is over: at the end (error 0) or failed (a negative AVERROR). 0, or AVERROR(ESTALE).
int adk_media_io_end(int stream, int generation, int error)
{
	pthread_mutex_lock(&io_lock);
	IoStream *s = io_find(stream);
	int r = AVERROR(ESTALE);
	if (s && s->generation == generation) {
		if (error < 0)
			s->error = error;
		s->eof = true;
		pthread_cond_broadcast(&io_changed);
		r = 0;
	}
	pthread_mutex_unlock(&io_lock);
	return r;
}

// Ends a read that waits (on the network) once the player is closing.
static int interrupted(void *opaque)
{
	Player *p = opaque;
	return __atomic_load_n(&p->quit, __ATOMIC_RELAXED);
}

static Player *find(int id)
{
	return player && player->id == id ? player : NULL;
}

// Opens url: a path (the runtime's form, /game:/dir/file, or a drive's, hdd:\dir\file) or an http:// URL. Reads its
// header and the start of its streams, so it can take seconds over the network: call it off the UI thread. The
// player's id (> 0), paused at the start; AVERROR(EBUSY) while another player is open.
static int open_player(const char *url, bool callback_io)
{
	static bool once;
	pthread_mutex_lock(&players_lock);
	if (!once) {
		once = true;
		// Errors only: libswscale warns, each time a player opens, that its YUV to RGB has no faster path here.
		av_log_set_level(AV_LOG_ERROR);
		av_log_set_callback(log_line);
		av_xsdk_set_hardware_threads(DECODER_HARDWARE_THREADS);
	}
	if (player) {
		pthread_mutex_unlock(&players_lock);
		return AVERROR(EBUSY);
	}
	Player *p = av_mallocz(sizeof(*p));
	if (!p) {
		pthread_mutex_unlock(&players_lock);
		return AVERROR(ENOMEM);
	}
	pthread_mutex_init(&p->lock, NULL);
	pthread_cond_init(&p->changed, NULL);
	p->video_index = p->audio_index = -1;
	p->ready = p->locked = -1;
	p->volume = 1000;

	// FFmpeg would take a drive (game:, hdd:) for a protocol's name: a path without "://" goes as file:.
	char path[1024];
	snprintf(path, sizeof(path), "%s%s", strstr(url, "://") ? "" : "file:", url);
	p->format = avformat_alloc_context();
	if (!p->format) {
		player_free(p);
		pthread_mutex_unlock(&players_lock);
		return AVERROR(ENOMEM);
	}
	p->format->interrupt_callback = (AVIOInterruptCB){ interrupted, p };
	if (callback_io) {
		p->format->io_open = io_open;
		p->format->io_close2 = io_close;
		io_quit = (volatile bool *)&p->quit;
		snprintf(path, sizeof(path), "%s", url);
	}
	AVDictionary *options = NULL;
	if (callback_io) {
		// The HLS demuxer's keep-alive reuses the HTTP connection behind a segment's AVIOContext for the next one,
		// and asserts there is one: callback I/O has none. Each segment is a fetch of its own instead.
		av_dict_set(&options, "http_persistent", "0", 0);
		av_dict_set(&options, "http_multiple", "0", 0);
	} else if (strstr(url, "://") && strncmp(url, "file:", 5) && !strstr(url, "://127.0.0.1") &&
			   !strstr(url, "://localhost"))
		av_dict_set(&options, "recv_buffer_size", NETWORK_RECEIVE_BUFFER, 0);
	int r = avformat_open_input(&p->format, path, NULL, &options);
	av_dict_free(&options);
	if (r >= 0)
		r = avformat_find_stream_info(p->format, NULL);
	if (r >= 0) {
		p->video_index = av_find_best_stream(p->format, AVMEDIA_TYPE_VIDEO, -1, -1, NULL, 0);
		p->audio_index = av_find_best_stream(p->format, AVMEDIA_TYPE_AUDIO, -1, p->video_index, NULL, 0);
		if (p->video_index < 0 && p->audio_index < 0)
			r = AVERROR_STREAM_NOT_FOUND;
	}
	if (r >= 0 && p->video_index >= 0) {
		if (open_decoder(p->format, p->video_index, true, &p->video) < 0) {
			av_log(NULL, AV_LOG_ERROR, "adk_media: no decoder for the video\n");
			p->video_index = -1;
		} else {
			p->width = p->video->width;
			p->height = p->video->height;
			p->pitch = FFALIGN(p->width * 4, 64);
			for (int i = 0; i < VIDEO_BUFFERS && r >= 0; i++) {
				p->planes[i] = av_frame_alloc();
				if (!p->planes[i])
					r = AVERROR(ENOMEM);
			}
		}
	}
	if (r >= 0 && p->audio_index >= 0) {
		if (open_decoder(p->format, p->audio_index, false, &p->audio) < 0) {
			av_log(NULL, AV_LOG_ERROR, "adk_media: no decoder for the audio\n");
			p->audio_index = -1;
		} else if (!sounds_join(true) || xsdk_audio_open(0) != STATUS_SUCCESS) {
			av_log(NULL, AV_LOG_ERROR, "adk_media: the audio output didn't open\n");
			avcodec_free_context(&p->audio);
			p->audio_index = -1;
		} else {
			p->audio_open = true;
		}
	}
	if (r >= 0 && p->video_index < 0 && p->audio_index < 0)
		r = AVERROR_DECODER_NOT_FOUND;
	if (r >= 0) {
		r = start_thread(&p->demux_thread, demux_main, p, DEMUX_HARDWARE_THREAD);
		p->demux_started = r >= 0;
	}
	if (r >= 0 && p->video_index >= 0) {
		for (int i = 0; i < DECODE_AHEAD && r >= 0; i++)
			r = (p->decoded.frames[i] = av_frame_alloc()) ? 0 : AVERROR(ENOMEM);
		p->decoded.ended_serial = -1;
		// As many frames ahead as DECODE_AHEAD_BYTES holds, 4:2:0 at the stream's depth.
		const AVCodecParameters *par = p->format->streams[p->video_index]->codecpar;
		const AVPixFmtDescriptor *desc = av_pix_fmt_desc_get(par->format);
		const int64_t frame_bytes = FFMAX((int64_t)par->width * par->height * 3 / 2, 1) *
			(desc && desc->comp[0].depth > 8 ? 2 : 1);
		p->decoded.limit = (int)av_clip64(DECODE_AHEAD_BYTES / frame_bytes, 4, DECODE_AHEAD);
	}
	if (r >= 0 && p->video_index >= 0) {
		r = start_thread(&p->video_thread, video_main, p, VIDEO_HARDWARE_THREAD);
		p->video_started = r >= 0;
	}
	if (r >= 0 && p->video_index >= 0) {
		r = start_thread(&p->present_thread, present_main, p, PRESENT_HARDWARE_THREAD);
		p->present_started = r >= 0;
	}
	if (r >= 0 && p->audio_index >= 0) {
		r = start_thread(&p->audio_thread, audio_main, p, AUDIO_HARDWARE_THREAD);
		p->audio_started = r >= 0;
	}
	if (r < 0) {
		player_free(p);
		pthread_mutex_unlock(&players_lock);
		return r;
	}
	p->id = next_id++;
	player = p;
	pthread_mutex_unlock(&players_lock);
	return p->id;
}

// Opens a file or a URL, paused at its start: the player's id (from 1), or an AVERROR. A path without "://" is a file.
int adk_media_open(const char *url)
{
	return open_player(url, false);
}

// Opens url as adk_media_open does, but with every byte of it, and of each URL an HLS playlist names, fetched by the
// app (callback I/O, above): url is only a name to the player, which passes it back in adk_media_io_url.
int adk_media_open_io(const char *url)
{
	return open_player(url, true);
}

// out[0] the duration (ms, -1 if not known), out[1] and out[2] the video's width and height (0 without video), out[3]
// and out[4] the audio's channels and rate (0 without audio), out[5] and out[6] the video's frame rate as a fraction.
int adk_media_info(int id, int32_t *out)
{
	Player *p = find(id);
	if (!p)
		return AVERROR(EINVAL);
	out[0] = p->format->duration == AV_NOPTS_VALUE ? -1 : (int32_t)(p->format->duration / 1000);
	out[1] = p->video_index >= 0 ? p->width : 0;
	out[2] = p->video_index >= 0 ? p->height : 0;
	out[3] = p->audio_index >= 0 ? p->audio->ch_layout.nb_channels : 0;
	out[4] = p->audio_index >= 0 ? p->audio->sample_rate : 0;
	AVRational rate = p->video_index >= 0 ? av_guess_frame_rate(p->format, p->format->streams[p->video_index], NULL)
		: (AVRational){ 0, 1 };
	out[5] = rate.num;
	out[6] = rate.den;
	return 0;
}

// The video's and the audio's decoders' and the container's names into buffer, as "h264 aac mov,mp4,m4a,3gp,3g2,mj2".
int adk_media_codecs(int id, char *buffer, int bytes)
{
	Player *p = find(id);
	if (!p || bytes <= 0)
		return AVERROR(EINVAL);
	snprintf(buffer, (size_t)bytes, "%s %s %s", p->video ? p->video->codec->name : "-",
		p->audio ? p->audio->codec->name : "-", p->format->iformat->name);
	return 0;
}

static int set_playing(int id, bool playing)
{
	Player *p = find(id);
	if (!p)
		return AVERROR(EINVAL);
	pthread_mutex_lock(&p->lock);
	if (p->playing != playing) {
		set_clock(p, clock_now(p));
		p->playing = playing;
	}
	pthread_cond_broadcast(&p->changed);
	pthread_mutex_unlock(&p->lock);
	return 0;
}

int adk_media_play(int id)
{
	return set_playing(id, true);
}

int adk_media_pause(int id)
{
	return set_playing(id, false);
}

// Seeks to ms from the start, to the key frame at or before it, then shows from ms on; playing or paused, as it was.
int adk_media_seek(int id, int ms)
{
	Player *p = find(id);
	if (!p)
		return AVERROR(EINVAL);
	pthread_mutex_lock(&p->lock);
	p->seek_requested = true;
	p->seek_us = (int64_t)FFMAX(ms, 0) * 1000;
	set_clock(p, p->seek_us);
	pthread_cond_broadcast(&p->changed);
	pthread_mutex_unlock(&p->lock);
	return 0;
}

// The time playing, in ms from the start.
int adk_media_position(int id)
{
	Player *p = find(id);
	if (!p)
		return AVERROR(EINVAL);
	pthread_mutex_lock(&p->lock);
	int64_t us = clock_now(p);
	if (p->format->duration != AV_NOPTS_VALUE)
		us = FFMIN(us, p->format->duration);
	pthread_mutex_unlock(&p->lock);
	return (int)(FFMAX(us, 0) / 1000);
}

// STATE_PAUSED, STATE_PLAYING, STATE_ENDED (every stream played to its end; it stays paused there) or STATE_FAILED.
int adk_media_state(int id)
{
	Player *p = find(id);
	if (!p)
		return AVERROR(EINVAL);
	pthread_mutex_lock(&p->lock);
	bool ended = p->demux_ended && !p->seek_requested && (p->video_index < 0 || p->video_ended) &&
		(p->audio_index < 0 || p->audio_ended);
	if (ended && p->playing) {
		set_clock(p, clock_now(p));
		p->playing = false;
	}
	int state = p->failed ? STATE_FAILED : ended ? STATE_ENDED : p->playing ? STATE_PLAYING : STATE_PAUSED;
	pthread_mutex_unlock(&p->lock);
	return state;
}

// 0-1000; 1000, the default, as decoded.
int adk_media_set_volume(int id, int per_mille)
{
	Player *p = find(id);
	if (!p)
		return AVERROR(EINVAL);
	pthread_mutex_lock(&p->lock);
	p->volume = FFMAX(0, FFMIN(per_mille, 1000));
	pthread_mutex_unlock(&p->lock);
	return 0;
}

// Under lock: takes the newest frame of the kind given for the caller (the ready one, and the one held before goes
// back), its buffer's index; -1 if there's none, or the newest is of the other kind.
static int lock_newest(Player *p, int kind)
{
	int locked = p->locked >= 0 ? p->locked : p->ready;
	if (locked < 0)
		return -1;
	if (p->ready >= 0 && p->ready != locked)
		locked = p->ready;
	if (!(p->kinds[locked] & kind))
		return -1;
	p->locked = locked;
	if (p->ready == locked)
		p->ready = -1;
	return locked;
}

// The video frame due now, BGRA (bytes B, G, R, A, Avalonia's Bgra8888), held for the caller until
// adk_media_unlock_frame: *pixels, and out[0] its width, out[1] its height, out[2] its bytes a row, out[3] its number
// (from 1, one more for each frame shown). 1 with a frame, 0 before the first, or while the output is planes.
int adk_media_lock_frame(int id, uint8_t **pixels, int32_t *out)
{
	Player *p = find(id);
	if (!p)
		return AVERROR(EINVAL);
	pthread_mutex_lock(&p->lock);
	int locked = lock_newest(p, HOLDS_BGRA);
	if (locked >= 0) {
		*pixels = p->buffers[locked];
		out[0] = p->width;
		out[1] = p->height;
		out[2] = p->pitch;
		out[3] = p->ready_number[locked];
	}
	pthread_mutex_unlock(&p->lock);
	return locked >= 0;
}

// What the video thread makes of each frame from now on: OUTPUT_BGRA (0, the default) for adk_media_lock_frame, or
// OUTPUT_PLANES (1) for adk_media_lock_planes. Frames made before stay as they were.
int adk_media_set_output(int id, int output)
{
	Player *p = find(id);
	if (!p || (output != OUTPUT_BGRA && output != OUTPUT_PLANES))
		return AVERROR(EINVAL);
	pthread_mutex_lock(&p->lock);
	p->output = output;
	pthread_mutex_unlock(&p->lock);
	return 0;
}

// The video frame due now as 8-bit 4:2:0 planes (adk_media_set_output), held for the caller until
// adk_media_unlock_frame: planes[0] Y, planes[1] U (Cb) and planes[2] V (Cr), the chroma half the width and height
// rounded up; out[0] the width, out[1] the height, out[2] to out[4] each plane's bytes a row, out[5] the frame's number
// (as adk_media_lock_frame's), out[6] its matrix, 709 for BT.709 or 601 for BT.601 (the file's, or by its height when
// it doesn't say), and out[7] 1 for full range (0-255), 0 for video range (Y 16-235). 1 with a frame, 0 before the
// first, or while the output is BGRA.
int adk_media_lock_planes(int id, uint8_t **planes, int32_t *out)
{
	Player *p = find(id);
	if (!p)
		return AVERROR(EINVAL);
	pthread_mutex_lock(&p->lock);
	int locked = lock_newest(p, HOLDS_PLANES);
	if (locked >= 0) {
		const AVFrame *f = p->planes[locked];
		for (int i = 0; i < 3; i++) {
			planes[i] = f->data[i];
			out[2 + i] = f->linesize[i];
		}
		out[0] = f->width;
		out[1] = f->height;
		out[5] = p->ready_number[locked];
		out[6] = f->colorspace == AVCOL_SPC_BT709 ? 709 :
			f->colorspace == AVCOL_SPC_BT470BG || f->colorspace == AVCOL_SPC_SMPTE170M ? 601 :
			f->height > 576 ? 709 : 601;
		out[7] = f->color_range == AVCOL_RANGE_JPEG || f->format == AV_PIX_FMT_YUVJ420P;
	}
	pthread_mutex_unlock(&p->lock);
	return locked >= 0;
}

// Hands the frame adk_media_lock_frame gave back; it stays the one given until a newer one is ready.
int adk_media_unlock_frame(int id)
{
	Player *p = find(id);
	if (!p)
		return AVERROR(EINVAL);
	pthread_mutex_lock(&p->lock);
	if (p->locked >= 0 && p->ready < 0)
		p->ready = p->locked; // still the newest: given again next time
	p->locked = -1;
	pthread_mutex_unlock(&p->lock);
	return 0;
}

// out[0] video frames decoded, out[1] shown, out[2] dropped late, out[3] audio frames queued, out[4] and out[5] the
// kernel's played and silent counts (xsdk_audio_stats), out[6] and out[7] packets queued (video, audio).
int adk_media_stats(int id, int32_t *out)
{
	Player *p = find(id);
	if (!p)
		return AVERROR(EINVAL);
	XsdkAudioStats stats = { 0 };
	if (p->audio_open)
		xsdk_audio_stats(&stats);
	pthread_mutex_lock(&p->lock);
	out[0] = p->frames_decoded;
	out[1] = p->frames_shown;
	out[2] = p->frames_dropped;
	out[3] = p->audio_frames_queued;
	out[4] = (int32_t)stats.played;
	out[5] = (int32_t)stats.silent;
	out[6] = p->video_queue.count;
	out[7] = p->audio_queue.count;
	pthread_mutex_unlock(&p->lock);
	return 0;
}

// What a player's statistics show, as "key=value" lines into buffer: the streams as FFmpeg describes them
// (avcodec_string), the bit rates the file gives, the bytes read so far, the queues, the clock and the time of the
// frame shown last, the decoder's threads and how much of its work it skips to keep up.
int adk_media_details(int id, char *buffer, int bytes)
{
	Player *p = find(id);
	if (!p || bytes <= 0)
		return AVERROR(EINVAL);
	char video[256] = "", audio[256] = "";
	if (p->video)
		avcodec_string(video, sizeof(video), p->video, 0);
	if (p->audio)
		avcodec_string(audio, sizeof(audio), p->audio, 0);
	int64_t video_rate = p->video_index >= 0 ? p->format->streams[p->video_index]->codecpar->bit_rate : 0;
	int64_t audio_rate = p->audio_index >= 0 ? p->format->streams[p->audio_index]->codecpar->bit_rate : 0;
	pthread_mutex_lock(&p->lock);
	int64_t read = p->bytes_read, video_queue = p->video_queue.bytes, audio_queue = p->audio_queue.bytes;
	int64_t clock = clock_now(p), shown = p->shown_us;
	int output = p->output;
	int ahead = p->decoded.count, ahead_limit = p->decoded.limit, no_buffer = p->dropped_no_buffer;
	int resyncs = p->resyncs;
	pthread_mutex_unlock(&p->lock);
	snprintf(buffer, (size_t)bytes,
		"video=%s\naudio=%s\ncontainer=%s\nbitrate=%" PRId64 "\nvideo_bitrate=%" PRId64 "\naudio_bitrate=%" PRId64 "\n"
		"read_bytes=%" PRId64 "\nvideo_queue_bytes=%" PRId64 "\naudio_queue_bytes=%" PRId64 "\nclock_ms=%" PRId64 "\n"
		"shown_ms=%" PRId64 "\ndecoder_threads=%d\nthreading=%s\nscale_threads=%d\nskip=%d\noutput=%s\n"
		"frames_ahead=%d\nframes_ahead_limit=%d\ndropped_no_buffer=%d\nresyncs=%d\n",
		video, audio, p->format->iformat->long_name ? p->format->iformat->long_name : p->format->iformat->name,
		p->format->bit_rate, video_rate, audio_rate, read, video_queue, audio_queue, clock / 1000, shown / 1000,
		p->video ? p->video->thread_count : 0,
		!p->video ? "-" : p->video->active_thread_type == FF_THREAD_FRAME ? "frame" :
			p->video->active_thread_type == FF_THREAD_SLICE ? "slice" : "none",
		SCALE_THREADS, p->skip_level, output == OUTPUT_PLANES ? "planes" : "bgra", ahead, ahead_limit, no_buffer,
		resyncs);
	return 0;
}

// The C library's heap in use, in KB: what malloc holds in its heap and the blocks it mapped apart (FFmpeg's frames),
// for a check that opening and closing players gives the memory back.
int adk_media_heap_kb(void)
{
	struct mallinfo info = mallinfo();
	return (int)(((size_t)info.uordblks + (size_t)info.hblkhd) / 1024);
}

// Stops the player and frees it, its frames with it: a frame locked is gone too.
int adk_media_close(int id)
{
	pthread_mutex_lock(&players_lock);
	Player *p = find(id);
	if (!p) {
		pthread_mutex_unlock(&players_lock);
		return AVERROR(EINVAL);
	}
	player = NULL;
	player_free(p);
	sounds_start();
	pthread_mutex_unlock(&players_lock);
	return 0;
}

// Plays a sound over whatever else plays: frames samples of 16-bit PCM at 48 kHz, channels 1 (mono) or 2 (left and
// right interleaved), copied, so pcm can go once this returns. Up to 8 play at once; a 9th takes the place of the one
// nearest its end. 0, or AVERROR(EINVAL) for a sound it can't play.
int adk_media_sound(const int16_t *pcm, int frames, int channels)
{
	if (!pcm || frames <= 0 || frames > SOUND_MAX_SAMPLES || (channels != 1 && channels != 2))
		return AVERROR(EINVAL);
	float *left = av_malloc(frames * sizeof(float)), *right = av_malloc(frames * sizeof(float));
	if (!left || !right) {
		av_free(left);
		av_free(right);
		return AVERROR(ENOMEM);
	}
	for (int i = 0; i < frames; i++) {
		left[i] = pcm[i * channels] / 32768.0f;
		right[i] = pcm[i * channels + channels - 1] / 32768.0f;
	}
	pthread_mutex_lock(&players_lock);
	pthread_mutex_lock(&sounds_lock);
	int slot = -1, least = INT_MAX;
	for (int v = 0; v < SOUND_VOICES && slot < 0; v++) {
		if (!voices[v].used)
			slot = v;
		else if (voices[v].count - voices[v].at < least)
			least = voices[v].count - voices[v].at;
	}
	if (slot < 0) {
		for (int v = 0; v < SOUND_VOICES; v++)
			if (voices[v].count - voices[v].at == least)
				slot = v;
		av_freep(&voices[slot].left);
		av_freep(&voices[slot].right);
	}
	voices[slot] = (Voice){ .left = left, .right = right, .count = frames, .at = 0, .used = true };
	pthread_mutex_unlock(&sounds_lock);
	sounds_start();
	pthread_mutex_unlock(&players_lock);
	return 0;
}

// The sounds' volume, 0 to 1000 (as loud as they are), apart from a player's.
int adk_media_sound_volume(int per_mille)
{
	if (per_mille < 0 || per_mille > 1000)
		return AVERROR(EINVAL);
	pthread_mutex_lock(&sounds_lock);
	sounds_volume = per_mille;
	pthread_mutex_unlock(&sounds_lock);
	return 0;
}

// Sets the DLL up, once, before any other call: its C runtime with a heap of up to heap_mb MB for FFmpeg's small
// blocks (its frames are mapped apart), and its log lines sent to log_sink, a function of the host's, or nowhere for
// NULL. 0, or the NTSTATUS that failed.
int adk_media_init(int heap_mb, void (*log_sink)(const char *line))
{
	if (heap_mb <= 0 || heap_mb > 1024)
		return AVERROR(EINVAL);
	return adk_media_runtime_start((uint32_t)heap_mb << 20, log_sink);
}

// The ordinals MediaPlayer's P/Invokes name: from 1, without gaps (xsdk docs/GUIDE.md, "DLLs"). A new function takes
// the next; one never changes its ordinal, so an app built against an older adkmedia.dll goes on working.
XSDK_EXPORT(1, adk_media_init);
XSDK_EXPORT(2, adk_media_open);
XSDK_EXPORT(3, adk_media_info);
XSDK_EXPORT(4, adk_media_codecs);
XSDK_EXPORT(5, adk_media_play);
XSDK_EXPORT(6, adk_media_pause);
XSDK_EXPORT(7, adk_media_seek);
XSDK_EXPORT(8, adk_media_position);
XSDK_EXPORT(9, adk_media_state);
XSDK_EXPORT(10, adk_media_set_volume);
XSDK_EXPORT(11, adk_media_lock_frame);
XSDK_EXPORT(12, adk_media_unlock_frame);
XSDK_EXPORT(13, adk_media_stats);
XSDK_EXPORT(14, adk_media_close);
XSDK_EXPORT(15, adk_media_heap_kb);
XSDK_EXPORT(16, adk_media_details);
XSDK_EXPORT(17, adk_media_set_output);
XSDK_EXPORT(18, adk_media_lock_planes);
XSDK_EXPORT(19, adk_media_sound);
XSDK_EXPORT(20, adk_media_sound_volume);
XSDK_EXPORT(21, adk_media_open_io);
XSDK_EXPORT(22, adk_media_io_next);
XSDK_EXPORT(23, adk_media_io_url);
XSDK_EXPORT(24, adk_media_io_start);
XSDK_EXPORT(25, adk_media_io_write);
XSDK_EXPORT(26, adk_media_io_end);
