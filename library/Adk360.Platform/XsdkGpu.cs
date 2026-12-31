// Avalonia drawn on the GPU: Skia's Ganesh on vulkan4xenon (CONSOLE.md, "Ganesh on the console"), drawing each frame
// into the swapchain image the kit's native/xenon_display.c acquires (xenon_gpu_*), on the device that presents it. Pass it to
// UseXsdk (XsdkPlatform.cs): the compositor then draws through a GRContext instead of into the window's framebuffer.
//
// Avalonia.Skia makes a GPU context for its compositor only from its own kinds (OpenGL, Metal, its Vulkan platform),
// or from an ISkiaGpu, which is internal. Avalonia's Vulkan platform can't be used: it makes its own instance, device
// and swapchain through a loader, and its context interface has internal members. So this implements ISkiaGpu itself:
// it's compiled against a copy of Avalonia.Skia.dll with ISkiaGpu made public (msbuild/Adk360.targets), and runs
// against the real one, which Mono allows for an assembly that says IgnoresAccessChecksTo it.
//
// Frames: the compositor draws into a layer of its own (an offscreen GPU surface: the render target doesn't keep its
// contents, as a swapchain image doesn't), only where things changed, then draws the layer into the image. When the
// session ends, Skia flushes and submits, and the image is presented. vulkan4xenon replays its one queue in order, so
// the present needs no semaphore. Skia's GRContext is used on the render thread alone, under EnsureCurrent's lock.
//
// Built for Avalonia 12.2.1 and SkiaSharp 3.119, with XSDK_GPU defined.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Platform;
using Avalonia.Platform.Surfaces;
using Avalonia.Rendering;
using Avalonia.Skia;
using SkiaSharp;

namespace Adk360.Platform;

/// <summary>
/// The console's GPU, which Avalonia draws the app with: Skia draws each frame on the GPU into the screen's next image,
/// which is then presented. <see cref="XboxApp.Run{TApp}"/> opens it and gives it to the platform; an app reads it as
/// <see cref="XboxApp.Gpu"/>, for its frame timings, display counts and frame captures.
/// </summary>
/// <remarks>
/// The class is the kit's implementation of Avalonia's GPU interfaces; apps don't call those members.
/// </remarks>
public sealed unsafe class XsdkGpu : ISkiaGpu, IPlatformGraphics
{
    [DllImport("__Internal")] static extern int xenon_gpu_open(int full);
    [DllImport("__Internal")] static extern void xenon_gpu_size(out int width, out int height);
    [DllImport("__Internal")] static extern void xenon_gpu_handles(nint* handles);
    [DllImport("__Internal")] static extern nint xenon_gpu_proc(byte* name, nint instance, nint device);
    [DllImport("__Internal")] static extern int xenon_gpu_acquire(ulong* image);
    [DllImport("__Internal")] static extern int xenon_gpu_present(int index);
    [DllImport("__Internal")] static extern void xenon_gpu_wait_vblank();
    [DllImport("__Internal")] static extern void xenon_gpu_shader_counts(uint* counts);
    [DllImport("__Internal")] static extern void xenon_gpu_present_stats(uint* counts);
    [DllImport("__Internal")] static extern nint xenon_gpu_plane(nint memory, int width, int height, ulong* image);
    [DllImport("__Internal")] static extern void xenon_gpu_plane_free(nint plane);

    const int OpenedWithDisplay = 0, OpenedWithoutDisplay = 1;
    const uint VkApiVersion10 = 1u << 22;
    const uint VkFormatB8G8R8A8Unorm = 44;
    const uint VkImageTilingOptimal = 0;
    const uint VkImageLayoutUndefined = 0;
    const uint VkFormatR8Unorm = 9;
    const uint VkImageTilingLinear = 1;
    const uint VkImageLayoutPreinitialized = 8;
    // xenon_display.c, XENON_GPU_PLANE_USAGE: sampled, and the transfers.
    const uint PlaneUsage = 0x4 | 0x1 | 0x2;
    // COLOR_ATTACHMENT, and the transfer bits Skia wants on every image it wraps (check_image_info): the swapchain's
    // images are only drawn into, but a capture copies one out, which vulkan4xenon allows.
    const uint VkImageUsage = 0x10 | 0x1 | 0x2;
    const uint VkQueueFamilyIgnored = ~0u;

