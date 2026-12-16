// What adk_media.c and the pretend console (host.c) need that mingw-w64 hasn't got. Included before everything.
#include <pthread.h>
#include <time.h>
#include <stddef.h>
static inline int pthread_cond_clockwait(pthread_cond_t *c, pthread_mutex_t *m, clockid_t clock, const struct timespec *at)
{
	struct timespec now, real;
	clock_gettime(clock, &now);
	clock_gettime(CLOCK_REALTIME, &real);
	long long ns = (at->tv_sec - now.tv_sec) * 1000000000LL + at->tv_nsec - now.tv_nsec;
	if (ns < 0) ns = 0;
	ns += real.tv_nsec;
	real.tv_sec += ns / 1000000000; real.tv_nsec = ns % 1000000000;
	return pthread_cond_timedwait(c, m, &real);
}
struct mallinfo { int uordblks, hblkhd; };
static inline struct mallinfo mallinfo(void) { return (struct mallinfo){ 0 }; }
#define ESTALE 1160
__declspec(dllimport) void __stdcall Sleep(unsigned long ms);
__declspec(dllimport) unsigned __stdcall timeBeginPeriod(unsigned);
static inline int wait_until(const struct timespec *at)
{
	struct timespec now;
	timeBeginPeriod(1);
	for (;;) {
		clock_gettime(CLOCK_MONOTONIC, &now);
		long long ns = (at->tv_sec - now.tv_sec) * 1000000000LL + at->tv_nsec - now.tv_nsec;
		if (ns <= 0) return 0;
		Sleep(ns > 2000000 ? (unsigned long)(ns / 1000000 - 1) : 0);
	}
}
#undef clock_nanosleep
#define clock_nanosleep(clock, flags, at, left) wait_until(at)
