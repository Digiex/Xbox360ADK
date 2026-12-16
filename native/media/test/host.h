#ifndef ADK_MEDIA_TEST_HOST_H
#define ADK_MEDIA_TEST_HOST_H

// What the pretend audio device keeps of what it played: two seconds of the front left and centre channels, summed.
enum { HEARD_SAMPLES = 96000 };
// The last samples it played, the newest last; how many there were.
int host_heard(float *out, int samples);

#endif