    /// <summary>
    /// Skia's budget for the textures and buffers it keeps on the GPU, in bytes; set it before
    /// <see cref="XboxApp.Run{TApp}"/>. What's drawn with stays whatever the budget; past it, the textures used
    /// longest ago are dropped and uploaded again when next drawn. <c>ADK360_GPU_CACHE_MB</c> in the environment (an
    /// <c>env:</c> line in app.txt) sets it in megabytes.
    /// </summary>
    public static long ResourceCacheBytes { get; set; } = 64L << 20;
    /// <summary>
    /// Textures and buffers Skia hasn't drawn with for this long are freed, checked every two seconds; 0 keeps them
    /// until the budget (<see cref="ResourceCacheBytes"/>) is passed. Set it before <see cref="XboxApp.Run{TApp}"/>.
    /// <c>ADK360_GPU_PURGE_MS</c> in the environment sets it. Ten seconds keeps what a page scrolls through and
    /// gives back what the pages left behind were drawn with.
    /// </summary>
    public static int PurgeUnusedAfterMs { get; set; } = 10000;
    const long PurgeEveryMs = 2000;
    long lastPurge = Stopwatch.GetTimestamp();

    readonly object gate = new();
    readonly Dictionary<ulong, SKSurface> surfaces = new();

    /// <summary>
    /// Skia's context on the GPU. It's used on the render thread only, while <see cref="EnsureCurrent"/> holds its lock.
    /// </summary>
    public GRContext GrContext { get; }
    /// <summary>
    /// Whether frames are shown: false where there's no display (Xenia), where frames are drawn but never shown.
    /// </summary>
    public bool HasDisplay { get; }
    /// <summary>
    /// The width frames are drawn at, in pixels: 1280, or 1920 when opened for 1080p on a 1080p widescreen output.
    /// </summary>
    public int Width { get; }
    /// <summary>
    /// The height frames are drawn at, in pixels: 720, or 1080 when opened for 1080p on a 1080p widescreen output.
    /// </summary>
    public int Height { get; }
    /// <summary>
    /// The last frame's wait for the screen's next image, in microseconds.
    /// </summary>
    public long AcquireUs { get; set; }
    /// <summary>
    /// The last frame's flush and submit by Skia, in microseconds, with its read back when <see cref="CaptureNext"/>
    /// asked for one.
    /// </summary>
    public long FlushUs { get; set; }
    /// <summary>
    /// The last frame's present, in microseconds.
    /// </summary>
    public long PresentUs { get; set; }
    /// <summary>
    /// Set to an array of <see cref="Width"/> * <see cref="Height"/> * 4 bytes to read the next frame back into it
    /// (B8G8R8A8 rows, tightly packed) before it's presented; cleared once read.
    /// </summary>
    public byte[] CaptureNext { get; set; }
    /// <summary>
    /// Set once a frame has been read back into <see cref="CaptureNext"/>'s array; the app clears it before the next
    /// capture.
    /// </summary>
    public bool CaptureDone { get; set; }

