// The console's GPU as the .NET host has it open, for adkmedia.dll to decode video on: the DLL has an xsdk of its own,
// whose GPU layer isn't open and can't be, as the ring has one writer. The host fills an AdkGpu
// (native/xenon_display.c, adk_native_gpu), MediaPlayer hands it to adk_media_set_gpu, and native/media/gpu_host.c calls
// the host's xsdk through it.
#ifndef ADK_GPU_H
#define ADK_GPU_H

#include <stdbool.h>
#include <stdint.h>

#include "xsdk/gpu.h"
#include "xsdk/shader.h"

enum {
	// One more whenever AdkGpu changes, or xsdk's structures it passes: the DLL then decodes on the CPU over a host of
	// another version, whose sizes below differ too.
	ADK_GPU_VERSION = 1,
};

typedef struct {
	uint32_t version;
	uint32_t size_bytes, shader_bytes, blend_bytes, blend_state_bytes;
	// Held around every run of calls that write to the ring, ended with a fence: the app's own drawing waits meanwhile.
	void (*lock)(void *opaque);
	void (*unlock)(void *opaque);
	// xsdk's functions of these names (xsdk/gpu.h, xsdk/shader.h).
	uint32_t (*address)(volatile const uint32_t *memory);
	volatile uint32_t *(*alloc)(uint32_t size_bytes);
	void (*free)(volatile uint32_t *memory);
	void (*blend_state)(XsdkBlendState *state, const XsdkBlend *setting);
	uint64_t (*clock_value)(volatile const uint32_t *words);
	void (*draw)(uint32_t primitive_type, uint32_t vertex_count);
	uint32_t (*fence)(void);
	bool (*fence_done)(uint32_t fence);
	void (*invalidate)(uint32_t address, uint32_t size_bytes);
	volatile uint32_t *(*reserve)(uint32_t dword_count);
	void (*set_blend)(const XsdkBlendState *state);
	void (*set_shaders)(const XsdkShader *vertex, const XsdkShader *pixel);
	void (*set_target)(uint32_t width, uint32_t height);
	void (*set_vertex_constants)(uint32_t first, const float *values, uint32_t count);
	void (*set_vertices)(uint32_t stream, uint32_t address, uint32_t size_bytes);
	void (*write_clock)(uint32_t address, bool after_work);
	NTSTATUS (*shader_load)(XsdkShader *shader, const uint32_t *container, uint32_t size_bytes);
	void (*shader_free)(XsdkShader *shader);
	// What xsdk's threads call as they end (its src/pthread_private.h).
	void (*thread_end)(void);
} AdkGpu;

#endif
