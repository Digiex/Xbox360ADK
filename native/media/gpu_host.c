// xsdk's GPU functions that the H.264 decoder calls (FFmpeg-xenon's xsdk/gpu), sent to the host's xsdk (adk_gpu.h). Defined
// here, so that the DLL's own xsdk's, for a GPU layer that isn't open, aren't linked: a call to one that isn't here brings
// that object in, and the link stops at the names defined twice.
#include "gpu_video.h"

#include <stddef.h>

#include "adk_gpu.h"

// xsdk's src/pthread_private.h.
void xsdk_gpu_thread_end(void);

static const AdkGpu *host;

bool adk_gpu_set(const void *table)
{
	const AdkGpu *const gpu = table;
	if (!gpu || gpu->version != ADK_GPU_VERSION || gpu->size_bytes != sizeof(AdkGpu) ||
		gpu->shader_bytes != sizeof(XsdkShader) || gpu->blend_bytes != sizeof(XsdkBlend) ||
		gpu->blend_state_bytes != sizeof(XsdkBlendState))
		return false;
	__atomic_store_n(&host, gpu, __ATOMIC_RELEASE);
	return true;
}

bool adk_gpu_ready(void)
{
	return __atomic_load_n(&host, __ATOMIC_ACQUIRE) != NULL;
}

void adk_gpu_lock(void *opaque)
{
	host->lock(opaque);
}

void adk_gpu_unlock(void *opaque)
{
	host->unlock(opaque);
}

uint32_t xsdk_gpu_address(volatile const uint32_t *memory)
{
	return host->address(memory);
}

volatile uint32_t *xsdk_gpu_alloc(uint32_t size_bytes)
{
	return host->alloc(size_bytes);
}

void xsdk_gpu_free(volatile uint32_t *memory)
{
	host->free(memory);
}

void xsdk_gpu_blend_state(XsdkBlendState *state, const XsdkBlend *setting)
{
	host->blend_state(state, setting);
}

uint64_t xsdk_gpu_clock_value(volatile const uint32_t *words)
{
	return host->clock_value(words);
}

void xsdk_gpu_draw(uint32_t primitive_type, uint32_t vertex_count)
{
	host->draw(primitive_type, vertex_count);
}

uint32_t xsdk_gpu_fence(void)
{
	return host->fence();
}

bool xsdk_gpu_fence_done(uint32_t fence)
{
	return host->fence_done(fence);
}

void xsdk_gpu_invalidate(uint32_t address, uint32_t size_bytes)
{
	host->invalidate(address, size_bytes);
}

volatile uint32_t *xsdk_gpu_reserve(uint32_t dword_count)
{
	return host->reserve(dword_count);
}

void xsdk_gpu_set_blend(const XsdkBlendState *state)
{
	host->set_blend(state);
}

void xsdk_gpu_set_shaders(const XsdkShader *vertex, const XsdkShader *pixel)
{
	host->set_shaders(vertex, pixel);
}

void xsdk_gpu_set_target(uint32_t width, uint32_t height)
{
	host->set_target(width, height);
}

void xsdk_gpu_set_vertex_constants(uint32_t first, const float *values, uint32_t count)
{
	host->set_vertex_constants(first, values, count);
}

void xsdk_gpu_set_vertices(uint32_t stream, uint32_t address, uint32_t size_bytes)
{
	host->set_vertices(stream, address, size_bytes);
}

void xsdk_gpu_write_clock(uint32_t address, bool after_work)
{
	host->write_clock(address, after_work);
}

NTSTATUS xsdk_shader_load(XsdkShader *shader, const uint32_t *container, uint32_t size_bytes)
{
	return host->shader_load(shader, container, size_bytes);
}

void xsdk_shader_free(XsdkShader *shader)
{
	host->shader_free(shader);
}

// Every thread of the DLL's comes here, with a host or without.
void xsdk_gpu_thread_end(void)
{
	if (adk_gpu_ready())
		host->thread_end();
}