    XsdkGpu(int width, int height, bool hasDisplay)
    {
        Width = width;
        Height = height;
        HasDisplay = hasDisplay;
        nint* handles = stackalloc nint[4];
        xenon_gpu_handles(handles);
        var backend = new GRVkBackendContext
        {
            VkInstance = handles[0],
            VkPhysicalDevice = handles[1],
            VkDevice = handles[2],
            VkQueue = handles[3],
            GraphicsQueueIndex = 0,
            MaxAPIVersion = VkApiVersion10,
            GetProcedureAddress = Proc,
        };
        GrContext = GRContext.CreateVulkan(backend, new GRContextOptions { AvoidStencilBuffers = true })
            ?? throw new InvalidOperationException("GRContext.CreateVulkan failed");
        // Skia's default budget for cached textures and buffers is 256 MB, half the console's memory: covers and layers
        // past this are dropped and uploaded again when drawn.
        if (long.TryParse(Environment.GetEnvironmentVariable("ADK360_GPU_CACHE_MB"), out long megabytes) && megabytes > 0)
            ResourceCacheBytes = megabytes << 20;
        if (int.TryParse(Environment.GetEnvironmentVariable("ADK360_GPU_PURGE_MS"), out int purge) && purge >= 0)
            PurgeUnusedAfterMs = purge;
        GrContext.SetResourceCacheLimit(ResourceCacheBytes);
    }

    /// <summary>
    /// How many textures and buffers Skia keeps on the GPU now, and their bytes. It waits for the frame being drawn.
    /// </summary>
    public (int Count, long Bytes) ResourceCacheUsage()
    {
        lock (gate)
        {
            GrContext.GetResourceCacheUsage(out int count, out long bytes);
            return (count, bytes);
        }
    }

    // After a frame, on the render thread, under the lock: frees what Skia hasn't drawn with for PurgeUnusedAfterMs.
    void PurgeUnused()
    {
        if (PurgeUnusedAfterMs <= 0 || Stopwatch.GetElapsedTime(lastPurge).TotalMilliseconds < PurgeEveryMs)
            return;
        lastPurge = Stopwatch.GetTimestamp();
        GrContext.PurgeUnusedResources(PurgeUnusedAfterMs);
    }

    static nint Proc(string name, nint instance, nint device)
    {
        int length = name.Length;
        byte* ascii = stackalloc byte[length + 1];
        for (int i = 0; i < length; i++)
            ascii[i] = (byte)name[i];
        ascii[length] = 0;
        return xenon_gpu_proc(ascii, instance, device);
    }

    /// <summary>
    /// Opens the GPU and the display, and makes Skia's context on it. <see cref="XboxApp.Run{TApp}"/> calls it.
    /// </summary>
    /// <param name="full">Whether to draw at 1920x1080, shown 1:1, where the output is 1080p and widescreen. Otherwise,
    /// or on another output, frames are 1280x720, which the console scales to its output (<see cref="Width"/> and
    /// <see cref="Height"/> say which). Without a display (Xenia) frames are drawn at 1280x720 and never shown.</param>
    /// <returns>The GPU, or null when there's none.</returns>
    public static XsdkGpu Open(bool full = false)
    {
        int opened = xenon_gpu_open(full ? 1 : 0);
        Console.WriteLine($"xenon_gpu_open: {opened}");
        if (opened != OpenedWithDisplay && opened != OpenedWithoutDisplay)
            return null;
        xenon_gpu_size(out int width, out int height);
        Console.WriteLine($"xenon_gpu: drawing at {width}x{height}");
        return new XsdkGpu(width, height, opened == OpenedWithDisplay);
    }

    /// <summary>
    /// Waits for a vblank past the one the last call returned at. Called once a frame, it keeps frames at the display's
    /// pace, whether or not they drew anything.
    /// </summary>
    public void WaitForVblank() => xenon_gpu_wait_vblank();

    /// <summary>
    /// Shaders compiled since the start, and shaders read back from the shader cache (game:\shaders).
    /// </summary>
    public (uint Compiled, uint Read) ShaderCounts()
    {
        uint* counts = stackalloc uint[2];
        xenon_gpu_shader_counts(counts);
        return (counts[0], counts[1]);
    }

    /// <summary>
    /// The display's counts since the start: vblanks, frames flipped onto the screen, and vblanks that showed the last
    /// frame again.
    /// </summary>
    public (uint Vblanks, uint Flips, uint Missed) PresentStats()
    {
        var (vblanks, flips, missed, _, _) = DisplayStats();
        return (vblanks, flips, missed);
    }

