// Plays a file or URL through adk_media.c on a PC, doing what the command line says, a step after another:
//
//   mediatest [key=value ...] url step ...
//
// The key=value arguments are adk_media_open_options' lines. The steps, each printing a line or more:
//   play pause close        wait=MS  seek=MS  audio=N  subs=N  state  pos  end (waits for the end)
//   info aspect tracks      stats details
//   tone   the pitch of what the speakers play, Hz, and how loud
//   bands=N  the pitch and height of the tallest of N bands, how many are over 0.2, and how long the call took
//   volume=N
//   sub    the subtitle showing; watch=MS its changes as they come; picture=FILE its picture as a PAM
//   sound  a UI sound, and how long the call took
//   log=LEVEL  FFmpeg's messages up to this level (48 the debug ones), to stderr
//   again=URL  a second open meanwhile; cancel=MS, before the url, cancels the open after that long
// run.py makes the files and checks the answers.
#include <math.h>
#include <pthread.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>
#include <unistd.h>

#include <libavutil/log.h>

#include "host.h"

int adk_media_open_options(const char *url, const char *options, int token);
int adk_media_cancel(int token);
int adk_media_info(int id, int32_t *out);
int adk_media_aspect(int id, int32_t *out);
int adk_media_tracks(int id, int kind, char *buffer, int bytes);
int adk_media_track(int id, int kind);
int adk_media_set_track(int id, int kind, int track);
int adk_media_subtitle(int id, int number, char *text, int bytes, int32_t *out);
int adk_media_subtitle_pixels(int id, int number, uint8_t *pixels, int stride);
int adk_media_play(int id);
int adk_media_pause(int id);
int adk_media_seek(int id, int ms);
int adk_media_position(int id);
int adk_media_state(int id);
int adk_media_lock_frame(int id, uint8_t **pixels, int32_t *out);
int adk_media_unlock_frame(int id);
int adk_media_stats(int id, int32_t *out);
int adk_media_details(int id, char *buffer, int bytes);
int adk_media_samples(int id, float *out, int count);
int adk_media_spectrum(int id, float *out, int bands);
int adk_media_set_volume(int id, int per_mille);
int adk_media_close(int id);
int adk_media_sound(const int16_t *pcm, int frames, int channels);

static int64_t now_ms(void)
{
	struct timespec t;
	clock_gettime(CLOCK_MONOTONIC, &t);
	return (int64_t)t.tv_sec * 1000 + t.tv_nsec / 1000000;
}

static int cancel_after = -1;

static void *cancel_main(void *arg)
{
	(void)arg;
	usleep((useconds_t)cancel_after * 1000);
	const int64_t at = now_ms();
	adk_media_cancel(1);
	printf("cancelled in %lld ms\n", (long long)(now_ms() - at));
	return NULL;
}

static void print_text(const char *text)
{
	for (; *text; text++)
		if (*text == '\n')
			printf("|");
		else if (*text == 2)
			printf("<i>");
		else if (*text == 3)
			printf("</i>");
		else
			putchar(*text);
}

// Takes frames as an app does, once every 16 ms.
static void run(int id, int ms, int *number)
{
	const int64_t until = now_ms() + ms;
	while (now_ms() < until) {
		uint8_t *pixels;
		int32_t frame[4], at[6];
		if (adk_media_lock_frame(id, &pixels, frame) == 1)
			adk_media_unlock_frame(id);
		if (number) {
			char text[4096];
			const int n = adk_media_subtitle(id, *number, text, sizeof(text), at);
			if (n != *number) {
				printf("sub %d ", adk_media_position(id));
				print_text(text);
				if (at[2])
					printf("[%d,%d %dx%d on %dx%d]", at[0], at[1], at[2], at[3], at[4], at[5]);
				printf("\n");
				*number = n;
			}
		}
		usleep(16000);
	}
}

static void tone(void)
{
	static float samples[9600];
	const int n = host_heard(samples, 9600);
	int crossings = 0;
	double power = 0;
	for (int i = 1; i < n; i++) {
		crossings += samples[i - 1] < 0 && samples[i] >= 0;
		power += samples[i] * samples[i];
	}
	printf("tone %.0f level %.3f\n", crossings * 48000.0 / (n ? n : 1), sqrt(power / (n ? n : 1)));
}

