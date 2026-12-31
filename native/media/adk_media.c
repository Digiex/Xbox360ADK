// The kit's media playback: a file or a URL played through FFmpeg (Digiex/FFmpeg-xenon), its video as frames for the
// app to show and its sound through xsdk's audio. Library\Adk360.Platform's MediaPlayer P/Invokes it.
//
// One player at a time: xsdk's audio has one client a title. A player runs a few threads of its own beside FFmpeg's:
// - the demuxer (av_read_frame) fills a packet queue for each stream, a few MB ahead, and seeks;
// - the audio thread decodes, converts with libswresample to xsdk's frames (256 samples of 6 channels at 48 kHz,
//   planar float) and queues them (xsdk_audio_next_frame); the frames the kernel has taken (xsdk_audio_stats) say
//   which samples are playing, and that sets the clock;
// - the video thread decodes, waits for each frame's time on the clock and hands it out: converted to BGRA with
//   libswscale (adk_media_lock_frame), or as its Y, U and V planes for the GPU to convert as it draws
//   (adk_media_set_output, adk_media_lock_planes); a frame already late is dropped unconverted. Falling behind, it
//   skips the loop filter and then every other frame nothing refers to, or all of them, and stops skipping once it
//   keeps up again (set_skip_level). H.264 it decodes on the GPU where it can (gpu_video.c), whose frames the app draws
//   where they are (adk_media_take_planes);
// - the subtitle thread, in a player with subtitle tracks, decodes the chosen one's as their time nears (subtitle_main).
// The clock runs on the time it was last set at and the wall clock from then: the audio sets it as each frame plays,
// so it follows the audio, and goes on without it where there is none, or none left.
//
// The functions, exported by ordinal from adkmedia.dll (the list at the end) and P/Invoked by MediaPlayer as
// [DllImport("adkmedia.dll", EntryPoint = "#n")], take and return ints and pointers alone; times are in milliseconds.
// Errors are FFmpeg's (negative AVERROR codes). adk_media_init (ordinal 1) comes first: it sets up the DLL's own C
// runtime (runtime.c). native\media\Makefile builds the DLL; the runtime loads it the first time a P/Invoke needs it.
// Nothing here calls into managed code: the app polls (adk_media_state, adk_media_lock_frame) once a frame, and a
// player of callback I/O (adk_media_open_io) has a thread of the app's wait for its fetches.
//
// native\media\test builds this file for a PC, over a PC build of FFmpeg, and plays test files through it.

#include <errno.h>
#include <inttypes.h>
#include <limits.h>
#include <malloc.h>
#include <math.h>
#include <pthread.h>
#include <stdarg.h>
#include <stdbool.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>

#ifdef __ALTIVEC__
#include <altivec.h>
#endif

#include <libavcodec/avcodec.h>
#include <libavcodec/bsf.h>
#include <libavformat/avio.h>
#include <libavformat/avformat.h>
#include <libavutil/aes.h>
#include <libavutil/avstring.h>
#include <libavutil/channel_layout.h>
#include <libavutil/imgutils.h>
#include <libavutil/opt.h>
#include <libavutil/pixdesc.h>
#include <libavutil/time.h>
#include <libavutil/tx.h>
#include <libavutil/xsdk.h>
#include <libswresample/swresample.h>
#include <libswscale/swscale.h>

#include "gpu_video.h"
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
	// With the GPU making the samples: the sixth hardware thread makes its lists (gpu_video.c). At 1080p on the devkit five
	// gave 37 pictures a second, four 33.5 (FFmpeg-xenon's xsdk/README.md).
	GPU_DECODER_THREADS = 5,
	GPU_DECODER_HARDWARE_THREADS = 0x1F,
	// Its frames decoded ahead, and this many damaged ones in a row send the stream to the CPU's decoder.
	GPU_DECODE_AHEAD = 8,
	GPU_MAX_DAMAGED = 24,
	THREAD_STACK_BYTES = 256 * 1024,
	// The packet queues: the demuxer waits once the video has this much queued, or the audio, alone, this much.
	VIDEO_QUEUE_BYTES = 8 * 1024 * 1024,
	AUDIO_QUEUE_BYTES = 1024 * 1024,
	// The audio thread's samples converted and not yet queued, each channel's; and the times of the frames queued.
	AUDIO_FIFO_SAMPLES = 16384,
	AUDIO_TIMES = 64,
	AUDIO_WAIT_MS = 50,
	// adk_media_samples: the most samples it gives, and how long the frame playing may stay the same before nothing is
	// heard (a pause, a wait for the network): a frame is 5 ms.
	HEARD_MAX_SAMPLES = 4096,
	HEARD_STILL_US = 100000,
	// adk_media_spectrum: the samples it looks at (43 ms, 23 Hz a step), and the most bands.
	SPECTRUM_SAMPLES = 2048,
	SPECTRUM_BANDS = 256,
	// Frames handed out: one the app has, one ready, one being converted.
	VIDEO_BUFFERS = 3,
	// A frame this late on the clock is dropped, its conversion skipped, when a newer one is decoded already (and
	// counts as late for the skip level either way); a frame this early is waited for in steps.
	LATE_US = 40000,
	WAIT_STEP_US = 5000,
	// The conversion to BGRA in slices on this many threads: at 1080p it took longer than the decode on one.
	SCALE_THREADS = 3,
	// Falling behind, counted as two for each frame late and less one for each on time (so it grows while more than a
	// third come late): this much skips the loop filter, and this much more every other non-reference frame too, and
	// if each CATCH_UP_US doesn't bring the frames CATCH_UP_GAIN_US nearer, all of them, which halves the frame rate;
	// either only to catch up (present): until the frames come on time again, for as long as each CATCH_UP_US brings
	// them CATCH_UP_GAIN_US nearer. Where only the reference frames are left to decode, frame threading has little to
	// run at once (HEVC's references each wait for the one before), and the decoder may not catch up that way at all:
	// after a catch-up that didn't, the next waits CATCH_UP_WAIT_US, twice that after each other one, up to
	// CATCH_UP_WAIT_MAX_US. Frames more than RESYNC_US late, as a decoder slower than the video's rate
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
	// The queue stops growing, at 4 frames or more, where the title has less memory than this free: a 1080p video with
	// the decoder's own frames for six threads took 122 MB, all an app with 129 MB free had.
	DECODE_AHEAD_MIN = 4,
	DECODE_AHEAD_FREE_BYTES = 40 * 1024 * 1024,
	// adk_media_set_output's choices: what the video thread makes of each frame.
	OUTPUT_BGRA = 0,
	OUTPUT_PLANES = 1,
	// What a buffer holds, either or both: the first frame after opening or a seek, made BGRA, keeps its planes too,
	// so that an app switching to planes right after opening has a frame to show while paused.
	HOLDS_BGRA = 1,
	HOLDS_PLANES = 2,
	// adk_media_tracks', adk_media_track's and adk_media_set_track's kinds.
	TRACKS_AUDIO = 0,
	TRACKS_SUBTITLES = 1,
	// The most audio tracks a player lists, and subtitle tracks; and subtitle files it opens.
	MAX_TRACKS = 32,
	MAX_SUBTITLE_FILES = 16,
	// The packets kept of the audio tracks not playing, from the clock on, so that a switch has the new track's sound
	// at once: all of them together. Over it the oldest go, and a switch to that track starts with silence.
	SPARE_AUDIO_BYTES = 4 * 1024 * 1024,
	// The packets kept of every subtitle track, all together, and for how long after their time: what a switch to a
	// track starts from.
	SUBTITLE_BYTES = 4 * 1024 * 1024,
	SUBTITLE_KEEP_US = 30000000,
	// A subtitle is decoded this long before its time, and one with no end and nothing after it is shown this long.
	SUBTITLE_AHEAD_US = 1000000,
	SUBTITLE_OPEN_US = 6000000,
	SUBTITLE_POLL_MS = 100,
	// The subtitles decoded and not yet over.
	MAX_CUES = 32,
	// A server that sends nothing: each read waits the player's timeout (MediaOptions.Timeout), and reconnects; one
	// packet, or a seek, takes at most READ_TIMEOUTS of it in all, and an open OPEN_TIMEOUTS.
	READ_TIMEOUTS = 3,
	OPEN_TIMEOUTS = 4,
	DEFAULT_TIMEOUT_MS = 15000,
	// adk_media_close waits this long for a read to end before it leaves the player to a thread of its own to free.
	CLOSE_WAIT_MS = 1000,
	// Cancelled opens remembered for an open that hasn't begun yet.
	CANCELLED_TOKENS = 16,
};
// What an open gives for a protected (DRM) file: not one of FFmpeg's codes.
#define ERROR_PROTECTED (-0x44524D)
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
	int limit;        // the frames it holds at most, from DECODE_AHEAD_BYTES and the video's size, or the memory free
	int grown;        // the most frames it has held: the decoder keeps their buffers for the next ones
	int ended_serial; // the serial whose last frame the decoder gave, -1 for none
} FrameFifo;

// Ends a read that waits (on the network): the player is closing, its open was cancelled, or the read has taken longer
// than it may. One for each format context, as each is read by one thread at a time.
typedef struct Player Player;
typedef struct {
	Player *player;
	int64_t deadline_us; // now_us's, 0 for none
} Guard;

// A file of subtitles opened beside the media, which the subtitle thread reads.
typedef struct {
	AVFormatContext *format;
	Guard guard;
	bool read, ended; // read: no longer at its beginning
} SubtitleFile;

// An audio or subtitle track, as adk_media_tracks lists them.
typedef struct {
	AVStream *stream;
	int index;          // the stream's in the media, -1 in a subtitle file
	SubtitleFile *file; // NULL for one of the media's own
	char language[16];
	char title[128];
	bool is_default, is_forced;
	// Under the player's lock. An audio track not playing: its packets from the clock on (the one playing has
	// audio_queue). A subtitle track of the media's: its packets, kept for SUBTITLE_KEEP_US after their time.
	PacketQueue queue;
} Track;

// A subtitle decoded: text, or a picture, B G R A premultiplied, at x, y on a canvas the video's picture is on.
typedef struct {
	int id;
	int64_t start, end; // us, end INT64_MAX for until the next one
	char *text;         // UTF-8, italics between ITALIC_ON and ITALIC_OFF
	uint8_t *pixels;
	int x, y, width, height, canvas_width, canvas_height;
} Cue;
#define ITALIC_ON '\x02'
#define ITALIC_OFF '\x03'

struct Player {
	int id;
	int token; // the open's (adk_media_open_options)
	AVFormatContext *format;
	Guard guard;
	bool network; // FFmpeg reads it over the network itself
	bool hls;     // each track is a download of its own: only those playing are read
	int timeout_ms;
	int video_index, audio_index;
	Track audio_tracks[MAX_TRACKS], subtitle_tracks[MAX_TRACKS];
	int audio_track_count, subtitle_track_count;
	SubtitleFile subtitle_files[MAX_SUBTITLE_FILES];
	int subtitle_file_count;
	AVCodecContext *video, *audio; // video under lock where another thread reads it: fall_back changes it
	GpuVideo *gpu;                 // video's, or NULL when it decodes on the CPU
	AVBSFContext *unpack; // MPEG-4 Part 2's packed B-frames into packets of their own, on the video thread
	pthread_t demux_thread, video_thread, present_thread, audio_thread, subtitle_thread;
	bool demux_started, video_started, present_started, audio_started, subtitle_started;
	FrameFifo decoded;
	int cpu_decode_ahead; // its limit when the CPU decodes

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
	// With audio_dead no other track can play either: its thread has ended.
	bool audio_gone, audio_dead;
	// The tracks playing, -1 for none, and their changes, which the audio and subtitle threads follow.
	int audio_track, subtitle_track;
	int audio_generation, subtitle_generation;
	// Which streams the demuxer reads has changed (apply_discards).
	bool discards_stale;
	// The demuxer and the subtitle thread, which wait on the network, have ended.
	bool demux_done, subtitle_done;
	// The subtitle thread waits on this alone, not to wake on every packet and frame.
	pthread_cond_t subtitle_changed;
	// The next packet of the chosen subtitle track's queue to decode, NULL for none yet.
	Packet *subtitle_next;
	Cue cues[MAX_CUES];
	int cue_count, cue_id;
	// What adk_media_subtitle gave last: a hash of the cues showing, and its number, one more for each change.
	uint32_t subtitle_shown;
	int subtitle_number;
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
	// The picture's shape on a square-pixel screen, width to height: the frame shown last's.
	AVRational aspect;