    /// <summary>
    /// The display's counts since the start: vblanks, frames flipped onto the screen, vblanks that showed the last frame
    /// again, frames that showed XAM's surface in place of the app's (the Guide or one of XAM's dialogs over it), and
    /// frames XAM drew its UI in.
    /// </summary>
    public (uint Vblanks, uint Flips, uint Missed, uint SystemFrames, uint SystemDraws) DisplayStats()
    {
        uint* counts = stackalloc uint[5];
        xenon_gpu_present_stats(counts);
        return (counts[0], counts[1], counts[2], counts[3], counts[4]);
    }

    // IPlatformGraphics: one context, shared by every window (there's one).
    /// <summary>
    /// True: every window shares one context (there is one window).
    /// </summary>
    public bool UsesSharedContext => true;
    /// <summary>
    /// Returns this object, the one context.
    /// </summary>
    public IPlatformGraphicsContext CreateContext() => this;
    /// <summary>
    /// Returns this object, the one context.
    /// </summary>
    public IPlatformGraphicsContext GetSharedContext() => this;

    // IPlatformGraphicsContext
    /// <summary>
    /// False: the context is never lost.
    /// </summary>
    public bool IsLost => false;
    /// <summary>
    /// Takes the lock Skia's context is used under, until the returned object is disposed.
    /// </summary>
    public IDisposable EnsureCurrent()
    {
        System.Threading.Monitor.Enter(gate);
        return new Unlock(gate);
    }

    sealed class Unlock : IDisposable
    {
        object gate;
        public Unlock(object gate) => this.gate = gate;
        public void Dispose()
        {
            if (gate != null)
                System.Threading.Monitor.Exit(gate);
            gate = null;
        }
    }

    /// <inheritdoc/>
    public object TryGetFeature(Type featureType) => null;
    /// <summary>
    /// Does nothing: the GPU lives as long as the app.
    /// </summary>
    public void Dispose() { }

    readonly List<(SKImage Image, nint Plane)> dropped = new();

    /// <summary>
    /// A plane of one byte a sample in the GPU's memory (<see cref="GpuVideoFrame"/>) as a Skia image, drawn from where it
    /// is, nothing copied; null when it can't be. On the render thread, while the context is current, as in a custom draw
    /// operation's Render.
    /// </summary>
    /// <param name="memory">Its first byte, at a multiple of 4096.</param>
    /// <param name="width">Its width, a multiple of 256: its rows' bytes.</param>
    /// <param name="height">Its rows.</param>
    /// <param name="handle">For <see cref="DropPlane"/>, with the image.</param>
    public SKImage WrapPlane(nint memory, int width, int height, out nint handle)
    {
        ulong image;
        handle = xenon_gpu_plane(memory, width, height, &image);
        if (handle == 0)
            return null;
        var info = new GRVkImageInfo
        {
            Image = image,
            ImageTiling = VkImageTilingLinear,
            ImageLayout = VkImageLayoutPreinitialized,
            Format = VkFormatR8Unorm,
            ImageUsageFlags = PlaneUsage,
            SampleCount = 1,
            LevelCount = 1,
            CurrentQueueFamily = VkQueueFamilyIgnored,
        };
        using var texture = new GRBackendTexture(width, height, info);
        SKImage wrapped = SKImage.FromTexture(GrContext, texture, GRSurfaceOrigin.TopLeft, SKColorType.Gray8, SKAlphaType.Opaque);
        if (wrapped == null)
        {
            xenon_gpu_plane_free(handle);
            handle = 0;
        }
        return wrapped;
    }

    /// <summary>
    /// Gives a <see cref="WrapPlane"/> image back, from any thread: it's freed after the next frame, on the render thread.
    /// </summary>
    public void DropPlane(SKImage image, nint handle)
    {
        lock (dropped)
            dropped.Add((image, handle));
    }