int main(int argc, char **argv)
{
	char options[4096] = "";
	int at = 1;
	for (; at < argc && strchr(argv[at], '=') && !strstr(argv[at], "://"); at++) {
		if (!strncmp(argv[at], "cancel=", 7)) {
			cancel_after = atoi(argv[at] + 7);
			continue;
		}
		strcat(options, argv[at]);
		strcat(options, "\n");
	}
	for (; at < argc && strstr(argv[at], "://") && strchr(argv[at], '=') && !strncmp(argv[at], "subtitles=", 10); at++) {
		strcat(options, argv[at]);
		strcat(options, "\n");
	}
	if (at >= argc)
		return 2;
	setvbuf(stdout, NULL, _IOLBF, 0);
	pthread_t canceller;
	if (cancel_after == 0)
		cancel_main(NULL);
	else if (cancel_after > 0)
		pthread_create(&canceller, NULL, cancel_main, NULL);
	int64_t from = now_ms();
	const int id = adk_media_open_options(argv[at++], options, 1);
	printf("open %s%d in %lld ms\n", id > 0 ? "player " : "", id, (long long)(now_ms() - from));
	if (cancel_after > 0)
		pthread_join(canceller, NULL);
	if (id < 0)
		return 1;
	for (; at < argc; at++) {
		char *step = argv[at], *value = strchr(step, '=');
		const int n = value ? atoi(value + 1) : 0;
		char text[4096];
		int32_t out[8];
		if (value)
			*value++ = '\0';
		if (!strcmp(step, "play")) {
			adk_media_play(id);
		} else if (!strcmp(step, "pause")) {
			adk_media_pause(id);
		} else if (!strcmp(step, "wait")) {
			run(id, n, NULL);
		} else if (!strcmp(step, "watch")) {
			int number = 0;
			run(id, n, &number);
		} else if (!strcmp(step, "seek")) {
			adk_media_seek(id, n);
		} else if (!strcmp(step, "audio") || !strcmp(step, "subs")) {
			const int kind = !strcmp(step, "subs");
			const int r = adk_media_set_track(id, kind, n);
			printf("%s %d now %d\n", step, r, adk_media_track(id, kind));
		} else if (!strcmp(step, "state")) {
			printf("state %d\n", adk_media_state(id));
		} else if (!strcmp(step, "pos")) {
			printf("pos %d\n", adk_media_position(id));
		} else if (!strcmp(step, "end")) {
			const int64_t until = now_ms() + 60000;
			while (adk_media_state(id) == 2 && now_ms() < until)
				run(id, 20, NULL);
			printf("end state %d pos %d\n", adk_media_state(id), adk_media_position(id));
		} else if (!strcmp(step, "info")) {
			adk_media_info(id, out);
			printf("info %d ms, %dx%d, %d channels %d Hz, %d/%d fps\n", out[0], out[1], out[2], out[3], out[4],
				out[5], out[6]);
		} else if (!strcmp(step, "aspect")) {
			adk_media_aspect(id, out);
			printf("aspect %d:%d\n", out[0], out[1]);
		} else if (!strcmp(step, "tracks")) {
			for (int kind = 0; kind < 2; kind++) {
				const int count = adk_media_tracks(id, kind, text, sizeof(text));
				printf("%s tracks %d playing %d\n%s", kind ? "subtitle" : "audio", count, adk_media_track(id, kind), text);
			}
		} else if (!strcmp(step, "tone")) {
			tone();
		} else if (!strcmp(step, "volume")) {
			adk_media_set_volume(id, n);
		} else if (!strcmp(step, "bands")) {
			static float bands[256], samples[4096];
			struct timespec before, after;
			clock_gettime(CLOCK_MONOTONIC, &before);
			const int r = adk_media_spectrum(id, bands, n);
			clock_gettime(CLOCK_MONOTONIC, &after);
			int most = 0, over = 0;
			for (int i = 0; i < n; i++) {
				most = bands[i] > bands[most] ? i : most;
				over += bands[i] > 0.2f;
			}
			double power = 0;
			const int s = adk_media_samples(id, samples, 4096);
			for (int i = 0; i < 4096; i++)
				power += samples[i] * samples[i];
			printf("bands %d %d highest %.0f Hz at %.2f, %d over, level %.3f, %lld us\n", r, s,
				40 * pow(400, (most + 0.5) / n), bands[most], over, sqrt(power / 4096),
				(long long)((after.tv_sec - before.tv_sec) * 1000000 + (after.tv_nsec - before.tv_nsec) / 1000));
		} else if (!strcmp(step, "sub") || !strcmp(step, "picture")) {
			const int number = adk_media_subtitle(id, 0, text, sizeof(text), out);
			printf("sub ");
			print_text(text);
			if (out[2])
				printf("[%d,%d %dx%d on %dx%d]", out[0], out[1], out[2], out[3], out[4], out[5]);
			printf("\n");
			if (value && out[2]) {
				uint8_t *pixels = malloc((size_t)out[2] * out[3] * 4);
				printf("picture %d\n", adk_media_subtitle_pixels(id, number, pixels, out[2] * 4));
				FILE *f = fopen(value, "wb");
				fprintf(f, "P7\nWIDTH %d\nHEIGHT %d\nDEPTH 4\nMAXVAL 255\nTUPLTYPE RGB_ALPHA\nENDHDR\n", out[2], out[3]);
				for (int i = 0; i < out[2] * out[3]; i++) {
					const uint8_t *b = pixels + 4 * i, rgba[4] = { b[2], b[1], b[0], b[3] };
					fwrite(rgba, 4, 1, f);
				}
				fclose(f);
				free(pixels);
			}
		} else if (!strcmp(step, "log")) {
			av_log_set_level(n);
		} else if (!strcmp(step, "stats")) {
			adk_media_stats(id, out);
			printf("stats decoded %d shown %d dropped %d audio %d silent %d\n", out[0], out[1], out[2], out[3], out[5]);
		} else if (!strcmp(step, "details")) {
			adk_media_details(id, text, sizeof(text));
			printf("%s", text);
		} else if (!strcmp(step, "sound")) {
			static int16_t click[480];
			from = now_ms();
			adk_media_sound(click, 480, 1);
			printf("sound in %lld ms\n", (long long)(now_ms() - from));
		} else if (!strcmp(step, "again")) {
			from = now_ms();
			const int r = adk_media_open_options(value, "", 2);
			printf("again %d in %lld ms\n", r, (long long)(now_ms() - from));
		} else if (!strcmp(step, "close")) {
			from = now_ms();
			const int r = adk_media_close(id);
			printf("close %d in %lld ms\n", r, (long long)(now_ms() - from));
		} else {
			fprintf(stderr, "what is %s?\n", step);
			return 2;
		}
	}
	return 0;
}
