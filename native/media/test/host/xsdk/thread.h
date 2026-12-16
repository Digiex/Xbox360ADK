#include <pthread.h>
#include <stdint.h>

static inline void xsdk_thread_place(void *thread, uint32_t hardware_thread)
{
	(void)thread;
	(void)hardware_thread;
}
static inline void *xsdk_pthread_handle(pthread_t thread)
{
	(void)thread;
	return 0;
}