    // After a frame's submit, on the render thread, under the lock: vulkan4xenon has replayed all that drew them.
    void FreeDropped()
    {
        lock (dropped)
        {
            foreach ((SKImage image, nint handle) in dropped)
            {
                image.Dispose();
                xenon_gpu_plane_free(handle);
            }
            dropped.Clear();
        }
    }

    // ISkiaGpu
    /// <summary>The GPU as Avalonia's graphics context: this object.</summary>
    public IPlatformGraphicsContext PlatformGraphicsContext => this;
    /// <summary>Always <c>true</c>: the screen can take a render target at any time.</summary>
    public bool IsReadyToCreateRenderTarget(IEnumerable<IPlatformRenderSurface> surfaces) => true;
    /// <summary>The render target Skia draws the window into, on the GPU; <c>null</c> for a surface that is not the window.</summary>
    public ISkiaGpuRenderTarget TryCreateRenderTarget(IEnumerable<IPlatformRenderSurface> surfaces)
    {
        foreach (IPlatformRenderSurface surface in surfaces)
            if (surface is XsdkWindowImpl window)
                return new RenderTarget(this, window);
        return null;
    }

    /// <summary>Always <c>null</c>, so Avalonia makes the surface itself.</summary>
    public ISkiaSurface TryCreateSurface(PixelSize size, ISkiaGpuRenderSession session) => null;
    /// <summary>Skia's GPU context, made current on this thread until the result is disposed.</summary>
    public IScopedResource<GRContext> TryGetGrContext() => new Scoped(GrContext, EnsureCurrent());

    sealed class Scoped : IScopedResource<GRContext>
    {
        readonly IDisposable current;
        public Scoped(GRContext value, IDisposable current)
        {
            Value = value;
            this.current = current;
        }

        public GRContext Value { get; }
        public void Dispose() => current.Dispose();
    }

    // The swapchain image as a Skia surface, made once for each image.
    SKSurface Surface(ulong image)
    {
        if (surfaces.TryGetValue(image, out SKSurface surface))
            return surface;
        var info = new GRVkImageInfo
        {
            Image = image,
            ImageTiling = VkImageTilingOptimal,
            ImageLayout = VkImageLayoutUndefined,
            Format = VkFormatB8G8R8A8Unorm,
            ImageUsageFlags = VkImageUsage,
            SampleCount = 1,
            LevelCount = 1,
            CurrentQueueFamily = VkQueueFamilyIgnored,
        };
        using var target = new GRBackendRenderTarget(Width, Height, info);
        surface = SKSurface.Create(GrContext, target, GRSurfaceOrigin.TopLeft, SKColorType.Bgra8888)
            ?? throw new InvalidOperationException("the swapchain image can't be wrapped as an SKSurface");
        surfaces[image] = surface;
        return surface;
    }

    sealed class RenderTarget : ISkiaGpuRenderTarget
    {
        readonly XsdkGpu gpu;
        readonly XsdkWindowImpl window;
        public RenderTarget(XsdkGpu gpu, XsdkWindowImpl window)
        {
            this.gpu = gpu;
            this.window = window;
        }

        public void Dispose() { }

        public ISkiaGpuRenderSession BeginRenderingSession(IRenderTarget.RenderTargetSceneInfo sceneInfo)
        {
            IDisposable current = gpu.EnsureCurrent();
            try
            {
                long start = Stopwatch.GetTimestamp();
                ulong image;
                int index = xenon_gpu_acquire(&image);
                if (index < 0)
                    throw new InvalidOperationException($"xenon_gpu_acquire returned {index}");
                gpu.AcquireUs = (long)Stopwatch.GetElapsedTime(start).TotalMicroseconds;
                return new Session(gpu, window, gpu.Surface(image), index, current);
            }
            catch
            {
                current.Dispose();
                throw;
            }
        }
    }