	// Counts, for adk_media_stats.
	int frames_decoded, frames_shown, frames_dropped;
	int dropped_no_buffer; // of frames_dropped, those on time with no buffer free
	int audio_frames_queued;
	// What the last AUDIO_TIMES frames queued sound like, in mono before the volume, by the frame's number: for
	// adk_media_samples, with the frame it last found playing and since when.
	float heard[AUDIO_TIMES][XSDK_AUDIO_FRAME_SAMPLES];
	uint32_t heard_frame;
	int64_t heard_since;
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
};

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
// For the audio, generation is the track change it plays by: 0 too once there's a newer one.
static int queue_get(Player *p, PacketQueue *q, AVPacket **packet, int *serial, const int *generation)
{
	for (;;) {
		if (p->quit || (generation && *generation != p->audio_generation))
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

static void guard_begin(Guard *g, int timeouts)
{
	const Player *p = g->player;
	g->deadline_us = p->network && p->timeout_ms > 0 ? now_us() + (int64_t)p->timeout_ms * 1000 * timeouts : 0;
}

// Ends what guard_begin began. A read the deadline ended fails as a timeout, not as the player closing.
static int guard_end(Guard *g, int r)
{
	g->deadline_us = 0;
	return r == AVERROR_EXIT && !__atomic_load_n(&g->player->quit, __ATOMIC_RELAXED) ? AVERROR(ETIMEDOUT) : r;
}

// Under lock: drops a queue's first packet.
static void queue_drop(Player *p, PacketQueue *q)
{
	Packet *n = q->first;
	if (p->subtitle_next == n)
		p->subtitle_next = n->next;
	q->first = n->next;
	if (!q->first)
		q->last = NULL;
	q->count--;
	q->bytes -= n->packet ? n->packet->size + (int64_t)sizeof(*n) : 0;
	av_packet_free(&n->packet);
	av_free(n);
}

// What a track's times count from: the media's first timestamp, or 0 for a file beside it, and for HLS's WebVTT, whose
// times FFmpeg gives as the text has them: from the start.
static int64_t track_start_us(Player *p, const Track *t)
{
	return t->file || (p->hls && t->stream->codecpar->codec_id == AV_CODEC_ID_WEBVTT) ? 0 : start_us(p);
}

// A packet's time, from the media's start; AV_NOPTS_VALUE if it has none.
static int64_t packet_us(Player *p, const Track *t, const AVPacket *packet)
{
	const int64_t us = to_us(packet->pts != AV_NOPTS_VALUE ? packet->pts : packet->dts, t->stream->time_base);
	return us == AV_NOPTS_VALUE ? us : us - track_start_us(p, t);
}

// Under lock: keeps the tracks' queues within their bytes in all, and drops their packets long past: keep_us before the
// clock. Where they're too many, the longest queue's oldest go.
static void tracks_trim(Player *p, Track *tracks, int count, int64_t max_bytes, int64_t keep_us)
{
	const int64_t before = clock_now(p) - keep_us;
	for (;;) {
		int64_t total = 0;
		Track *longest = NULL;
		for (int i = 0; i < count; i++) {
			PacketQueue *q = &tracks[i].queue;
			while (q->first && q->first->packet) {
				const int64_t us = packet_us(p, &tracks[i], q->first->packet);
				if (us == AV_NOPTS_VALUE || us >= before)
					break;
				queue_drop(p, q);
			}
			total += q->bytes;
			if (q->first && q->first->packet && (!longest || q->bytes > longest->queue.bytes))
				longest = &tracks[i];
		}
		if (total <= max_bytes || !longest)
			return;
		queue_drop(p, &longest->queue);
	}
}

static Track *track_of(Track *tracks, int count, int stream_index)
{
	for (int i = 0; i < count; i++)
		if (tracks[i].index == stream_index)
			return &tracks[i];
	return NULL;
}

// Under lock, on the demuxer's thread (or before it starts): the demuxer skips the streams no one wants, such as other
// videos, pictures and fonts attached; where each track is a download of its own (HLS), the tracks not playing too.
static void apply_discards(Player *p)
{
	p->discards_stale = false;
	for (unsigned i = 0; i < p->format->nb_streams; i++) {
		const int index = (int)i;
		const Track *audio = track_of(p->audio_tracks, p->audio_track_count, index);
		const Track *subtitle = track_of(p->subtitle_tracks, p->subtitle_track_count, index);
		bool wanted = index == p->video_index || index == p->audio_index || (audio && !p->hls) ||
			(subtitle && (!p->hls || subtitle == &p->subtitle_tracks[FFMAX(p->subtitle_track, 0)]));
		if (subtitle && p->hls && p->subtitle_track < 0)
			wanted = false;
		p->format->streams[i]->discard = wanted ? AVDISCARD_DEFAULT : AVDISCARD_ALL;
	}
}

// Under lock: every queue emptied, as for a seek.
static void clear_queues(Player *p)
{
	queue_clear(&p->video_queue);
	queue_clear(&p->audio_queue);
	for (int i = 0; i < p->audio_track_count; i++)
		queue_clear(&p->audio_tracks[i].queue);
	for (int i = 0; i < p->subtitle_track_count; i++)
		queue_clear(&p->subtitle_tracks[i].queue);
	p->subtitle_next = NULL;
}

static void *demux_main(void *arg)
{
	Player *p = arg;
	AVPacket *packet = av_packet_alloc();
	unsigned streams = p->format->nb_streams;
	pthread_mutex_lock(&p->lock);
	while (packet && !p->quit) {
		if (p->seek_requested) {
			int64_t target = p->seek_us + start_us(p);
			p->seek_requested = false;
			p->serial++;
			clear_queues(p);
			p->demux_ended = p->video_ended = false;
			p->audio_ended = p->audio_gone;
			p->skip_before_us = target;
			set_clock(p, p->seek_us);
			apply_discards(p);
			pthread_cond_broadcast(&p->subtitle_changed);
			pthread_mutex_unlock(&p->lock);
			guard_begin(&p->guard, READ_TIMEOUTS);
			int r = guard_end(&p->guard, avformat_seek_file(p->format, -1, INT64_MIN, target, target, 0));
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
		if (p->discards_stale || p->format->nb_streams != streams) {
			streams = p->format->nb_streams;
			apply_discards(p);
		}
		pthread_mutex_unlock(&p->lock);
		guard_begin(&p->guard, READ_TIMEOUTS);
		int r = guard_end(&p->guard, av_read_frame(p->format, packet));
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
			for (int i = 0; i < p->audio_track_count; i++)
				if (i != p->audio_track)
					queue_put(&p->audio_tracks[i].queue, NULL, p->serial);
			pthread_cond_broadcast(&p->changed);
			continue;
		}
		p->bytes_read += packet->size;
		Track *subtitle = NULL, *spare = NULL;
		PacketQueue *q = packet->stream_index == p->video_index ? &p->video_queue :
			packet->stream_index == p->audio_index && !p->audio_gone ? &p->audio_queue : NULL;
		if (!q && packet->stream_index != p->audio_index) {
			subtitle = track_of(p->subtitle_tracks, p->subtitle_track_count, packet->stream_index);
			spare = track_of(p->audio_tracks, p->audio_track_count, packet->stream_index);
			q = subtitle ? &subtitle->queue : spare ? &spare->queue : NULL;
		}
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
			continue;
		}
		if (subtitle) {
			if (p->subtitle_track >= 0 && subtitle == &p->subtitle_tracks[p->subtitle_track] && !p->subtitle_next)
				p->subtitle_next = q->last;
			tracks_trim(p, p->subtitle_tracks, p->subtitle_track_count, SUBTITLE_BYTES, SUBTITLE_KEEP_US);
		} else if (spare) {
			tracks_trim(p, p->audio_tracks, p->audio_track_count, SPARE_AUDIO_BYTES, 200000);
		} else {
			pthread_cond_broadcast(&p->changed);
		}
	}
	p->demux_done = true;
	pthread_cond_broadcast(&p->changed);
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
// that and every other frame nothing refers to, or all of those. A console core decodes 1080p HEVC at a fraction of
// its frame rate.
// Under lock: the present thread sets it, the video thread gives it to the decoder (apply_skip_level) before its next
// packet.
static void set_skip_level(Player *p, int level)
{
	static const char *const names[] = { "nothing", "the loop filter",
		"the loop filter and every other non-reference frame", "the loop filter and non-reference frames" };
	xsdk_log_write("adk_media: video %s, skipping %s at %lld ms (%d of %d frames ahead, %lld KB of video queued)",
		level > p->skip_level ? "behind" : "caught up", names[level], (long long)(clock_now(p) / 1000),
		p->decoded.count, p->decoded.limit, (long long)(p->video_queue.bytes / 1024));
	p->skip_level = level;
}

// Whether a packet of H.264 or HEVC is of a frame nothing refers to, from its first slice's NAL header: 1 if so, 0 if
// not, -1 for not known (another codec, or no slice found). Its NALs are in the decoder's extradata's form: each after
// a length of 1-4 bytes (avcC, hvcC), or after start codes.
static int packet_nonref(const AVCodecContext *c, const AVPacket *packet)
{
	const bool hevc = c->codec_id == AV_CODEC_ID_HEVC;
	if (c->codec_id != AV_CODEC_ID_H264 && !hevc)
		return -1;
	const uint8_t *d = packet->data, *end = packet->data + packet->size;
	int length_size = 0;
	if (c->extradata && c->extradata[0] == 1 && c->extradata_size >= (hevc ? 23 : 7))
		length_size = (c->extradata[hevc ? 21 : 4] & 3) + 1;
	for (int nals = 0; d < end && nals < 64; nals++) {
		const uint8_t *nal;
		if (length_size) {
			if (end - d < length_size)
				return -1;
			uint32_t size = 0;
			for (int i = 0; i < length_size; i++)
				size = size << 8 | *d++;
			nal = d;
			if (size > (uint32_t)(end - d))
				return -1;
			d += size;
		} else {
			while (end - d >= 3 && !(d[0] == 0 && d[1] == 0 && d[2] == 1))
				d++;
			if (end - d < 4)
				return -1;
			nal = d += 3;
		}
		if (nal >= end)
			return -1;
		if (hevc) {
			// The slices' types, 0-31: those even and up to 14 are sub-layer non-reference (TRAIL_N, RASL_N...).
			const int type = nal[0] >> 1 & 63;
			if (type < 32)
				return type <= 14 && !(type & 1);
		} else {
			const int type = nal[0] & 31;
			if (type == 1 || type == 5)
				return (nal[0] >> 5 & 3) == 0;
		}
	}
	return -1;
}

// On the video thread, before each packet (NULL at the end): the decoder skips what set_skip_level asked for. Every
// other frame nothing refers to (level 2) goes by the packets of those where packet_nonref knows them, else by every
// other packet (the decoder skips them only if they're of such a frame): the frames shown then miss one in three or
// four, not every other one. The frame threads take the setting with each packet.
static void apply_skip_level(Player *p, int level, const AVPacket *packet, bool *skip_next)
{
	p->video->skip_loop_filter = level >= 1 ? AVDISCARD_ALL : AVDISCARD_DEFAULT;
	bool skip = level >= 3;
	if (level == 2 && packet && packet_nonref(p->video, packet) != 0) {
		skip = *skip_next;
		*skip_next = !*skip_next;
	}
	p->video->skip_frame = skip ? AVDISCARD_NONREF : AVDISCARD_DEFAULT;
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
#ifdef __ALTIVEC__
	const vector unsigned short two = vec_splat_u16(2);
#endif
	for (int plane = 0; plane < 3; plane++) {
		const int w = plane ? AV_CEIL_RSHIFT(in->width, 1) : in->width;
		const int h = plane ? AV_CEIL_RSHIFT(in->height, 1) : in->height;
		for (int y = 0; y < h; y++) {
			const uint16_t *s = (const uint16_t *)(in->data[plane] + (ptrdiff_t)y * in->linesize[plane]);
			uint8_t *d = out->data[plane] + (ptrdiff_t)y * out->linesize[plane];
			int x = 0;
#ifdef __ALTIVEC__
			if (!(((uintptr_t)s | (uintptr_t)d) & 15)) {
				for (; x + 16 <= w; x += 16) {
					vector unsigned short a = vec_ld(0, s + x), b = vec_ld(16, s + x);
					a = vec_sr(vec_add(a, two), two);
					b = vec_sr(vec_add(b, two), two);
					vec_st(vec_packsu(a, b), 0, d + x);
				}
			}
#endif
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
	// The sample aspect ratio the first frame gave, and whether another came since.
	AVRational first_sar;
	bool first_sar_known, sar_changed;
} Presenter;

// The picture's shape from its size and sample aspect ratio (0 for not known: square).
static AVRational picture_aspect(int width, int height, AVRational sar)
{
	AVRational aspect = { 0, 1 };
	if (width <= 0 || height <= 0)
		return aspect;
	if (sar.num <= 0 || sar.den <= 0)
		sar = (AVRational){ 1, 1 };
	av_reduce(&aspect.num, &aspect.den, (int64_t)width * sar.num, (int64_t)height * sar.den, 1 << 20);
	// Not a shape a picture has: a damaged header.
	const double shape = aspect.den ? av_q2d(aspect) : 0;
	if (shape < 0.1 || shape > 10)
		av_reduce(&aspect.num, &aspect.den, width, height, 1 << 20);
	return aspect;
}

// A frame's shape: the container's sample aspect ratio, else the codec's; but the frame's own once that changes from
// what the first had, as a broadcast does between a programme and the next.
static AVRational frame_aspect(Player *p, Presenter *v, AVFrame *frame)
{
	const AVRational own = frame->sample_aspect_ratio;
	if (!v->first_sar_known) {
		v->first_sar = own;
		v->first_sar_known = true;
	}
	if (own.num > 0 && own.den > 0 && (own.num != v->first_sar.num || own.den != v->first_sar.den))
		v->sar_changed = true;
	return picture_aspect(frame->width, frame->height, v->sar_changed && own.num > 0 ? own :
		av_guess_sample_aspect_ratio(p->format, p->format->streams[p->video_index], frame));
}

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
		if (v->skip_level >= 2 && late && now - v->catch_up_since >= CATCH_UP_US) {
			if (lag < v->catch_up_lag - CATCH_UP_GAIN_US) {
				// Nearer: another CATCH_UP_US.
				v->catch_up_since = now;
				v->catch_up_lag = lag;
			} else if (v->skip_level == 2) {
				// No nearer with every other non-reference frame skipped: all of them.
				set_skip_level(p, ++v->skip_level);
				v->catch_up_since = now;
				v->catch_up_lag = lag;
			} else {
				// No nearer: back to the loop filter alone, and wait before trying again.
				set_skip_level(p, v->skip_level = 1);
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
			if (v->skip_level >= 2) {
				// Caught up: back to the loop filter alone.
				set_skip_level(p, v->skip_level = 1);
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
	const AVRational aspect = frame_aspect(p, v, frame);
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
		p->aspect = aspect;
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

static int open_decoder(AVStream *stream, bool video, bool gpu, AVCodecContext **out, GpuVideo **gpu_out);

// On the video thread: the GPU can't decode this stream (gpu_video.h), so the CPU does from here, or from the key frame
// before it.
static bool fall_back(Player *p, int why)
{
	xsdk_log_write("adk_media: the GPU can't decode this video (%s): the CPU does", av_err2str(why));
	AVCodecContext *next = NULL;
	AVCodecContext *const last = p->video;
	GpuVideo *const gpu = p->gpu;
	// The GPU's memory first, all but the frames': the CPU's decoder needs as much.
	pthread_mutex_lock(&p->lock);
	p->video = NULL;
	p->gpu = NULL;
	fifo_clear(&p->decoded);
	pthread_mutex_unlock(&p->lock);
	avcodec_free_context(&(AVCodecContext *){ last });
	adk_gpu_video_close(gpu);
	const int r = open_decoder(p->format->streams[p->video_index], true, false, &next, NULL);
	pthread_mutex_lock(&p->lock);
	p->video = next;
	if (r >= 0) {
		p->decoded.limit = p->cpu_decode_ahead;
		if (!p->seek_requested) {
			p->seek_requested = true;
			p->seek_us = clock_now(p);
			set_clock(p, p->seek_us);
		}
	} else {
		p->failed = true;
	}
	pthread_cond_broadcast(&p->changed);
	pthread_mutex_unlock(&p->lock);
	return r >= 0;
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
	int serial = -1, damaged = 0;
	bool skip_next = true;
	pthread_mutex_lock(&p->lock);
	while (frame && !p->quit) {
		AVPacket *packet;
		int packet_serial;
		const bool jumped = p->resync_wanted && resync(p, time_base);
		p->resync_wanted = false;
		if (!queue_get(p, &p->video_queue, &packet, &packet_serial, NULL))
			break;
		const int skip_level = p->skip_level;
		pthread_mutex_unlock(&p->lock);
		if (packet_serial != serial || jumped) {
			if (serial >= 0) {
				avcodec_flush_buffers(p->video);
				if (p->unpack)
					av_bsf_flush(p->unpack);
			}
			serial = packet_serial;
		}
		// Through the filter, a packet may give none, one or (at the end) more; packet NULL is the end.
		bool filtered = false;
		if (p->unpack) {
			if (av_bsf_send_packet(p->unpack, packet) < 0)
				av_bsf_flush(p->unpack);
			av_packet_free(&packet);
			filtered = true;
		}
		for (bool once = true; once || filtered; once = false) {
			if (filtered) {
				packet = av_packet_alloc();
				const int got = packet ? av_bsf_receive_packet(p->unpack, packet) : AVERROR(ENOMEM);
				if (got == AVERROR(EAGAIN) || got == AVERROR(ENOMEM)) {
					av_packet_free(&packet);
					break;
				}
				if (got < 0) // AVERROR_EOF: the decoder's end too
					av_packet_free(&packet);
				filtered = got >= 0;
			}
			apply_skip_level(p, skip_level, packet, &skip_next);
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
					if (p->unpack)
						av_bsf_flush(p->unpack);
					break;
				}
				if (r < 0)
					break;
				// Its samples made: the present thread takes it from here.
				if (p->gpu) {
					if (adk_gpu_video_wait(p->gpu, frame) < 0) {
						damaged++;
						av_frame_unref(frame);
						continue;
					}
					damaged = 0;
				}
				int64_t pts = to_us(frame->best_effort_timestamp, time_base);
				pts = pts == AV_NOPTS_VALUE ? AV_NOPTS_VALUE : pts - start_us(p);
				pthread_mutex_lock(&p->lock);
				p->frames_decoded++;
				if (f->count >= f->grown && f->count >= DECODE_AHEAD_MIN && f->count < f->limit &&
					adk_media_runtime_free_bytes() < DECODE_AHEAD_FREE_BYTES) {
					f->limit = f->count;
					xsdk_log_write("adk_media: %d frames ahead at most, as %u MB are free", f->limit,
						(unsigned)(adk_media_runtime_free_bytes() >> 20));
				}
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
				f->grown = FFMAX(f->grown, f->count);
				pthread_cond_broadcast(&p->changed);
				pthread_mutex_unlock(&p->lock);
			}
		}
		if (p->gpu) {
			const int refused = adk_gpu_video_refused(p->gpu);
			if (refused || damaged >= GPU_MAX_DAMAGED) {
				if (!fall_back(p, refused ? refused : AVERROR_INVALIDDATA)) {
					pthread_mutex_lock(&p->lock);
					break;
				}
				// The decoder is new: nothing to flush.
				serial = -1;
			}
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

// What the audio thread keeps.
typedef struct {
	AudioFifo fifo;
	struct SwrContext *swr;
	AVFrame *frame;
	AVRational time_base;
	int serial, generation;
	bool ended;
	bool broken; // the track has no decoder: silent until another track
	// After a change of track, the time its sound is to go on from; AV_NOPTS_VALUE once it has.
	int64_t resume_us;
} Audio;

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

// Under lock, which it gives up while it opens the decoder: the audio thread goes over to the track chosen since. Its
// sound goes on from the sample after the last one queued, so the clock, and the video with it, runs on as it was.
static void audio_change_track(Player *p, Audio *a)
{
	a->generation = p->audio_generation;
	const int64_t clock = clock_now(p), next = a->fifo.head_us;
	a->resume_us = a->serial == p->serial && next != AV_NOPTS_VALUE && next >= clock && next < clock + 1000000 ?
		next : clock;
	a->serial = p->serial;
	a->ended = false;
	AVStream *stream = p->audio_tracks[p->audio_track].stream;
	pthread_mutex_unlock(&p->lock);
	AVCodecContext *opened = NULL;
	const int r = open_decoder(stream, false, false, &opened, NULL);
	if (r < 0)
		av_log(NULL, AV_LOG_ERROR, "adk_media: no decoder for the audio track (%d)\n", r);
	pthread_mutex_lock(&p->lock);
	AVCodecContext *before = p->audio;
	p->audio = opened;
	a->broken = !opened;
	if (a->broken && a->generation == p->audio_generation) {
		p->audio_gone = p->audio_ended = true;
		queue_clear(&p->audio_queue);
		pthread_cond_broadcast(&p->changed);
	}
	pthread_mutex_unlock(&p->lock);
	avcodec_free_context(&before);
	swr_free(&a->swr);
	a->swr = opened ? audio_resampler(p) : NULL;
	a->time_base = stream->time_base;
	a->fifo.count = 0;
	a->fifo.head_us = AV_NOPTS_VALUE;
	pthread_mutex_lock(&p->lock);
}

// Decodes until the fifo has a frame's samples, or the stream ends (ended). 0 when it does, or the stream ended; 1 when
// another track was chosen; -1 when the player is quitting or the audio can't go on.
static int audio_fill(Player *p, Audio *a)
{
	AudioFifo *fifo = &a->fifo;
	AVFrame *frame = a->frame;
	while (fifo->count < XSDK_AUDIO_FRAME_SAMPLES && !a->ended) {
		int r = avcodec_receive_frame(p->audio, frame);
		if (r == AVERROR(EAGAIN)) {
			AVPacket *packet;
			int packet_serial;
			pthread_mutex_lock(&p->lock);
			int got = queue_get(p, &p->audio_queue, &packet, &packet_serial, &a->generation);
			bool quit = p->quit;
			pthread_mutex_unlock(&p->lock);
			if (!got)
				return quit ? -1 : 1;
			if (packet_serial != a->serial) {
				// A seek: start over from what comes after it.
				avcodec_flush_buffers(p->audio);
				swr_free(&a->swr);
				a->swr = audio_resampler(p);
				fifo->count = 0;
				fifo->head_us = AV_NOPTS_VALUE;
				a->serial = packet_serial;
				a->resume_us = AV_NOPTS_VALUE;
			}
			r = avcodec_send_packet(p->audio, packet);
			av_packet_free(&packet);
			if (r < 0 && r != AVERROR_EOF && r != AVERROR(EAGAIN))
				av_log(NULL, AV_LOG_ERROR, "adk_media: audio packet refused (%d)\n", r);
			continue;
		}
		if (r == AVERROR_EOF) {
			avcodec_flush_buffers(p->audio);
			a->ended = true;
			break;
		}
		if (r < 0 || !a->swr)
			return -1;
		int64_t pts = to_us(frame->best_effort_timestamp, a->time_base);
		if (fifo->count == 0 && pts != AV_NOPTS_VALUE)
			fifo->head_us = pts - start_us(p) - swr_get_delay(a->swr, AV_TIME_BASE);
		int room = AUDIO_FIFO_SAMPLES - fifo->count;
		uint8_t *out[XSDK_AUDIO_CHANNELS];
		for (int c = 0; c < XSDK_AUDIO_CHANNELS; c++)
			out[c] = (uint8_t *)(fifo->channels[c] + fifo->count);
		int converted = swr_convert(a->swr, out, room, (const uint8_t **)frame->extended_data, frame->nb_samples);
		av_frame_unref(frame);
		if (converted > 0)
			fifo->count += converted;
		// After a seek, the samples before its time go; after a change of track, those before where it goes on.
		pthread_mutex_lock(&p->lock);
		int64_t skip = p->skip_before_us - start_us(p);
		const int64_t clock = clock_now(p);
		pthread_mutex_unlock(&p->lock);
		if (a->resume_us != AV_NOPTS_VALUE)
			skip = FFMAX(skip, FFMAX(a->resume_us, clock));
		if (fifo->head_us != AV_NOPTS_VALUE && fifo->head_us < skip) {
			int64_t drop = av_rescale(skip - fifo->head_us, XSDK_AUDIO_RATE_HZ, AV_TIME_BASE);
			audio_fifo_drop(fifo, (int)FFMIN(drop, fifo->count));
		}
	}
	return 0;
}

// After a change of track, the new track's sound waits for its time: the time of a frame of silence to play first, or
// AV_NOPTS_VALUE once the sound goes on. The packets kept of a track start at the clock, unless there were too many, or
// the track is a download that has only begun (HLS).
static int64_t audio_gap(Player *p, Audio *a)
{
	if (a->resume_us == AV_NOPTS_VALUE || a->fifo.head_us == AV_NOPTS_VALUE || !a->fifo.count)
		return AV_NOPTS_VALUE;
	pthread_mutex_lock(&p->lock);
	const int64_t at = FFMAX(a->resume_us, clock_now(p));
	pthread_mutex_unlock(&p->lock);
	const int64_t frame_us = av_rescale(XSDK_AUDIO_FRAME_SAMPLES, AV_TIME_BASE, XSDK_AUDIO_RATE_HZ);
	if (a->fifo.head_us <= at + frame_us) {
		a->resume_us = AV_NOPTS_VALUE;
		return AV_NOPTS_VALUE;
	}
	a->resume_us = at + frame_us;
	return at;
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

// A frame of the media's in mono: a sound in both front speakers, or in the centre, where a mono file plays, is as loud as
// it is there; the back ones are lower, as in a stereo downmix.
static void heard_put(float *to, float *const *from, bool silence)
{
	if (silence) {
		memset(to, 0, XSDK_AUDIO_FRAME_SAMPLES * sizeof(float));
		return;
	}
	const float *l = from[XSDK_AUDIO_FRONT_LEFT], *r = from[XSDK_AUDIO_FRONT_RIGHT], *c = from[XSDK_AUDIO_CENTER];
	const float *bl = from[XSDK_AUDIO_BACK_LEFT], *br = from[XSDK_AUDIO_BACK_RIGHT];
	for (int i = 0; i < XSDK_AUDIO_FRAME_SAMPLES; i++)
		to[i] = 0.5f * (l[i] + r[i]) + c[i] + 0.354f * (bl[i] + br[i]);
}

static void *audio_main(void *arg)
{
	Player *p = arg;
	Audio a = { .frame = av_frame_alloc(), .swr = audio_resampler(p), .serial = -1, .resume_us = AV_NOPTS_VALUE,
		.time_base = p->audio_tracks[p->audio_track].stream->time_base };
	AudioFifo *const fifo = &a.fifo;
	int64_t times[AUDIO_TIMES];
	int serials[AUDIO_TIMES];
	if (!a.frame || !a.swr || !audio_fifo_alloc(fifo)) {
		av_log(NULL, AV_LOG_ERROR, "adk_media: no memory for the audio\n");
		goto done;
	}
	for (;;) {
		pthread_mutex_lock(&p->lock);
		while (!p->quit && a.generation == p->audio_generation &&
			   (!p->playing || a.broken || (a.ended && a.serial == p->serial)))
			pthread_cond_wait(&p->changed, &p->lock);
		if (!p->quit && a.generation != p->audio_generation) {
			audio_change_track(p, &a);
			pthread_mutex_unlock(&p->lock);
			continue;
		}
		bool quit = p->quit;
		int volume = p->volume;
		if (a.ended && a.serial != p->serial)
			a.ended = false;
		pthread_mutex_unlock(&p->lock);
		if (quit)
			break;
		const int filled = audio_fill(p, &a);
		if (filled < 0)
			break;
		if (filled > 0)
			continue;
		if (fifo->count < XSDK_AUDIO_FRAME_SAMPLES) {
			// The stream ended: what's left of it, if anything, is padded with silence, and the audio is done.
			if (fifo->count == 0) {
				pthread_mutex_lock(&p->lock);
				if (a.serial == p->serial && a.generation == p->audio_generation)
					p->audio_ended = true;
				pthread_cond_broadcast(&p->changed);
				pthread_mutex_unlock(&p->lock);
				continue;
			}
			for (int c = 0; c < XSDK_AUDIO_CHANNELS; c++)
				memset(fifo->channels[c] + fifo->count, 0, (XSDK_AUDIO_FRAME_SAMPLES - fifo->count) * sizeof(float));
			fifo->count = XSDK_AUDIO_FRAME_SAMPLES;
		}
		const int64_t silence_at = audio_gap(p, &a);
		const bool silence = silence_at != AV_NOPTS_VALUE;
		float *out;
		NTSTATUS status;
		// The same frame again while the console has no room for it, unless the player closes.
		do {
			status = xsdk_audio_next_frame(AUDIO_WAIT_MS, &out);
		} while (status == STATUS_IO_TIMEOUT && !__atomic_load_n(&p->quit, __ATOMIC_RELAXED));
		if (status != STATUS_SUCCESS)
			break;
		float gain = silence ? 0 : volume / 1000.0f;
		for (int c = 0; c < XSDK_AUDIO_CHANNELS; c++) {
			float *to = out + c * XSDK_AUDIO_FRAME_SAMPLES, *from = fifo->channels[c];
			for (int i = 0; i < XSDK_AUDIO_FRAME_SAMPLES; i++)
				to[i] = from[i] * gain;
		}
		sounds_mix(out);
		int index = p->audio_frames_queued % AUDIO_TIMES;
		// Without the lock: adk_media_samples reads no frame this far back.
		heard_put(p->heard[index], fifo->channels, silence);
		times[index] = silence ? silence_at : fifo->head_us;
		serials[index] = a.serial;
		xsdk_audio_queue_frame();
		if (!silence)
			audio_fifo_drop(fifo, XSDK_AUDIO_FRAME_SAMPLES);
		XsdkAudioStats stats;
		xsdk_audio_stats(&stats);
		pthread_mutex_lock(&p->lock);
		p->audio_frames_queued++;
		// The stream's last samples are queued: the audio is done (the loop then waits for a seek).
		if (a.ended && fifo->count == 0 && a.serial == p->serial && a.generation == p->audio_generation)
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
	p->audio_gone = p->audio_dead = p->audio_ended = true;
	queue_clear(&p->audio_queue);
	pthread_cond_broadcast(&p->changed);
	pthread_mutex_unlock(&p->lock);
	audio_fifo_free(fifo);
	swr_free(&a.swr);
	av_frame_free(&a.frame);
	return NULL;
}

// gpu: an H.264 video on the GPU if it can be, *gpu_out then.
static int open_decoder(AVStream *stream, bool video, bool gpu, AVCodecContext **out, GpuVideo **gpu_out)
{
	GpuVideo *on_gpu = NULL;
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
			if (gpu) {
				c->thread_count = GPU_DECODER_THREADS;
				on_gpu = adk_gpu_video_open(c);
				if (!on_gpu)
					c->thread_count = DECODER_THREADS;
			}
			av_xsdk_set_hardware_threads(on_gpu ? GPU_DECODER_HARDWARE_THREADS : DECODER_HARDWARE_THREADS);
		}
		// FFmpeg here has no iconv, and refuses a subtitle that isn't UTF-8: ass_text converts those itself.
		if (stream->codecpar->codec_type == AVMEDIA_TYPE_SUBTITLE)
			c->sub_charenc_mode = FF_SUB_CHARENC_MODE_IGNORE;
		r = avcodec_open2(c, codec, NULL);
	}
	if (r < 0) {
		avcodec_free_context(&c);
		adk_gpu_video_close(on_gpu);
		return r;
	}
	*out = c;
	if (gpu_out)
		*gpu_out = on_gpu;
	return 0;
}

// Xvid and DivX often pack a B-frame into the packet of the P-frame before it, and a frame thread then waits for each
// frame in turn (1080p: 24.5 frames a second with six threads, 28.8 unpacked). FFmpeg's filter gives each frame its
// packet back; it leaves other MPEG-4 as it is. Without it (an FFmpeg built without the filter), packets go as they are.
static void open_unpack(Player *p, const AVStream *stream)
{
	const AVBitStreamFilter *filter = av_bsf_get_by_name("mpeg4_unpack_bframes");
	if (stream->codecpar->codec_id != AV_CODEC_ID_MPEG4 || !filter)
		return;
	if (av_bsf_alloc(filter, &p->unpack) < 0)
		return;
	p->unpack->time_base_in = stream->time_base;
	if (avcodec_parameters_copy(p->unpack->par_in, stream->codecpar) < 0 || av_bsf_init(p->unpack) < 0)
		av_bsf_free(&p->unpack);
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

static void cues_clear(Player *p)
{
	for (int i = 0; i < p->cue_count; i++) {
		av_free(p->cues[i].text);
		av_free(p->cues[i].pixels);
	}
	p->cue_count = 0;
}

// Tells the player's threads to end, and frees the audio output, which the title has one of. Under players_lock; nothing
// it waits for reads the media.
static void player_stop_audio(Player *p)
{
	pthread_mutex_lock(&p->lock);
	__atomic_store_n(&p->quit, true, __ATOMIC_RELAXED);
	pthread_cond_broadcast(&p->changed);
	pthread_cond_broadcast(&p->subtitle_changed);
	pthread_mutex_unlock(&p->lock);
	if (p->audio_open)
		xsdk_audio_close(); // a thread waiting for a frame returns
	if (p->audio_started)
		pthread_join(p->audio_thread, NULL);
	p->audio_open = p->audio_started = false;
}

// Stops the player's other threads and frees it; its audio has stopped (player_stop_audio), or never started.
static void player_free(Player *p)
{
	pthread_mutex_lock(&p->lock);
	__atomic_store_n(&p->quit, true, __ATOMIC_RELAXED);
	pthread_cond_broadcast(&p->changed);
	pthread_cond_broadcast(&p->subtitle_changed);
	pthread_mutex_unlock(&p->lock);
	if (p->demux_started)
		pthread_join(p->demux_thread, NULL);
	if (p->video_started)
		pthread_join(p->video_thread, NULL);
	if (p->present_started)
		pthread_join(p->present_thread, NULL);
	fifo_clear(&p->decoded);
	for (int i = 0; i < DECODE_AHEAD; i++)
		av_frame_free(&p->decoded.frames[i]);
	if (p->subtitle_started)
		pthread_join(p->subtitle_thread, NULL);
	clear_queues(p);
	cues_clear(p);
	avcodec_free_context(&p->video);
	adk_gpu_video_close(p->gpu);
	av_bsf_free(&p->unpack);
	avcodec_free_context(&p->audio);
	for (int i = 0; i < p->subtitle_file_count; i++)
		avformat_close_input(&p->subtitle_files[i].format);
	avformat_close_input(&p->format);
	for (int i = 0; i < VIDEO_BUFFERS; i++) {
		av_free(p->buffers[i]);
		av_frame_free(&p->planes[i]);
	}
	av_buffer_pool_uninit(&p->conv_pool);
	pthread_cond_destroy(&p->subtitle_changed);
	pthread_cond_destroy(&p->changed);
	pthread_mutex_destroy(&p->lock);
	av_free(p);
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
	IO_OPEN_TIMEOUT_MS = 30000, // unless the player has a timeout of its own (adk_media_open_options)
	// adk_media_io_next's answers.
	IO_NONE = 0,
	IO_FETCH = 1,
	IO_CANCEL = 2,
	AES_BLOCK = 16,
};

typedef struct IoStream {
	int id;
	// Its player, whose closing ends the stream's reads, and that one's token, which says whose fetch it is.
	Player *player;
	int token;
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

static bool io_quitting(const IoStream *s)
{
	return __atomic_load_n(&s->player->quit, __ATOMIC_RELAXED);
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

// Under io_lock: waits until the stream has bytes, has ended or failed, or the player closes; a player with a timeout
// waits that long. 0 once there are bytes.
static int io_wait_data(IoStream *s, int want)
{
	const int64_t until = s->player->timeout_ms > 0 ? now_us() + (int64_t)s->player->timeout_ms * 1000 : INT64_MAX;
	while (s->count < want) {
		if (s->error)
			return s->error;
		if (s->eof)
			return s->count ? 0 : AVERROR_EOF;
		if (io_quitting(s))
			return AVERROR_EXIT;
		if (now_us() > until)
			return AVERROR(ETIMEDOUT);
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
	Player *p = format->opaque;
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
	s->player = p;
	s->token = p->token;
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
	io_timeout(&deadline, p->timeout_ms > 0 ? p->timeout_ms : IO_OPEN_TIMEOUT_MS);
	int r = 0;
	// An empty answer (adk_media_io_end without a start) opens too, and reads as the end.
	while (!s->started && !s->error && !s->eof) {
		if (io_quitting(s)) {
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

// The token of the open a stream belongs to (adk_media_open_options), or AVERROR(ENOENT) for a stream closed since.
int adk_media_io_token(int stream)
{
	pthread_mutex_lock(&io_lock);
	IoStream *s = io_find(stream);
	int r = s ? s->token : AVERROR(ENOENT);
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
		if (!s || s->generation != generation || io_quitting(s)) {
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

// Subtitles. The demuxer keeps the packets of every track for a while (tracks_trim), so a change of track has what is on
// the screen now; the subtitle thread decodes the chosen track's a second before their time into p->cues, and the app
// asks which show at the clock (adk_media_subtitle), getting them only when they change.

// Windows-1252's characters 0x80 to 0x9F; the rest of its upper half is Latin-1, as Unicode's.
static const uint16_t cp1252[32] = { 0x20AC, 0xFFFD, 0x201A, 0x0192, 0x201E, 0x2026, 0x2020, 0x2021, 0x02C6, 0x2030, 0x0160,
	0x2039, 0x0152, 0xFFFD, 0x017D, 0xFFFD, 0xFFFD, 0x2018, 0x2019, 0x201C, 0x201D, 0x2022, 0x2013, 0x2014, 0x02DC, 0x2122,
	0x0161, 0x203A, 0x0153, 0xFFFD, 0x017E, 0x0178 };

static bool is_utf8(const char *text)
{
	const uint8_t *s = (const uint8_t *)text;
	while (*s) {
		const int more = *s < 0x80 ? 0 : *s >= 0xC2 && *s < 0xE0 ? 1 : (*s & 0xF0) == 0xE0 ? 2 : *s >= 0xF0 && *s < 0xF5 ? 3 : -1;
		if (more < 0)
			return false;
		s++;
		for (int i = 0; i < more; i++, s++)
			if ((*s & 0xC0) != 0x80)
				return false;
	}
	return true;
}

// The override tags of an ASS block, {...}: italics, and whether what follows is a drawing (\p), not text.
static void ass_tags(const char *s, const char *end, bool *italic, bool *drawing)
{
	for (; s < end; s++) {
		if (*s != '\\')
			continue;
		const char *tag = s + 1;
		const bool digit = tag + 1 < end && tag[1] >= '0' && tag[1] <= '9';
		const bool alone = tag + 1 >= end || tag[1] == '\\';
		if (tag >= end)
			return;
		if (*tag == 'i' && (digit || alone))
			*italic = digit && tag[1] != '0';
		else if (*tag == 'p' && digit)
			*drawing = tag[1] != '0';
		else if (*tag == 'r')
			*italic = false;
	}
}

// An event as FFmpeg's text subtitle decoders give every format, "ReadOrder,Layer,Style,Name,MarginL,MarginR,MarginV,
// Effect,Text" in ASS, as plain text: its line breaks as \n, its italics marked, every other tag and the drawings gone.
// NULL for nothing to show.
static char *ass_text(const char *event)
{
	const char *s = event;
	for (int commas = 0; *s && commas < 8; s++)
		commas += *s == ',';
	const bool utf8 = is_utf8(s);
	char *text = av_malloc(strlen(s) * 4 + 4);
	if (!text)
		return NULL;
	size_t n = 0, seen = 0; // seen: the length up to the last character that shows
	bool italic = false, marked = false, drawing = false;
	while (*s) {
		const char *close = *s == '{' ? strchr(s, '}') : NULL;
		if (close) {
			ass_tags(s + 1, close, &italic, &drawing);
			s = close + 1;
			continue;
		}
		if (drawing) {
			s++;
			continue;
		}
		char c = *s++;
		if (c == '\\' && (*s == 'N' || *s == 'n')) {
			c = '\n';
			s++;
		} else if (c == '\\' && *s == 'h') {
			c = ' ';
			s++;
		} else if (c == '\r' || c == ITALIC_ON || c == ITALIC_OFF) {
			continue;
		}
		const bool shows = c != ' ' && c != '\n' && c != '\t';
		if (!shows && !seen)
			continue; // nothing before it on the first line
		if (shows && italic && !marked) {
			text[n++] = ITALIC_ON;
		} else if (shows && !italic && marked) {
			// Right after the last character in italics, before the space or line break since.
			memmove(text + seen + 1, text + seen, n++ - seen);
			text[seen] = ITALIC_OFF;
		}
		marked = shows ? italic : marked;
		if ((uint8_t)c >= 0x80 && !utf8) {
			const uint8_t b = (uint8_t)c;
			const unsigned code = b < 0xA0 ? cp1252[b - 0x80] : b;
			if (code >= 0x800)
				text[n++] = (char)(0xE0 | code >> 12);
			text[n++] = (char)(code >= 0x800 ? 0x80 | (code >> 6 & 0x3F) : 0xC0 | code >> 6);
			text[n++] = (char)(0x80 | (code & 0x3F));
		} else {
			text[n++] = c;
		}
		if (shows)
			seen = n;
	}
	if (!seen) {
		av_free(text);
		return NULL;
	}
	n = seen;
	// The italics still on at the last character that shows.
	bool open = false;
	for (size_t i = 0; i < n; i++)
		open = text[i] == ITALIC_ON || (open && text[i] != ITALIC_OFF);
	if (open)
		text[n++] = ITALIC_OFF;
	text[n] = '\0';
	return text;
}

// A picture subtitle's rectangles, each with a palette, as one picture over all of them.
static bool cue_picture(const AVSubtitle *sub, Cue *cue)
{
	int left = INT_MAX, top = INT_MAX, right = 0, bottom = 0;
	for (unsigned i = 0; i < sub->num_rects; i++) {
		const AVSubtitleRect *r = sub->rects[i];
		if (r->type != SUBTITLE_BITMAP || !r->data[0] || !r->data[1] || r->w <= 0 || r->h <= 0 || r->x < 0 || r->y < 0 ||
			r->x + r->w > 8192 || r->y + r->h > 8192)
			continue;
		left = FFMIN(left, r->x);
		top = FFMIN(top, r->y);
		right = FFMAX(right, r->x + r->w);
		bottom = FFMAX(bottom, r->y + r->h);
	}
	if (right <= left || bottom <= top)
		return false;
	cue->x = left;
	cue->y = top;
	cue->width = right - left;
	cue->height = bottom - top;
	cue->pixels = av_mallocz((size_t)cue->width * cue->height * 4);
	if (!cue->pixels)
		return false;
	for (unsigned i = 0; i < sub->num_rects; i++) {
		const AVSubtitleRect *r = sub->rects[i];
		if (r->type != SUBTITLE_BITMAP || !r->data[0] || !r->data[1] || r->w <= 0 || r->h <= 0 || r->x < left ||
			r->y < top || r->x + r->w > right || r->y + r->h > bottom)
			continue;
		// The palette's colours are words 0xAARRGGBB, whatever the byte order; the pixels are bytes B, G, R, A.
		uint8_t colours[256][4] = { 0 };
		for (int c = 0; c < FFMIN(r->nb_colors, 256); c++) {
			const uint32_t v = ((const uint32_t *)r->data[1])[c];
			const unsigned alpha = v >> 24;
			colours[c][0] = (uint8_t)((v & 0xFF) * alpha / 255);
			colours[c][1] = (uint8_t)((v >> 8 & 0xFF) * alpha / 255);
			colours[c][2] = (uint8_t)((v >> 16 & 0xFF) * alpha / 255);
			colours[c][3] = (uint8_t)alpha;
		}
		for (int y = 0; y < r->h; y++) {
			const uint8_t *from = r->data[0] + (ptrdiff_t)y * r->linesize[0];
			uint8_t *to = cue->pixels + ((size_t)(r->y - top + y) * cue->width + (r->x - left)) * 4;
			for (int x = 0; x < r->w; x++)
				memcpy(to + 4 * x, colours[from[x]], 4);
		}
	}
	return true;
}

// Decodes a packet into cue. True when it gave something: a subtitle, or, with neither text nor pixels, the end of the
// one before.
static bool decode_cue(Player *p, AVCodecContext *decoder, const Track *track, const AVPacket *packet, Cue *cue)
{
	AVSubtitle sub = { 0 };
	int got = 0;
	memset(cue, 0, sizeof(*cue));
	const int r = avcodec_decode_subtitle2(decoder, &sub, &got, packet);
	if (r < 0)
		av_log(NULL, AV_LOG_ERROR, "adk_media: subtitle packet refused (%d)\n", r);
	if (r < 0 || !got)
		return false;
	int64_t at = sub.pts != AV_NOPTS_VALUE ? sub.pts - track_start_us(p, track) : packet_us(p, track, packet);
	bool given = at != AV_NOPTS_VALUE;
	if (given) {
		cue->start = at + (int64_t)sub.start_display_time * 1000;
		cue->end = sub.end_display_time && sub.end_display_time != UINT32_MAX ?
			at + (int64_t)sub.end_display_time * 1000 : INT64_MAX;
		for (unsigned i = 0; i < sub.num_rects; i++) {
			char *text = sub.rects[i]->ass ? ass_text(sub.rects[i]->ass) : NULL;
			if (!text)
				continue;
			char *both = cue->text ? av_asprintf("%s\n%s", cue->text, text) : NULL;
			if (both) {
				av_free(cue->text);
				av_free(text);
				cue->text = both;
			} else if (cue->text) {
				av_free(text);
			} else {
				cue->text = text;
			}
		}
		if (!cue->text && cue_picture(&sub, cue)) {
			cue->canvas_width = FFMAX(decoder->width > 0 ? decoder->width : p->width, cue->x + cue->width);
			cue->canvas_height = FFMAX(decoder->height > 0 ? decoder->height : p->height, cue->y + cue->height);
		}
	}
	avsubtitle_free(&sub);
	return given;
}

static void cue_drop(Player *p, int at)
{
	av_free(p->cues[at].text);
	av_free(p->cues[at].pixels);
	memmove(&p->cues[at], &p->cues[at + 1], (size_t)(p->cue_count - at - 1) * sizeof(Cue));
	p->cue_count--;
}

// Under lock: adds a subtitle, which it takes, after ending those it ends: any without an end of its own, and, for a
// picture, every picture before, as one replaces the other. Those over go.
static void cue_add(Player *p, Cue *cue)
{
	const bool picture = !cue->text;
	const int64_t clock = clock_now(p);
	for (int i = p->cue_count - 1; i >= 0; i--) {
		Cue *c = &p->cues[i];
		if (c->start <= cue->start && c->end > cue->start && (c->end == INT64_MAX || (picture && c->pixels)))
			c->end = cue->start;
		if (c->end <= FFMIN(clock, cue->start))
			cue_drop(p, i);
	}
	if (cue->text && cue->end == INT64_MAX)
		cue->end = cue->start + SUBTITLE_OPEN_US;
	if ((!cue->text && !cue->pixels) || cue->end <= clock) {
		av_free(cue->text);
		av_free(cue->pixels);
		return;
	}
	if (p->cue_count == MAX_CUES)
		cue_drop(p, 0);
	cue->id = ++p->cue_id;
	p->cues[p->cue_count++] = *cue;
}

// The next packet of the track to decode now, or NULL for none yet. Under lock, which it gives up to read a file.
static AVPacket *subtitle_packet(Player *p, Track *track, AVPacket *held)
{
	const int64_t until = clock_now(p) + SUBTITLE_AHEAD_US;
	if (!track->file) {
		Packet *n = p->subtitle_next;
		if (!n || !n->packet)
			return NULL;
		const int64_t us = packet_us(p, track, n->packet);
		if (us != AV_NOPTS_VALUE && us > until)
			return NULL;
		p->subtitle_next = n->next;
		return av_packet_clone(n->packet);
	}
	// A file's packets are read one ahead: held is the one read and not yet due.
	SubtitleFile *file = track->file;
	pthread_mutex_unlock(&p->lock);
	while (!held->data && !file->ended) {
		file->read = true;
		guard_begin(&file->guard, READ_TIMEOUTS);
		const int r = guard_end(&file->guard, av_read_frame(file->format, held));
		if (r < 0 && r != AVERROR(EAGAIN))
			file->ended = true;
		else if (r >= 0 && held->stream_index != track->stream->index)
			av_packet_unref(held);
	}
	AVPacket *packet = NULL;
	if (held->data) {
		const int64_t us = packet_us(p, track, held);
		if (us == AV_NOPTS_VALUE || us <= until) {
			packet = av_packet_alloc();
			if (packet)
				av_packet_move_ref(packet, held);
		}
	}
	pthread_mutex_lock(&p->lock);
	return packet;
}

// A track chosen, or a seek: its file back to before the clock, far enough for what shows there.
static void subtitle_rewind(SubtitleFile *file, AVPacket *held, int64_t clock)
{
	av_packet_unref(held);
	const int64_t to = FFMAX(clock - SUBTITLE_KEEP_US, 0);
	if (file->read || to > 0) {
		guard_begin(&file->guard, READ_TIMEOUTS);
		int r = av_seek_frame(file->format, -1, to, AVSEEK_FLAG_BACKWARD);
		if (r < 0) // before the first subtitle, or a file with no index: from its beginning
			r = av_seek_frame(file->format, -1, 0, AVSEEK_FLAG_BYTE);
		// A text file's demuxer, which reads the whole file as it opens, takes no seek by bytes: the nearest
		// subtitle instead, which before the first is the first. (Without this a file whose first line starts after
		// 0 never went back, and the lines read once didn't show again after a seek or a change of track.)
		if (r < 0)
			r = avformat_seek_file(file->format, -1, INT64_MIN, to, INT64_MAX, 0);
		if (guard_end(&file->guard, r) < 0)
			av_log(NULL, AV_LOG_ERROR, "adk_media: no seeking in the subtitle file (%d)\n", r);
	}
	file->read = false;
	file->ended = false;
}

static void *subtitle_main(void *arg)
{
	Player *p = arg;
	AVCodecContext *decoder = NULL;
	AVPacket *held = av_packet_alloc();
	Track *track = NULL;
	int generation = -1, serial = -1;
	pthread_mutex_lock(&p->lock);
	while (held && !p->quit) {
		if (generation != p->subtitle_generation || (track && serial != p->serial)) {
			const bool changed = generation != p->subtitle_generation;
			generation = p->subtitle_generation;
			serial = p->serial;
			track = p->subtitle_track >= 0 ? &p->subtitle_tracks[p->subtitle_track] : NULL;
			cues_clear(p);
			p->subtitle_next = track && !track->file ? track->queue.first : NULL;
			const int64_t clock = p->seek_requested ? p->seek_us : clock_now(p);
			pthread_mutex_unlock(&p->lock);
			if (changed) {
				avcodec_free_context(&decoder);
				const int r = track ? open_decoder(track->stream, false, false, &decoder, NULL) : 0;
				if (r < 0)
					av_log(NULL, AV_LOG_ERROR, "adk_media: no decoder for the subtitles (%d)\n", r);
			} else if (decoder) {
				avcodec_flush_buffers(decoder);
			}
			if (track && track->file)
				subtitle_rewind(track->file, held, clock);
			pthread_mutex_lock(&p->lock);
			continue;
		}
		if (!decoder) {
			pthread_cond_wait(&p->subtitle_changed, &p->lock);
			continue;
		}
		AVPacket *packet = subtitle_packet(p, track, held);
		if (!packet) {
			struct timespec at;
			io_timeout(&at, SUBTITLE_POLL_MS);
			if (!p->quit)
				pthread_cond_clockwait(&p->subtitle_changed, &p->lock, CLOCK_MONOTONIC, &at);
			continue;
		}
		pthread_mutex_unlock(&p->lock);
		Cue cue;
		const bool got = decode_cue(p, decoder, track, packet, &cue);
		av_packet_free(&packet);
		pthread_mutex_lock(&p->lock);
		if (got && generation == p->subtitle_generation && serial == p->serial) {
			cue_add(p, &cue);
		} else if (got) {
			av_free(cue.text);
			av_free(cue.pixels);
		}
	}
	p->subtitle_done = true;
	pthread_cond_broadcast(&p->changed);
	pthread_mutex_unlock(&p->lock);
	avcodec_free_context(&decoder);
	av_packet_free(&held);
	return NULL;
}

// Ends a read that waits (on the network): Guard.
static int interrupted(void *opaque)
{
	const Guard *g = opaque;
	return __atomic_load_n(&g->player->quit, __ATOMIC_RELAXED) || (g->deadline_us && now_us() > g->deadline_us);
}

static Player *find(int id)
{
	return player && player->id == id ? player : NULL;
}

// What adk_media_open_options is given.
typedef struct {
	bool callback_io;
	int timeout_ms;
	char *user_agent;
	char *languages; // separated by commas, the first first
	char *subtitles[MAX_SUBTITLE_FILES];
	int subtitle_count;
	bool gpu; // decode on the GPU where it can
} OpenOptions;

// Languages as files name them: ISO 639-1, then the codes of ISO 639-2, the bibliographic and the terminological one.
// Norwegian's two written forms count as Norwegian.
static const char *const languages[][4] = {
	{ "ar", "ara" }, { "bg", "bul" }, { "ca", "cat" }, { "cs", "cze", "ces" }, { "da", "dan" }, { "de", "ger", "deu" },
	{ "el", "gre", "ell" }, { "en", "eng" }, { "es", "spa" }, { "et", "est" }, { "eu", "baq", "eus" },
	{ "fa", "per", "fas" }, { "fi", "fin" }, { "fr", "fre", "fra" }, { "ga", "gle" }, { "gl", "glg" }, { "he", "heb", "iw" },
	{ "hi", "hin" }, { "hr", "hrv", "scr" }, { "hu", "hun" }, { "id", "ind" }, { "is", "ice", "isl" }, { "it", "ita" },
	{ "ja", "jpn" }, { "ko", "kor" }, { "lt", "lit" }, { "lv", "lav" }, { "ms", "may", "msa" }, { "nl", "dut", "nld" },
	{ "no", "nor", "nob", "nno" }, { "no", "nb", "nn" }, { "pl", "pol" }, { "pt", "por", "pob" }, { "ro", "rum", "ron" },
	{ "ru", "rus" }, { "sk", "slo", "slk" }, { "sl", "slv" }, { "sr", "srp", "scc" }, { "sv", "swe" }, { "th", "tha" },
	{ "tr", "tur" }, { "uk", "ukr" }, { "vi", "vie" }, { "zh", "chi", "zho" },
};

// A language's code in one form: "fin", "fi-FI" and "FI" all "fi"; one not listed as it is, in lower case. out[0] is 0
// for none, "und" among them. True for one listed.
static bool language_code(const char *language, char out[8])
{
	int n = 0;
	for (; language && n < 7; n++) {
		const int c = av_tolower((uint8_t)language[n]);
		if (c < 'a' || c > 'z')
			break;
		out[n] = (char)c;
	}
	out[n] = '\0';
	if (!strcmp(out, "und") || !strcmp(out, "mis") || !strcmp(out, "zxx"))
		out[0] = '\0';
	for (size_t i = 0; i < FF_ARRAY_ELEMS(languages); i++)
		for (int c = 0; c < 4 && languages[i][c]; c++)
			if (!strcmp(out, languages[i][c])) {
				strcpy(out, languages[i][0]);
				return true;
			}
	return false;
}

static bool same_language(const char *a, const char *b)
{
	char x[8], y[8];
	language_code(a, x);
	language_code(b, y);
	return x[0] && !strcmp(x, y);
}

static void set_tag(char *to, size_t bytes, const char *value)
{
	snprintf(to, bytes, "%s", value ? value : "");
	for (char *c = to; *c; c++)
		if ((uint8_t)*c < ' ')
			*c = ' ';
	// Cut between characters, not within one.
	size_t n = strlen(to);
	if (n == bytes - 1) {
		while (n && ((uint8_t)to[n - 1] & 0xC0) == 0x80)
			n--;
		if (n && (uint8_t)to[n - 1] >= 0xC0)
			n--;
		to[n] = '\0';
	}
}

static const char *tag_of(const AVStream *stream, const char *key)
{
	const AVDictionaryEntry *e = av_dict_get(stream->metadata, key, NULL, 0);
	return e ? e->value : NULL;
}

static bool add_track(Track *tracks, int *count, AVStream *stream, SubtitleFile *file)
{
	if (*count == MAX_TRACKS || !avcodec_find_decoder(stream->codecpar->codec_id))
		return false;
	Track *t = &tracks[(*count)++];
	t->stream = stream;
	t->file = file;
	t->index = file ? -1 : stream->index;
	set_tag(t->language, sizeof(t->language), tag_of(stream, "language"));
	if (!strcmp(t->language, "und"))
		t->language[0] = '\0';
	// HLS's renditions have their name as the comment.
	const char *title = tag_of(stream, "title");
	set_tag(t->title, sizeof(t->title), title ? title : tag_of(stream, "comment"));
	t->is_default = stream->disposition & AV_DISPOSITION_DEFAULT;
	t->is_forced = stream->disposition & AV_DISPOSITION_FORCED;
	return true;
}

// The video and audio to play, and the tracks to choose from: those of the video's programme, where the media has
// programmes (a broadcast's, or an HLS stream's qualities, each of which lists the same tracks again). A picture
// attached to the file, such as an album's cover, is no video.
static int find_tracks(Player *p)
{
	AVFormatContext *f = p->format;
	int video = av_find_best_stream(f, AVMEDIA_TYPE_VIDEO, -1, -1, NULL, 0);
	if (video >= 0 && f->streams[video]->disposition & AV_DISPOSITION_ATTACHED_PIC) {
		video = -1;
		for (unsigned i = 0; i < f->nb_streams && video < 0; i++)
			if (f->streams[i]->codecpar->codec_type == AVMEDIA_TYPE_VIDEO &&
				!(f->streams[i]->disposition & AV_DISPOSITION_ATTACHED_PIC))
				video = (int)i;
	}
	p->video_index = video >= 0 ? video : -1;
	const int audio = av_find_best_stream(f, AVMEDIA_TYPE_AUDIO, -1, p->video_index, NULL, 0);
	const int first = p->video_index >= 0 ? p->video_index : audio;
	const AVProgram *program = first >= 0 ? av_find_program_from_stream(f, NULL, first) : NULL;
	p->audio_track = p->subtitle_track = -1;
	for (unsigned i = 0; i < f->nb_streams; i++) {
		AVStream *stream = f->streams[i];
		bool listed = !program;
		for (unsigned s = 0; program && s < program->nb_stream_indexes; s++)
			listed |= program->stream_index[s] == i;
		if (!listed)
			continue;
		if (stream->codecpar->codec_type == AVMEDIA_TYPE_AUDIO) {
			if (add_track(p->audio_tracks, &p->audio_track_count, stream, NULL) && (int)i == audio)
				p->audio_track = p->audio_track_count - 1;
		} else if (stream->codecpar->codec_type == AVMEDIA_TYPE_SUBTITLE) {
			add_track(p->subtitle_tracks, &p->subtitle_track_count, stream, NULL);
		}
	}
	if (p->audio_track < 0 && p->audio_track_count)
		p->audio_track = 0;
	return p->video_index < 0 && audio < 0 ? AVERROR_STREAM_NOT_FOUND : 0;
}

// The tracks to start with, by the languages asked for: the audio in the first of them there is, else the file's own
// choice; and subtitles only where a forced track (what's said in another language than the audio) is in that language,
// or, with the audio in none of them, in the first of them with one.
static void choose_tracks(Player *p, const char *wanted)
{
	const int side = AV_DISPOSITION_COMMENT | AV_DISPOSITION_VISUAL_IMPAIRED | AV_DISPOSITION_HEARING_IMPAIRED;
	char language[32];
	const char *spoken = NULL;
	for (const char *at = wanted; at && *at && !spoken;) {
		const size_t n = strcspn(at, ",");
		snprintf(language, sizeof(language), "%.*s", (int)FFMIN(n, sizeof(language) - 1), at);
		at += n + (at[n] == ',');
		int best = -1, best_score = -1;
		for (int i = 0; i < p->audio_track_count; i++) {
			const Track *t = &p->audio_tracks[i];
			if (!same_language(t->language, language))
				continue;
			const int score = 4 * !(t->stream->disposition & side) + 2 * t->is_default + (i == p->audio_track);
			if (score > best_score) {
				best = i;
				best_score = score;
			}
		}
		if (best >= 0) {
			p->audio_track = best;
			spoken = p->audio_tracks[best].language;
		}
	}
	for (const char *at = wanted; at && *at && p->subtitle_track < 0;) {
		const size_t n = strcspn(at, ",");
		snprintf(language, sizeof(language), "%.*s", (int)FFMIN(n, sizeof(language) - 1), at);
		at += n + (at[n] == ',');
		for (int i = 0; i < p->subtitle_track_count && p->subtitle_track < 0; i++) {
			const Track *t = &p->subtitle_tracks[i];
			if (t->is_forced && same_language(t->language, spoken ? spoken : language))
				p->subtitle_track = i;
		}
	}
	p->audio_index = p->audio_track >= 0 ? p->audio_tracks[p->audio_track].index : -1;
}

static bool is_url(const char *url)
{
	return strstr(url, "://") != NULL;
}

// The options for opening url: for what FFmpeg reads over the network itself, how long to wait for a server, to connect
// again to one that drops the connection, and how to introduce itself.
static AVDictionary *network_options(Player *p, const char *url, const OpenOptions *o)
{
	AVDictionary *options = NULL;
	if (o->callback_io) {
		// The HLS demuxer's keep-alive reuses the HTTP connection behind a segment's AVIOContext for the next one,
		// and asserts there is one: callback I/O has none. Each segment is a fetch of its own instead.
		av_dict_set(&options, "http_persistent", "0", 0);
		av_dict_set(&options, "http_multiple", "0", 0);
	} else if (is_url(url) && strncmp(url, "file:", 5)) {
		if (!strstr(url, "://127.0.0.1") && !strstr(url, "://localhost"))
			av_dict_set(&options, "recv_buffer_size", NETWORK_RECEIVE_BUFFER, 0);
		if (p->timeout_ms > 0)
			av_dict_set_int(&options, "rw_timeout", (int64_t)p->timeout_ms * 1000, 0);
		av_dict_set(&options, "reconnect", "1", 0);
		av_dict_set(&options, "reconnect_streamed", "1", 0);
		// The waits between tries double from 1 s; FFmpeg's own limit is two minutes.
		av_dict_set(&options, "reconnect_delay_max", "4", 0);
		if (o->user_agent && *o->user_agent)
			av_dict_set(&options, "user_agent", o->user_agent, 0);
	}
	return options;
}

static AVFormatContext *format_context(Player *p, Guard *guard, bool callback_io)
{
	AVFormatContext *f = avformat_alloc_context();
	if (!f)
		return NULL;
	guard->player = p;
	f->interrupt_callback = (AVIOInterruptCB){ interrupted, guard };
	if (callback_io) {
		f->opaque = p;
		f->io_open = io_open;
		f->io_close2 = io_close;
	}
	return f;
}

// A subtitle file beside the media, its tracks after the media's own: from a path, a URL, or, with callback I/O, a URL
// the app fetches. Its language is the one its name ends with ("film.fi.srt"), unless it says itself. A file that can't
// be read is left out: the media plays without it.
static void open_subtitles(Player *p, const char *url, const OpenOptions *o)
{
	SubtitleFile *file = &p->subtitle_files[p->subtitle_file_count];
	const bool fetched = o->callback_io && is_url(url);
	file->format = format_context(p, &file->guard, fetched);
	char *path = av_asprintf("%s%s", is_url(url) ? "" : "file:", url);
	int r = AVERROR(ENOMEM);
	if (file->format && path) {
		AVDictionary *options = is_url(url) ? network_options(p, url, o) : NULL;
		guard_begin(&file->guard, READ_TIMEOUTS);
		r = guard_end(&file->guard, avformat_open_input(&file->format, path, NULL, &options));
		av_dict_free(&options);
	}
	av_free(path);
	if (r < 0) {
		av_log(NULL, AV_LOG_ERROR, "adk_media: the subtitles in %s don't open (%d)\n", url, r);
		avformat_close_input(&file->format);
		return;
	}
	p->subtitle_file_count++;
	const char *name = url;
	for (const char *c = url; *c; c++)
		if (*c == '/' || *c == '\\')
			name = c + 1;
	char language[16] = "", base[160];
	bool forced = false;
	set_tag(base, sizeof(base), name);
	base[strcspn(base, "?#")] = '\0';
	// From the last dot back: the extension, then what the name says of the track.
	char *dot = strrchr(base, '.');
	if (dot)
		*dot = '\0';
	while ((dot = strrchr(base, '.'))) {
		char code[8];
		if (!av_strcasecmp(dot + 1, "forced"))
			forced = true;
		else if (!language[0] && strlen(dot + 1) <= 7 && language_code(dot + 1, code))
			set_tag(language, sizeof(language), code);
		else if (av_strcasecmp(dot + 1, "sdh") && av_strcasecmp(dot + 1, "cc") && av_strcasecmp(dot + 1, "default"))
			break;
		*dot = '\0';
	}
	set_tag(base, sizeof(base), name);
	base[strcspn(base, "?#")] = '\0';
	for (unsigned i = 0; i < file->format->nb_streams; i++) {
		AVStream *stream = file->format->streams[i];
		if (stream->codecpar->codec_type != AVMEDIA_TYPE_SUBTITLE ||
			!add_track(p->subtitle_tracks, &p->subtitle_track_count, stream, file))
			continue;
		Track *t = &p->subtitle_tracks[p->subtitle_track_count - 1];
		if (!t->language[0])
			set_tag(t->language, sizeof(t->language), language);
		if (!t->title[0])
			set_tag(t->title, sizeof(t->title), base);
		t->is_forced |= forced;
	}
}

// Whether the media is protected (DRM), which nothing here can play: as ASF's header says, Matroska's tracks (their key's
// id), and MP4's, by the formats of encrypted streams (encrypted_format is FFmpeg-xenon's own) and the licence systems'
// data.
static bool is_protected(const AVFormatContext *f)
{
	if (av_dict_get(f->metadata, "ASF_Protection_Type", NULL, 0) || av_dict_get(f->metadata, "encryption", NULL, 0))
		return true;
	static const uint32_t formats[] = { MKTAG('e', 'n', 'c', 'v'), MKTAG('e', 'n', 'c', 'a'), MKTAG('e', 'n', 'c', 't'),
		MKTAG('d', 'r', 'm', 's'), MKTAG('d', 'r', 'm', 'i'), MKTAG('d', 'r', 'm', 't') };
	const bool mov = strstr(f->iformat->name, "mov") != NULL;
	for (unsigned i = 0; i < f->nb_streams; i++) {
		const AVCodecParameters *par = f->streams[i]->codecpar;
		if (tag_of(f->streams[i], "enc_key_id") || tag_of(f->streams[i], "encrypted_format") ||
			av_packet_side_data_get(par->coded_side_data, par->nb_coded_side_data, AV_PKT_DATA_ENCRYPTION_INIT_INFO))
			return true;
		for (size_t t = 0; mov && t < FF_ARRAY_ELEMS(formats); t++)
			if (par->codec_tag == formats[t])
				return true;
	}
	return false;
}

// The opens under way, each with a player of its own that nothing else sees until it's ready, and the tokens cancelled
// before their open began (under players_lock).
typedef struct Opening {
	int token;
	Player *player;
	struct Opening *next;
} Opening;
static Opening *openings;
static int cancelled[CANCELLED_TOKENS];
static int cancelled_next;

// Everything of an open that reads the media. Without players_lock: a server that doesn't answer holds up this open
// alone.
static int open_media(Player *p, const char *url, const OpenOptions *o)
{
	p->timeout_ms = o->timeout_ms;
	p->network = !o->callback_io && is_url(url) && strncmp(url, "file:", 5);
	p->format = format_context(p, &p->guard, o->callback_io);
	// FFmpeg would take a drive (game:, hdd:) for a protocol's name: a path without "://" goes as file:.
	char *path = av_asprintf("%s%s", is_url(url) || o->callback_io ? "" : "file:", url);
	if (!p->format || !path) {
		av_free(path);
		return AVERROR(ENOMEM);
	}
	AVDictionary *options = network_options(p, url, o);
	guard_begin(&p->guard, OPEN_TIMEOUTS);
	int r = avformat_open_input(&p->format, path, NULL, &options);
	av_free(path);
	av_dict_free(&options);
	if (r >= 0 && is_protected(p->format))
		r = ERROR_PROTECTED;
	if (r >= 0)
		r = avformat_find_stream_info(p->format, NULL);
	r = guard_end(&p->guard, r);
	if (r < 0)
		return r;
	if (is_protected(p->format))
		return ERROR_PROTECTED;
	p->hls = strstr(p->format->iformat->name, "hls") != NULL;
	r = find_tracks(p);
	for (int i = 0; r >= 0 && i < o->subtitle_count && !__atomic_load_n(&p->quit, __ATOMIC_RELAXED); i++)
		open_subtitles(p, o->subtitles[i], o);
	if (r < 0)
		return r;
	choose_tracks(p, o->languages);
	if (p->video_index >= 0) {
		if (open_decoder(p->format->streams[p->video_index], true, o->gpu, &p->video, &p->gpu) < 0) {
			av_log(NULL, AV_LOG_ERROR, "adk_media: no decoder for the video\n");
			p->video_index = -1;
		} else {
			AVStream *stream = p->format->streams[p->video_index];
			open_unpack(p, stream);
			p->width = p->video->width;
			p->height = p->video->height;
			p->aspect = picture_aspect(p->width, p->height, av_guess_sample_aspect_ratio(p->format, stream, NULL));
			p->pitch = FFALIGN(p->width * 4, 64);
			for (int i = 0; i < VIDEO_BUFFERS; i++)
				if (!(p->planes[i] = av_frame_alloc()))
					return AVERROR(ENOMEM);
			for (int i = 0; i < DECODE_AHEAD; i++)
				if (!(p->decoded.frames[i] = av_frame_alloc()))
					return AVERROR(ENOMEM);
			p->decoded.ended_serial = -1;
			// As many frames ahead as DECODE_AHEAD_BYTES holds, 4:2:0 at the stream's depth.
			const AVCodecParameters *par = stream->codecpar;
			const AVPixFmtDescriptor *desc = av_pix_fmt_desc_get(par->format);
			const int64_t frame_bytes = FFMAX((int64_t)par->width * par->height * 3 / 2, 1) *
				(desc && desc->comp[0].depth > 8 ? 2 : 1);
			p->decoded.limit = (int)av_clip64(DECODE_AHEAD_BYTES / frame_bytes, DECODE_AHEAD_MIN, DECODE_AHEAD);
			p->cpu_decode_ahead = p->decoded.limit;
			if (p->gpu)
				p->decoded.limit = FFMIN(p->decoded.limit, GPU_DECODE_AHEAD);
		}
	}
	if (p->audio_index >= 0 && open_decoder(p->audio_tracks[p->audio_track].stream, false, false, &p->audio, NULL) < 0) {
		av_log(NULL, AV_LOG_ERROR, "adk_media: no decoder for the audio\n");
		p->audio_index = p->audio_track = -1;
	}
	return p->video_index < 0 && p->audio_index < 0 ? AVERROR_DECODER_NOT_FOUND : 0;
}

// Under players_lock, once the media is open: the audio output, and the player's threads.
static int start_player(Player *p)
{
	if (p->audio_index >= 0) {
		if (!sounds_join(true) || xsdk_audio_open(0) != STATUS_SUCCESS) {
			av_log(NULL, AV_LOG_ERROR, "adk_media: the audio output didn't open\n");
			avcodec_free_context(&p->audio);
			p->audio_index = p->audio_track = -1;
			p->audio_gone = p->audio_dead = true;
			if (p->video_index < 0)
				return AVERROR_DECODER_NOT_FOUND;
		} else {
			p->audio_open = true;
		}
	}
	apply_discards(p);
	int r = start_thread(&p->demux_thread, demux_main, p, DEMUX_HARDWARE_THREAD);
	p->demux_started = r >= 0;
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
	if (r >= 0 && p->subtitle_track_count) {
		r = start_thread(&p->subtitle_thread, subtitle_main, p, DEMUX_HARDWARE_THREAD);
		p->subtitle_started = r >= 0;
	}
	return r;
}

// Opens url: a path (the runtime's form, /game:/dir/file, or a drive's, hdd:\dir\file) or an http:// URL. Reads its
// header and the start of its streams, so it can take seconds over the network: call it off the UI thread. The
// player's id (> 0), paused at the start; AVERROR(EBUSY) while another player is open; AVERROR_EXIT once cancelled.
static int open_player(const char *url, const OpenOptions *o, int token)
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
	Player *p = player ? NULL : av_mallocz(sizeof(*p));
	if (!p) {
		const bool busy = player != NULL;
		pthread_mutex_unlock(&players_lock);
		return busy ? AVERROR(EBUSY) : AVERROR(ENOMEM);
	}
	pthread_mutex_init(&p->lock, NULL);
	pthread_cond_init(&p->changed, NULL);
	pthread_cond_init(&p->subtitle_changed, NULL);
	p->token = token;
	p->video_index = p->audio_index = p->audio_track = p->subtitle_track = -1;
	p->ready = p->locked = -1;
	p->volume = 1000;
	Opening opening = { token, p, openings };
	openings = &opening;
	for (int i = 0; token && i < CANCELLED_TOKENS; i++)
		if (cancelled[i] == token)
			p->quit = true;
	pthread_mutex_unlock(&players_lock);

	int r = p->quit ? AVERROR_EXIT : open_media(p, url, o);

	pthread_mutex_lock(&players_lock);
	for (Opening **link = &openings; *link; link = &(*link)->next)
		if (*link == &opening) {
			*link = opening.next;
			break;
		}
	if (p->quit)
		r = AVERROR_EXIT;
	else if (r >= 0 && player)
		r = AVERROR(EBUSY); // another open was quicker
	if (r >= 0)
		r = start_player(p);
	if (r >= 0) {
		p->id = next_id++;
		player = p;
		r = p->id;
	}
	if (r < 0) {
		player_stop_audio(p);
		sounds_start(); // any that were cut off to open the audio
	}
	pthread_mutex_unlock(&players_lock);
	if (r < 0)
		player_free(p);
	return r;
}

// Opens a file or a URL, paused at its start: the player's id (from 1), or an AVERROR. A path without "://" is a file.
int adk_media_open(const char *url)
{
	return open_player(url, &(OpenOptions){ .timeout_ms = DEFAULT_TIMEOUT_MS }, 0);
}

// Opens url as adk_media_open does, but with every byte of it, and of each URL an HLS playlist names, fetched by the
// app (callback I/O, above): url is only a name to the player, which passes it back in adk_media_io_url.
int adk_media_open_io(const char *url)
{
	return open_player(url, &(OpenOptions){ .callback_io = true }, 0);
}

// Opens url with options, "key=value" lines: io=1 for callback I/O, timeout_ms (how long to wait for a server that sends
// nothing, 0 for ever), user_agent, languages (codes separated by commas, the first first, for the tracks to start with)
// and subtitles (a file or URL of subtitles; a line for each). token, if not 0, is the caller's name for this open, for
// adk_media_cancel and adk_media_io_token. Besides an AVERROR, ERROR_PROTECTED for a protected file.
int adk_media_open_options(const char *url, const char *options, int token)
{
	OpenOptions o = { .timeout_ms = DEFAULT_TIMEOUT_MS };
	char *lines = av_strdup(options ? options : ""), *next = lines;
	if (!lines)
		return AVERROR(ENOMEM);
	while (next && *next) {
		char *line = next;
		next = strchr(line, '\n');
		if (next)
			*next++ = '\0';
		char *value = strchr(line, '=');
		if (!value)
			continue;
		*value++ = '\0';
		if (!strcmp(line, "io"))
			o.callback_io = *value == '1';
		else if (!strcmp(line, "timeout_ms"))
			o.timeout_ms = (int)strtol(value, NULL, 10);
		else if (!strcmp(line, "user_agent"))
			o.user_agent = value;
		else if (!strcmp(line, "gpu"))
			o.gpu = *value == '1';
		else if (!strcmp(line, "languages"))
			o.languages = value;
		else if (!strcmp(line, "subtitles") && o.subtitle_count < MAX_SUBTITLE_FILES)
			o.subtitles[o.subtitle_count++] = value;
	}
	const int r = open_player(url, &o, token);
	av_free(lines);
	return r;
}

// Cancels the open with this token, which returns AVERROR_EXIT as soon as what it waits for lets go: under way, or not
// begun yet. Returns at once. A player already open is not its to close.
int adk_media_cancel(int token)
{
	pthread_mutex_lock(&players_lock);
	bool found = false;
	for (Opening *o = openings; o; o = o->next)
		if (token && o->token == token) {
			__atomic_store_n(&o->player->quit, true, __ATOMIC_RELAXED);
			found = true;
		}
	if (!found)
		cancelled[cancelled_next++ % CANCELLED_TOKENS] = token;
	pthread_mutex_unlock(&players_lock);
	return 0;
}

// The picture's shape on a square-pixel screen, as a fraction, width (out[0]) to height (out[1]): the frame's shown last,
// its sample aspect ratio applied. 0 to 1 without video.
int adk_media_aspect(int id, int32_t *out)
{
	Player *p = find(id);
	if (!p)
		return AVERROR(EINVAL);
	pthread_mutex_lock(&p->lock);
	out[0] = p->video_index >= 0 ? p->aspect.num : 0;
	out[1] = p->video_index >= 0 ? p->aspect.den : 1;
	pthread_mutex_unlock(&p->lock);
	return 0;
}

// The tracks of a kind (TRACKS_AUDIO, TRACKS_SUBTITLES) into buffer, a line each: the language, the title, the codec and
// the flags (1 the default, 2 forced), with tabs between. Their count.
int adk_media_tracks(int id, int kind, char *buffer, int bytes)
{
	Player *p = find(id);
	if (!p || bytes <= 0)
		return AVERROR(EINVAL);
	const Track *tracks = kind == TRACKS_AUDIO ? p->audio_tracks : p->subtitle_tracks;
	const int count = kind == TRACKS_AUDIO ? p->audio_track_count : p->subtitle_track_count;
	int at = 0;
	buffer[0] = '\0';
	for (int i = 0; i < count && at < bytes; i++)
		at += snprintf(buffer + at, (size_t)(bytes - at), "%s\t%s\t%s\t%d\n", tracks[i].language, tracks[i].title,
			avcodec_get_name(tracks[i].stream->codecpar->codec_id), tracks[i].is_default + 2 * tracks[i].is_forced);
	return count;
}

// The track of a kind playing, from 0, or -1 for none.
int adk_media_track(int id, int kind)
{
	Player *p = find(id);
	if (!p)
		return -1;
	pthread_mutex_lock(&p->lock);
	const int track = kind == TRACKS_AUDIO ? p->audio_track : p->subtitle_track;
	pthread_mutex_unlock(&p->lock);
	return track;
}

// Under lock: every stream played to its end.
static bool all_ended(Player *p)
{
	return p->demux_ended && !p->seek_requested && (p->video_index < 0 || p->video_ended) &&
		(p->audio_index < 0 || p->audio_ended);
}

// Under lock: the demuxer goes back to the clock, for the track just chosen of a stream whose tracks are downloads of
// their own (HLS): what it has read ahead lacks that one. Not where it can't seek (a live stream): there the track starts
// where the download is, a few seconds ahead.
static void reread(Player *p)
{
	if (!p->hls || p->format->ctx_flags & AVFMTCTX_UNSEEKABLE)
		return;
	if (!p->seek_requested)
		p->seek_us = clock_now(p);
	p->seek_requested = true;
	pthread_cond_broadcast(&p->changed);
}

// Plays another track of a kind from here on, the clock and the video undisturbed (HLS seeks to where it is): an audio
// track, or a subtitle track, -1 for none.
int adk_media_set_track(int id, int kind, int track)
{
	Player *p = find(id);
	if (!p || track < (kind == TRACKS_AUDIO ? 0 : -1) ||
		track >= (kind == TRACKS_AUDIO ? p->audio_track_count : p->subtitle_track_count))
		return AVERROR(EINVAL);
	pthread_mutex_lock(&p->lock);
	int r = 0;
	if (kind == TRACKS_SUBTITLES && track != p->subtitle_track) {
		p->subtitle_track = track;
		p->subtitle_generation++;
		p->subtitle_next = NULL;
		cues_clear(p);
		p->discards_stale = true;
		if (track >= 0 && !p->subtitle_tracks[track].file)
			reread(p);
		pthread_cond_broadcast(&p->subtitle_changed);
	} else if (kind == TRACKS_AUDIO && (p->audio_dead || !p->audio_started)) {
		r = AVERROR(ENOSYS);
	} else if (kind == TRACKS_AUDIO && track != p->audio_track) {
		// The packets read ahead for each: those of the track left are kept as a spare one's are.
		Track *from = &p->audio_tracks[p->audio_track], *to = &p->audio_tracks[track];
		const bool over = all_ended(p);
		queue_clear(&from->queue);
		from->queue = p->audio_queue;
		p->audio_queue = to->queue;
		memset(&to->queue, 0, sizeof(to->queue));
		p->audio_track = track;
		p->audio_index = to->index;
		p->audio_gone = false;
		p->audio_generation++;
		if (!over)
			p->audio_ended = false;
		if (p->demux_ended && !p->audio_queue.first)
			queue_put(&p->audio_queue, NULL, p->serial);
		p->discards_stale = true;
		if (!over)
			reread(p);
		pthread_cond_broadcast(&p->changed);
	}
	pthread_mutex_unlock(&p->lock);
	return r;
}

// What the chosen subtitle track shows now: its number, from 1, one more each time it changes. With number the one given
// last, unchanged, that's all. Otherwise the text goes into text (UTF-8, empty for none; italics between the bytes 2 and
// 3), and out gets the picture's x, y, width and height (0 for no picture) and the size of the canvas they're on.
int adk_media_subtitle(int id, int number, char *text, int bytes, int32_t *out)
{
	Player *p = find(id);
	if (!p || bytes <= 0)
		return AVERROR(EINVAL);
	pthread_mutex_lock(&p->lock);
	const int64_t clock = clock_now(p);
	uint32_t shown = 0;
	for (int i = 0; i < p->cue_count; i++)
		if (p->cues[i].start <= clock && clock < p->cues[i].end)
			shown = (shown ^ (uint32_t)p->cues[i].id) * 16777619u + 1;
	if (shown != p->subtitle_shown || !p->subtitle_number) {
		p->subtitle_shown = shown;
		p->subtitle_number++;
	}
	if (p->subtitle_number != number) {
		int at = 0;
		text[0] = '\0';
		memset(out, 0, 6 * sizeof(*out));
		for (int i = 0; i < p->cue_count; i++) {
			const Cue *c = &p->cues[i];
			if (c->start > clock || clock >= c->end)
				continue;
			if (c->pixels) {
				out[0] = c->x;
				out[1] = c->y;
				out[2] = c->width;
				out[3] = c->height;
				out[4] = c->canvas_width;
				out[5] = c->canvas_height;
			}
			// The same text again is a layer of the one before (an outline, a shadow).
			bool again = false;
			for (int j = 0; c->text && j < i; j++)
				again |= p->cues[j].text && p->cues[j].start <= clock && clock < p->cues[j].end &&
					!strcmp(p->cues[j].text, c->text);
			if (c->text && !again && at + (int)strlen(c->text) + 2 < bytes)
				at += snprintf(text + at, (size_t)(bytes - at), "%s%s", at ? "\n" : "", c->text);
		}
	}
	const int now = p->subtitle_number;
	pthread_mutex_unlock(&p->lock);
	return now;
}

// The picture of the subtitle with this number, if it still shows, into pixels, its rows stride bytes apart: B, G, R, A,
// premultiplied. 1 if it did.
int adk_media_subtitle_pixels(int id, int number, uint8_t *pixels, int stride)
{
	Player *p = find(id);
	if (!p)
		return AVERROR(EINVAL);
	pthread_mutex_lock(&p->lock);
	const Cue *found = NULL;
	const int64_t clock = clock_now(p);
	for (int i = 0; i < p->cue_count && number == p->subtitle_number; i++)
		if (p->cues[i].pixels && p->cues[i].start <= clock && clock < p->cues[i].end)
			found = &p->cues[i];
	for (int y = 0; found && y < found->height; y++)
		memcpy(pixels + (ptrdiff_t)y * stride, found->pixels + (size_t)y * found->width * 4, (size_t)found->width * 4);
	pthread_mutex_unlock(&p->lock);
	return found != NULL;
}

// The video's frame rate. FFmpeg guesses twice it for VC-1 in ASF, where the fields' rate is all its times give and the
// container has no average to check that by: the rate in the stream's own header it is, then.
static AVRational frame_rate(Player *p)
{
	AVStream *stream = p->format->streams[p->video_index];
	const AVRational guess = av_guess_frame_rate(p->format, stream, NULL), own = stream->codecpar->framerate;
	const bool averaged = stream->avg_frame_rate.num > 0 && stream->avg_frame_rate.den > 0;
	if (!averaged && own.num > 0 && own.den > 0 && guess.den > 0 && av_q2d(own) < 0.7 * av_q2d(guess))
		return own;
	return guess;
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
	const AVCodecParameters *audio = p->audio_track >= 0 ? p->audio_tracks[p->audio_track].stream->codecpar : NULL;
	out[3] = audio ? audio->ch_layout.nb_channels : 0;
	out[4] = audio ? audio->sample_rate : 0;
	const AVRational rate = p->video_index >= 0 ? frame_rate(p) : (AVRational){ 0, 1 };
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
	const AVCodec *audio = p->audio_track >= 0 ?
		avcodec_find_decoder(p->audio_tracks[p->audio_track].stream->codecpar->codec_id) : NULL;
	const AVCodec *video = p->video_index >= 0 ?
		avcodec_find_decoder(p->format->streams[p->video_index]->codecpar->codec_id) : NULL;
	snprintf(buffer, (size_t)bytes, "%s %s %s", video ? video->name : "-", audio ? audio->name : "-",
		p->format->iformat->name);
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
	bool ended = all_ended(p);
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

// 709 or 601: the frame's own matrix, or by its height when it doesn't say.
static int matrix_of(const AVFrame *f)
{
	return f->colorspace == AVCOL_SPC_BT709 ? 709 :
		f->colorspace == AVCOL_SPC_BT470BG || f->colorspace == AVCOL_SPC_SMPTE170M ? 601 : f->height > 576 ? 709 : 601;
}

static bool full_range(const AVFrame *f)
{
	return f->color_range == AVCOL_RANGE_JPEG || f->format == AV_PIX_FMT_YUVJ420P;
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
		out[6] = matrix_of(f);
		out[7] = full_range(f);
	}
	pthread_mutex_unlock(&p->lock);
	return locked >= 0;
}

// The video frame due now when it's the GPU's, for the app to draw where it is: *hold keeps it, past the player's end too,
// until adk_media_release_planes, by when what draws it must be in the GPU's commands. planes[0] Y, [1] U and [2] V as
// linear textures of one byte a sample, each with its borders; out[0], out[1] and out[5] to out[7] as
// adk_media_lock_planes', out[2] Y's bytes a row and out[3] U's and V's, which are also the textures' widths, out[4] Y's
// rows and out[8] U's and V's, and out[9] and out[10] where the picture begins in them, across and down alike. last is
// the number of the frame taken last. 1 with a frame, 0 when there's none newer, and 2 when it's not the GPU's: for
// adk_media_lock_planes.
int adk_media_take_planes(int id, int last, void **hold, uint8_t **planes, int32_t *out)
{
	Player *p = find(id);
	if (!p)
		return AVERROR(EINVAL);
	pthread_mutex_lock(&p->lock);
	const int at = p->ready >= 0 ? p->ready : p->locked;
	const AVFrame *f = at >= 0 && p->kinds[at] & HOLDS_PLANES ? p->planes[at] : NULL;
	GpuFrame g;
	int r = 0;
	if (f && p->ready_number[at] != last) {
		if (!adk_gpu_video_frame(f, &g)) {
			r = 2;
		} else if (!(*hold = av_frame_clone(f))) {
			r = AVERROR(ENOMEM);
		} else {
			for (int i = 0; i < 3; i++)
				planes[i] = g.planes[i];
			out[0] = f->width;
			out[1] = f->height;
			out[2] = g.pitch[0];
			out[3] = g.pitch[1];
			out[4] = g.rows[0];
			out[5] = p->ready_number[at];
			out[6] = matrix_of(f);
			out[7] = full_range(f);
			out[8] = g.rows[1];
			out[9] = g.border[0];
			out[10] = g.border[1];
			r = 1;
		}
	}
	pthread_mutex_unlock(&p->lock);
	return r;
}

int adk_media_release_planes(void *hold)
{
	av_frame_free(&(AVFrame *){ hold });
	return 0;
}

// The host's GPU (adk_gpu.h), for players opened with the option gpu=1 to decode on. 0, or AVERROR(ENOSYS) when the host
// is of another version than the DLL: then the CPU decodes.
int adk_media_set_gpu(const void *table)
{
	return adk_gpu_set(table) ? 0 : AVERROR(ENOSYS);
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

// The newest samples of the media's that have been played, not those queued ahead, in mono at 48 kHz and before the
// volume, oldest first: count of them, up to HEARD_MAX_SAMPLES. 1, or 0 with zeros when nothing is heard: paused, waiting,
// ended, or no audio.
int adk_media_samples(int id, float *out, int count)
{
	Player *p = find(id);
	if (!p || count <= 0 || count > HEARD_MAX_SAMPLES)
		return AVERROR(EINVAL);
	memset(out, 0, (size_t)count * sizeof(float));
	if (!p->audio_open)
		return 0;
	XsdkAudioStats stats;
	xsdk_audio_stats(&stats);
	pthread_mutex_lock(&p->lock);
	const int64_t now = av_gettime_relative();
	if (stats.played != p->heard_frame) {
		p->heard_frame = stats.played;
		p->heard_since = now;
	}
	const uint32_t queued = (uint32_t)p->audio_frames_queued;
	const bool heard = p->playing && stats.played > 0 && stats.played <= queued && now - p->heard_since < HEARD_STILL_US &&
		queued - stats.played + HEARD_MAX_SAMPLES / XSDK_AUDIO_FRAME_SAMPLES + 1 < AUDIO_TIMES;
	if (heard) {
		// From the end of the frame playing, back.
		int64_t at = (int64_t)stats.played * XSDK_AUDIO_FRAME_SAMPLES - count;
		for (int i = FFMAX(0, (int)-at); i < count;) {
			const int64_t sample = at + i;
			const int within = (int)(sample % XSDK_AUDIO_FRAME_SAMPLES);
			const int n = FFMIN(count - i, XSDK_AUDIO_FRAME_SAMPLES - within);
			memcpy(out + i, p->heard[sample / XSDK_AUDIO_FRAME_SAMPLES % AUDIO_TIMES] + within, (size_t)n * sizeof(float));
			i += n;
		}
	}
	pthread_mutex_unlock(&p->lock);
	return heard;
}

// adk_media_spectrum's transform, made the first time and kept, and its room; under spectrum_lock.
static pthread_mutex_t spectrum_lock = PTHREAD_MUTEX_INITIALIZER;
static struct {
	AVTXContext *tx;
	av_tx_fn run;
	float *window, *in;
	AVComplexFloat *out;
} spectrum;

static bool spectrum_ready(void)
{
	if (spectrum.tx)
		return true;
	const float scale = 1;
	av_freep(&spectrum.window);
	av_freep(&spectrum.in);
	av_freep(&spectrum.out);
	spectrum.window = av_malloc(SPECTRUM_SAMPLES * sizeof(float));
	spectrum.in = av_malloc(SPECTRUM_SAMPLES * sizeof(float));
	spectrum.out = av_malloc((SPECTRUM_SAMPLES / 2 + 1) * sizeof(AVComplexFloat));
	if (!spectrum.window || !spectrum.in || !spectrum.out ||
		av_tx_init(&spectrum.tx, &spectrum.run, AV_TX_FLOAT_RDFT, 0, SPECTRUM_SAMPLES, &scale, 0) < 0)
		return false;
	// Hann's, scaled so a sine at full scale comes out as 1.
	for (int i = 0; i < SPECTRUM_SAMPLES; i++)
		spectrum.window[i] = (float)((1 - cos(2 * M_PI * i / SPECTRUM_SAMPLES)) * 2 / SPECTRUM_SAMPLES);
	return true;
}

// How loud the media is now, by pitch, before the volume: bands of them from 40 Hz to 16 kHz, each as many times higher
// than the one before, 0 at -70 dB and below to 1 at -10 dB and above (of full scale), the loudest in the band. 1, or 0
// with zeros when nothing is heard (adk_media_samples).
int adk_media_spectrum(int id, float *out, int bands)
{
	if (bands <= 0 || bands > SPECTRUM_BANDS)
		return AVERROR(EINVAL);
	memset(out, 0, (size_t)bands * sizeof(float));
	pthread_mutex_lock(&spectrum_lock);
	int r = spectrum_ready() ? adk_media_samples(id, spectrum.in, SPECTRUM_SAMPLES) : AVERROR(ENOMEM);
	if (r == 1) {
		for (int i = 0; i < SPECTRUM_SAMPLES; i++)
			spectrum.in[i] *= spectrum.window[i];
		spectrum.run(spectrum.tx, spectrum.out, spectrum.in, sizeof(float));
		// Each step's power, over its complex number.
		float *const power = (float *)spectrum.out;
		for (int i = 0; i <= SPECTRUM_SAMPLES / 2; i++)
			power[i] = spectrum.out[i].re * spectrum.out[i].re + spectrum.out[i].im * spectrum.out[i].im;
		const float step = (float)XSDK_AUDIO_RATE_HZ / SPECTRUM_SAMPLES, ratio = powf(16000.0f / 40, 1.0f / bands);
		float low = 40 / step;
		for (int b = 0; b < bands; b++) {
			const float high = low * ratio, middle = (low + high) / 2;
			// Between two steps for a band narrower than one, or each low band would be as its neighbour.
			const int at = (int)middle;
			float most = power[at] + (power[at + 1] - power[at]) * (middle - at);
			for (int i = (int)ceilf(low); i < high; i++)
				most = FFMAX(most, power[i]);
			out[b] = av_clipf((10 * log10f(most + 1e-12f) + 70) / 60, 0, 1);
			low = high;
		}
	}
	pthread_mutex_unlock(&spectrum_lock);
	return r;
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
	const char *threading = "-";
	int decoder_threads = 0;
	// The audio thread changes its decoder with the track, and the video thread its own (fall_back).
	pthread_mutex_lock(&p->lock);
	const bool gpu = p->gpu;
	if (p->video) {
		avcodec_string(video, sizeof(video), p->video, 0);
		decoder_threads = p->video->thread_count;
		threading = p->video->active_thread_type == FF_THREAD_FRAME ? "frame" :
			p->video->active_thread_type == FF_THREAD_SLICE ? "slice" : "none";
	}
	if (p->audio)
		avcodec_string(audio, sizeof(audio), p->audio, 0);
	pthread_mutex_unlock(&p->lock);
	int64_t video_rate = p->video_index >= 0 ? p->format->streams[p->video_index]->codecpar->bit_rate : 0;
	int64_t audio_rate = p->audio_index >= 0 ? p->format->streams[p->audio_index]->codecpar->bit_rate : 0;
	pthread_mutex_lock(&p->lock);
	int64_t read = p->bytes_read, video_queue = p->video_queue.bytes, audio_queue = p->audio_queue.bytes;
	int64_t clock = clock_now(p), shown = p->shown_us;
	int output = p->output;
	int ahead = p->decoded.count, ahead_limit = p->decoded.limit, no_buffer = p->dropped_no_buffer;
	int resyncs = p->resyncs;
	int64_t spare = 0, subtitles = 0;
	for (int i = 0; i < p->audio_track_count; i++)
		spare += p->audio_tracks[i].queue.bytes;
	for (int i = 0; i < p->subtitle_track_count; i++)
		subtitles += p->subtitle_tracks[i].queue.bytes;
	pthread_mutex_unlock(&p->lock);
	snprintf(buffer, (size_t)bytes,
		"video=%s\naudio=%s\ncontainer=%s\nbitrate=%" PRId64 "\nvideo_bitrate=%" PRId64 "\naudio_bitrate=%" PRId64 "\n"
		"read_bytes=%" PRId64 "\nvideo_queue_bytes=%" PRId64 "\naudio_queue_bytes=%" PRId64 "\nclock_ms=%" PRId64 "\n"
		"shown_ms=%" PRId64 "\ndecoder_threads=%d\nthreading=%s\nscale_threads=%d\nskip=%d\noutput=%s\n"
		"frames_ahead=%d\nframes_ahead_limit=%d\ndropped_no_buffer=%d\nresyncs=%d\n"
		"other_audio_bytes=%" PRId64 "\nsubtitle_bytes=%" PRId64 "\ndecoder=%s\nfree_bytes=%u\n",
		video, audio, p->format->iformat->long_name ? p->format->iformat->long_name : p->format->iformat->name,
		p->format->bit_rate, video_rate, audio_rate, read, video_queue, audio_queue, clock / 1000, shown / 1000,
		decoder_threads, threading,
		SCALE_THREADS, p->skip_level, output == OUTPUT_PLANES ? "planes" : "bgra", ahead, ahead_limit, no_buffer,
		resyncs, spare, subtitles, gpu ? "gpu" : "cpu", (unsigned)adk_media_runtime_free_bytes());
	return 0;
}

// The C library's heap in use, in KB: what malloc holds in its heap and the blocks it mapped apart (FFmpeg's frames),
// for a check that opening and closing players gives the memory back.
int adk_media_heap_kb(void)
{
	struct mallinfo info = mallinfo();
	return (int)(((size_t)info.uordblks + (size_t)info.hblkhd) / 1024);
}

// A player whose read didn't end in time: freed once it does, on a thread of its own.
static void *reap_main(void *arg)
{
	player_free(arg);
	return NULL;
}

// Stops the player and frees it, its frames with it: a frame locked is gone too. The audio output is free for the next
// player, or the sounds, when this returns. A read waiting on the network ends within a tenth of a second or so, but a
// name being looked up takes the console its own time: past CLOSE_WAIT_MS the rest is freed later, on another thread.
int adk_media_close(int id)
{
	pthread_mutex_lock(&players_lock);
	Player *p = find(id);
	if (!p) {
		pthread_mutex_unlock(&players_lock);
		return AVERROR(EINVAL);
	}
	player = NULL;
	player_stop_audio(p);
	sounds_start();
	pthread_mutex_unlock(&players_lock);

	struct timespec at;
	io_timeout(&at, CLOSE_WAIT_MS);
	pthread_mutex_lock(&p->lock);
	bool reading = true;
	for (int r = 0; reading && r != ETIMEDOUT;) {
		reading = (p->demux_started && !p->demux_done) || (p->subtitle_started && !p->subtitle_done);
		if (reading)
			r = pthread_cond_clockwait(&p->changed, &p->lock, CLOCK_MONOTONIC, &at);
	}
	pthread_mutex_unlock(&p->lock);
	pthread_t reaper;
	if (reading && start_thread(&reaper, reap_main, p, DEMUX_HARDWARE_THREAD) >= 0) {
		xsdk_log_write("adk_media: closing while a read waits: the player is freed once it ends");
		pthread_detach(reaper);
		return 0;
	}
	player_free(p);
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
XSDK_EXPORT(27, adk_media_open_options);
XSDK_EXPORT(28, adk_media_cancel);
XSDK_EXPORT(29, adk_media_io_token);
XSDK_EXPORT(30, adk_media_aspect);
XSDK_EXPORT(31, adk_media_tracks);
XSDK_EXPORT(32, adk_media_track);
XSDK_EXPORT(33, adk_media_set_track);
XSDK_EXPORT(34, adk_media_subtitle);
XSDK_EXPORT(35, adk_media_subtitle_pixels);
XSDK_EXPORT(36, adk_media_samples);
XSDK_EXPORT(37, adk_media_spectrum);
XSDK_EXPORT(38, adk_media_set_gpu);
XSDK_EXPORT(39, adk_media_take_planes);
XSDK_EXPORT(40, adk_media_release_planes);