    sealed class Session : ISkiaGpuRenderSession
    {
        readonly XsdkGpu gpu;
        readonly XsdkWindowImpl window;
        readonly int index;
        readonly IDisposable current;
        public Session(XsdkGpu gpu, XsdkWindowImpl window, SKSurface surface, int index, IDisposable current)
        {
            this.gpu = gpu;
            this.window = window;
            SkSurface = surface;
            this.index = index;
            this.current = current;
        }

        public GRContext GrContext => gpu.GrContext;
        public SKSurface SkSurface { get; }
        public double ScaleFactor => window.RenderScaling;
        public GRSurfaceOrigin SurfaceOrigin => GRSurfaceOrigin.TopLeft;

        public void Dispose()
        {
            try
            {
                long start = Stopwatch.GetTimestamp();
                SkSurface.Flush(true, false);
                if (gpu.CaptureNext is byte[] pixels)
                {
                    gpu.CaptureNext = null;
                    var info = new SKImageInfo(gpu.Width, gpu.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
                    fixed (byte* p = pixels)
                    {
                        if (SkSurface.ReadPixels(info, (nint)p, gpu.Width * 4, 0, 0))
                            gpu.CaptureDone = true;
                    }
                }
                long flushed = Stopwatch.GetTimestamp();
                gpu.FlushUs = (long)Stopwatch.GetElapsedTime(start, flushed).TotalMicroseconds;
                int presented = xenon_gpu_present(index);
                gpu.PresentUs = (long)Stopwatch.GetElapsedTime(flushed).TotalMicroseconds;
                if (presented != 0)
                    throw new InvalidOperationException($"xenon_gpu_present returned {presented}");
                window.FrameDone();
                gpu.FreeDropped();
                gpu.PurgeUnused();
            }
            finally
            {
                current.Dispose();
            }
        }
    }

    [DllImport("__Internal")] static extern int xenon_gpu_reset_display(out int width, out int height);

    /// <summary>
    /// Sets the console's output to the mode its settings and any mode override give now, while the app runs: after the
    /// app has changed the resolution setting or set an override, as a dashboard does. The Guide follows the new mode.
    /// The screen is black for a moment; frames go on at the size they're drawn at (<see cref="Width"/> by
    /// <see cref="Height"/>), which the console scales to the new output.
    /// </summary>
    /// <remarks>
    /// Call it on the UI thread or any other but the render thread: it waits for the frame being drawn, then changes
    /// the output between frames. It takes up to a second or so.
    /// </remarks>
    /// <returns>What happened; <see cref="DisplayReset.Unavailable"/> leaves the output as it was, so a restart is
    /// needed to show the new mode.</returns>
    public DisplayReset ResetDisplay()
    {
        int status, width, height;
        lock (gate)
            status = xenon_gpu_reset_display(out width, out height);
        Console.WriteLine($"xenon_gpu_reset_display: {status:X8}, the output's front buffer {width}x{height}");
        return status switch
        {
            0 => DisplayReset.Changed,
            StatusInvalidDeviceState when width != Width || height != Height => DisplayReset.ChangedSizeKept,
            StatusNotSupported => DisplayReset.Refused,
            _ => DisplayReset.Unavailable,
        };
    }

    const int StatusInvalidDeviceState = unchecked((int)0xC0000184), StatusNotSupported = unchecked((int)0xC00000BB);
}

/// <summary>What <see cref="XsdkGpu.ResetDisplay"/> did.</summary>
public enum DisplayReset
{
    /// <summary>The output is in the new mode, and frames are drawn at its size.</summary>
    Changed,
    /// <summary>
    /// The output is in the new mode, but it would take frames of another size (it moved on or off 1080p with
    /// <see cref="XboxApp.Native1080p"/>): frames stay at their size, scaled to it, until the app starts again.
    /// </summary>
    ChangedSizeKept,
    /// <summary>The console refused the mode: the output kept the mode it had.</summary>
    Refused,
    /// <summary>
    /// Nothing changed: there's no display (Xenia), the first frame hasn't been shown yet, or the output is a size the
    /// kit scales to itself (a monitor's).
    /// </summary>
    Unavailable,
}
