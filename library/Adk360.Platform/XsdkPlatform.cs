// An Avalonia platform of xsdk's own, for one full-screen window drawn by Skia on the CPU. It replaces the headless
// platform, which hands every render a new framebuffer: Avalonia's compositor then draws the window into a layer of its
// own and copies the whole layer over the new framebuffer each frame (a 1280x720 SrcOver of 42 ms on the console).
//
// Here the window keeps one framebuffer for its life, and its render target says so (RetainsFrameContents and
// PreviousFrameIsRetained). The compositor then draws straight into it, and only the parts that changed since the last
// frame. The framebuffer is native memory at a fixed address, which the caller presents as it is.
//
// Rendering happens only when the caller asks (XsdkPlatform.Render), on its own thread, so a frame is: run the
// dispatcher's jobs (layout, animation, input), Render, present Framebuffer. Animations take their time from the render
// timer's stopwatch, so they move at their own speed however fast frames come.
//
// Built for Avalonia 12.2.1 against its public interfaces, several of them marked [PrivateApi] or [Unstable].
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Platform;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Input.Raw;
using Avalonia.Platform;
using Avalonia.Platform.Surfaces;
using Avalonia.Rendering;
using Avalonia.Rendering.Composition;
using Avalonia.Threading;

namespace Adk360.Platform;

/// <summary>
/// The Avalonia platform the kit runs apps on: one full-screen window (<see cref="XsdkWindowImpl"/>), drawn by Skia on
/// the GPU (<see cref="XsdkGpu"/>) or on the CPU, and rendered only when the caller asks. <see cref="XboxApp.Run{TApp}"/>
/// sets it up and runs its frames; an app uses it directly only with a frame loop of its own.
/// </summary>
public static class XsdkPlatform
{
    // Renders only when Render calls it: no thread, no dispatcher timer.
    sealed class ManualRenderTimer : IRenderTimer
    {
        readonly Stopwatch clock = Stopwatch.StartNew();
        public Action<TimeSpan> Tick { get; set; }
        public bool RunsInBackground => false;
        public void Fire() => Tick?.Invoke(clock.Elapsed);
    }

    sealed class WindowingPlatform : IWindowingPlatform
    {
        public IWindowImpl CreateWindow() => Window ??= new XsdkWindowImpl(width, height, pixelWidth, pixelHeight);
        public ITopLevelImpl CreateEmbeddableTopLevel() => throw new PlatformNotSupportedException();
        public IWindowImpl CreateEmbeddableWindow() => throw new PlatformNotSupportedException();
        public ITrayIconImpl CreateTrayIcon() => null;
        public void GetWindowsZOrder(ReadOnlySpan<IWindowImpl> windows, Span<long> zOrder) => zOrder.Clear();
    }

    static int width, height, pixelWidth, pixelHeight;
    static IPlatformGraphics graphics;
    static readonly ManualRenderTimer timer = new();
    internal static Compositor Compositor { get; private set; }

    /// <summary>
    /// The one window: the first one the app creates. Windows made later are this one too.
    /// </summary>
    public static XsdkWindowImpl Window { get; private set; }

    /// <summary>
    /// Makes the app run on this platform. <see cref="XboxApp.Run{TApp}"/> calls it.
    /// </summary>
    /// <param name="builder">The app's builder.</param>
    /// <param name="screenWidth">The layout's width, in Avalonia's units.</param>
    /// <param name="screenHeight">The layout's height, in Avalonia's units.</param>
    /// <param name="gpu">The GPU to draw with (<see cref="XsdkGpu"/>), or null to draw on the CPU into the window's
    /// framebuffer. A GPU drawing at more pixels than the layout (1920x1080 for 1280x720) makes the render scaling the
    /// ratio, so the same layout draws at the display's own resolution.</param>
    /// <returns><paramref name="builder"/>.</returns>
    public static AppBuilder UseXsdk(this AppBuilder builder, int screenWidth, int screenHeight, IPlatformGraphics gpu = null)
    {
        width = screenWidth;
        height = screenHeight;
        (pixelWidth, pixelHeight) = gpu is XsdkGpu xsdkGpu ? (xsdkGpu.Width, xsdkGpu.Height) : (screenWidth, screenHeight);
        graphics = gpu;
        return builder.UseStandardRuntimePlatformSubsystem().UseWindowingSubsystem(Initialize, "Xsdk");
    }

    // The UI thread's dispatcher, which XboxApp.Run pumps once a frame (XsdkDispatcher.cs).
    internal static XsdkDispatcher UIDispatcher { get; private set; }

    /// <summary>
    /// Runs a frame's jobs on the UI thread: due timers and posted jobs (input, layout, animation, the app's own). An app
    /// with a frame loop of its own calls this in place of <c>Dispatcher.UIThread.RunJobs</c>, which alone never runs a
    /// timer that's due.
    /// </summary>
    public static void RunJobs()
    {
        UIDispatcher?.Pump();
        Dispatcher.UIThread.RunJobs();
    }

    static void Initialize()
    {
        UIDispatcher = new XsdkDispatcher();
        Dispatcher.InitializeUIThreadDispatcher(UIDispatcher);
        AvaloniaLocator.CurrentMutable
            .Bind<ICursorFactory>().ToConstant(new CursorFactory())
            .Bind<IPlatformSettings>().ToSingleton<DefaultPlatformSettings>()
            .Bind<IPlatformIconLoader>().ToConstant(new IconLoader())
            .Bind<IKeyboardDevice>().ToConstant(new KeyboardDevice())
            .Bind<IRenderLoop>().ToConstant(RenderLoop.FromTimer(timer))
            .Bind<IWindowingPlatform>().ToConstant(new WindowingPlatform())
            .Bind<PlatformHotkeyConfiguration>().ToSingleton<PlatformHotkeyConfiguration>()
            .Bind<KeyGestureFormatInfo>().ToConstant(new KeyGestureFormatInfo(new Dictionary<Key, string>()));
        Compositor = new Compositor(graphics);
    }

    /// <summary>
    /// Renders what changed since the last frame, on the calling thread: into the window's framebuffer, or with a GPU,
    /// into the screen's next image, which it then presents.
    /// </summary>
    public static void Render() => timer.Fire();

    /// <summary>
    /// Renders on a thread of its own, one frame at a time, as Avalonia's desktop platforms do: <see cref="Begin"/>
    /// starts a render there and returns, <see cref="End"/> waits for it. The caller runs the dispatcher's jobs for the
    /// next frame meanwhile: layout, animations and the next commit, which the compositor queues for the render after.
    /// <see cref="XboxApp.Run{TApp}"/> runs its frames on one.
    /// </summary>
    // The server compositor renders under its own lock, so the few synchronous renders Avalonia makes on the UI thread
    // (a window shown or closed) can't overlap one here.
    public sealed class RenderThread
    {
        readonly Thread thread;
        // Events, not SemaphoreSlims: a SemaphoreSlim spins (Thread.Yield, a kernel call) before it blocks.
        readonly AutoResetEvent go = new(false), done = new(false);
        readonly Stopwatch part = new();
        readonly int hardwareThread;
        Action<long> after;
        Exception failure;

        [DllImport("__Internal")] static extern int xenon_thread_move(int hardwareThread);

        /// <summary>
        /// Starts the render thread.
        /// </summary>
        /// <param name="hardwareThread">The hardware thread (0-5) to render on, or -1 to stay on the creator's. The
        /// kernel never moves a thread, and a new one starts on its creator's: on the same hardware thread the render
        /// thread takes turns with the UI thread, and the two don't overlap at all.</param>
        public RenderThread(int hardwareThread = -1)
        {
            this.hardwareThread = hardwareThread;
            thread = new Thread(Loop) { IsBackground = true, Name = "Avalonia render" };
            thread.Start();
        }

        // The batch the UI thread committed last, until the render thread takes it (Avalonia keeps it private). An
        // UnsafeAccessor, not FieldInfo.GetValue: that checked the field's declaring type by its name each call, a new
        // string each frame, and took a quarter of the UI thread on a shelf's first scroll.
        [System.Runtime.CompilerServices.UnsafeAccessor(System.Runtime.CompilerServices.UnsafeAccessorKind.Field, Name = "_pendingBatch")]
        static extern ref Avalonia.Rendering.Composition.Transport.CompositionBatch PendingBatch(Compositor compositor);

        /// <summary>
        /// Starts a render on the render thread. Returns once the render has taken the batch the UI thread committed
        /// last, so the next frame's jobs can commit the next one.
        /// </summary>
        /// <param name="after">Runs on the render thread once the render is done, given the render's time in
        /// microseconds (<see cref="XboxApp.Run{TApp}"/> waits for the vblank there).</param>
        // Avalonia's MediaContext commits nothing more while a batch waits, and hears it was taken through a job it
        // posts. Without the wait, jobs shorter than the render's start ran before that job came, committed nothing,
        // and every other render had nothing new to draw.
        public void Begin(Action<long> after)
        {
            this.after = after;
            go.Set();
            if (PendingBatch(Compositor) is Avalonia.Rendering.Composition.Transport.CompositionBatch batch)
                batch.Processed.Wait(1000);
        }

        bool finished;
        int tracedRenders;

        /// <summary>
        /// Waits for the render <see cref="Begin"/> started to finish, for a caller that wants the render done before
        /// it goes on. <see cref="End"/> must still be called, and then returns at once.
        /// </summary>
        public void Finish()
        {
            if (!finished)
                done.WaitOne();
            finished = true;
        }

        /// <summary>
        /// Waits for the render <see cref="Begin"/> started, and its <c>after</c>.
        /// </summary>
        /// <exception cref="InvalidOperationException">The render or <c>after</c> threw; the exception holds what they
        /// threw.</exception>
        public void End()
        {
            if (!finished)
                done.WaitOne();
            finished = false;
            if (failure is Exception e)
            {
                failure = null;
                throw new InvalidOperationException("render thread failed", e);
            }
        }

        void Loop()
        {
            if (hardwareThread >= 0 && xenon_thread_move(hardwareThread) is int status && status != 0)
                Console.WriteLine($"render thread: xenon_thread_move({hardwareThread}) failed: 0x{status:X8}");
            for (;;)
            {
                go.WaitOne();
                try
                {
                    part.Restart();
                    bool traced = XboxApp.StartTrace && tracedRenders < 2;
                    if (traced)
                        XboxApp.Mark($"render {tracedRenders + 1} begun");
                    timer.Fire();
                    if (traced)
                        XboxApp.Mark($"render {++tracedRenders} drawn");
                    after?.Invoke(part.Elapsed.Ticks / 10);
                    if (traced)
                        XboxApp.Mark($"render {tracedRenders} past its vblank");
                }
                catch (Exception e)
                {
                    failure = e;
                }
                done.Set();
            }
        }
    }

    sealed class CursorFactory : ICursorFactory
    {
        sealed class Cursor : ICursorImpl
        {
            public void Dispose() { }
        }

        public ICursorImpl GetCursor(StandardCursorType cursorType) => new Cursor();
        public ICursorImpl CreateCursor(Avalonia.Media.Imaging.Bitmap cursor, PixelPoint hotSpot) => new Cursor();
    }

    sealed class IconLoader : IPlatformIconLoader
    {
        sealed class Icon : IWindowIconImpl
        {
            public void Save(System.IO.Stream outputStream) { }
        }

        public IWindowIconImpl LoadIcon(string fileName) => new Icon();
        public IWindowIconImpl LoadIcon(System.IO.Stream stream) => new Icon();
        public IWindowIconImpl LoadIcon(IBitmapImpl bitmap) => new Icon();
    }
}

/// <summary>
/// The platform's one window, full screen: the kit's implementation of Avalonia's window interface. Apps don't normally
/// use it directly: <see cref="XboxApp.Run{TApp}"/> makes it, and <see cref="XsdkPlatform.Window"/> is it.
/// </summary>
/// <remarks>
/// Drawn on the CPU, the window keeps one framebuffer for its life, and the compositor draws into it only the parts
/// that changed since the last frame. Drawn on the GPU (<see cref="XsdkGpu"/>), the framebuffer isn't used.
/// </remarks>
public sealed class XsdkWindowImpl : IWindowImpl, IFramebufferPlatformSurface
{
    // The framebuffer as Skia sees it on each render. Disposing it ends the render: the frame is complete.
    sealed class Locked : ILockedFramebuffer
    {
        readonly XsdkWindowImpl owner;
        public Locked(XsdkWindowImpl owner) => this.owner = owner;
        public nint Address => owner.Framebuffer;
        public PixelSize Size => owner.PixelSize;
        public int RowBytes => owner.RowBytes;
        public Vector Dpi => new(96 * owner.RenderScaling, 96 * owner.RenderScaling);
        public PixelFormat Format => PixelFormat.Bgra8888;
        public AlphaFormat AlphaFormat => AlphaFormat.Premul;
        public void Dispose() => owner.Frames++;
    }

    readonly Stopwatch clock = Stopwatch.StartNew();
    readonly IKeyboardDevice keyboard;
    readonly Screens screens;

    // The TV, as the one screen.
    sealed class Screens : ScreensBase<int, PlatformScreen>
    {
        sealed class Tv : PlatformScreen
        {
            public Tv(PixelSize size, double scaling) : base(new PlatformHandle(1, "XSDK"))
            {
                Scaling = scaling;
                Bounds = WorkingArea = new PixelRect(size);
                IsPrimary = true;
            }
        }

        readonly PixelSize size;
        readonly double scaling;
        public Screens(PixelSize size, double scaling) => (this.size, this.scaling) = (size, scaling);
        protected override IReadOnlyList<int> GetAllScreenKeys() => new[] { 1 };
        protected override PlatformScreen CreateScreenFromKey(int key) => new Tv(size, scaling);
    }

    // Bgra8888, premultiplied, 128-byte aligned rows (a Xenon cache line). Made when first drawn into: drawing on the
    // GPU (XsdkGpu.cs) never uses it, and at 1080p it's 8 MB of the console's 512.
    nint framebuffer;
    /// <summary>
    /// The address of the window's framebuffer in native memory, fixed for the window's life: Bgra8888, premultiplied,
    /// <see cref="RowBytes"/> from one row to the next. Made when first read; drawing on the GPU never uses it.
    /// </summary>
    public unsafe nint Framebuffer
    {
        get
        {
            if (framebuffer == 0)
            {
                nint made = (nint)NativeMemory.AlignedAlloc((nuint)(RowBytes * PixelSize.Height), 128);
                new Span<byte>((void*)made, RowBytes * PixelSize.Height).Clear();
                framebuffer = made;
            }
            return framebuffer;
        }
    }
    /// <summary>
    /// The framebuffer's size in pixels: the size drawn at, the same as the layout's or larger.
    /// </summary>
    public PixelSize PixelSize { get; }
    /// <summary>
    /// The bytes from one row of the framebuffer to the next: a multiple of 128.
    /// </summary>
    public int RowBytes { get; }
    /// <summary>
    /// How many renders have completed: frames that drew something.
    /// </summary>
    public int Frames { get; private set; }
    // A render drawn on the GPU completed (XsdkGpu.cs).
    internal void FrameDone() => Frames++;

    // width and height: the layout's size; pixelWidth and pixelHeight: the framebuffer's, the same or larger.
    internal unsafe XsdkWindowImpl(int width, int height, int pixelWidth, int pixelHeight)
    {
        ClientSize = new Size(width, height);
        RenderScaling = DesktopScaling = (double)pixelWidth / width;
        (width, height) = (pixelWidth, pixelHeight);
        PixelSize = new PixelSize(width, height);
        RowBytes = (width * 4 + 127) & ~127;
        Surfaces = new IPlatformRenderSurface[] { this };
        keyboard = AvaloniaLocator.Current.GetRequiredService<IKeyboardDevice>();
        MouseDevice = new MouseDevice();
        screens = new Screens(PixelSize, RenderScaling);
    }

    /// <summary>
    /// Makes the render target for drawing on the CPU: the window's <see cref="Framebuffer"/>, which keeps the last
    /// frame, so only what changed is drawn.
    /// </summary>
    public IFramebufferRenderTarget CreateFramebufferRenderTarget() => new FuncFramebufferRenderTarget(
        (IRenderTarget.RenderTargetSceneInfo _, out FramebufferLockProperties properties) =>
        {
            // After the first render the buffer holds the last frame, so only what changed is drawn.
            properties = new FramebufferLockProperties(PreviousFrameIsRetained: Frames > 0);
            return new Locked(this);
        },
        retainsFrameContents: true);

    /// <summary>
    /// Sends the window a key press, as from the app's own controller code.
    /// </summary>
    /// <param name="key">The key pressed.</param>
    public void KeyPress(Key key) =>
        Input?.Invoke(new RawKeyEventArgs(keyboard, (ulong)clock.ElapsedMilliseconds, InputRoot, RawKeyEventType.KeyDown, key, RawInputModifiers.None, PhysicalKey.None, null));

    /// <summary>
    /// Sends the window a key release, as from the app's own controller code.
    /// </summary>
    /// <param name="key">The key let go.</param>
    public void KeyRelease(Key key) =>
        Input?.Invoke(new RawKeyEventArgs(keyboard, (ulong)clock.ElapsedMilliseconds, InputRoot, RawKeyEventType.KeyUp, key, RawInputModifiers.None, PhysicalKey.None, null));

    // A key and its text from a keyboard (Keystrokes.cs); whether something in the window handled it.
    internal bool SendKey(RawKeyEventType type, Key key, RawInputModifiers modifiers, PhysicalKey physical, string symbol) =>
        Send(new RawKeyEventArgs(keyboard, (ulong)clock.ElapsedMilliseconds, InputRoot, type, key, modifiers, physical, symbol));

    internal bool SendText(string text) =>
        Send(new RawTextInputEventArgs(keyboard, (ulong)clock.ElapsedMilliseconds, InputRoot, text));

    // The clock the window's input events are timed by.
    internal ulong InputTime => (ulong)clock.ElapsedMilliseconds;

    bool Send(RawInputEventArgs e)
    {
        Input?.Invoke(e);
        return e.Handled;
    }

    /// <summary>
    /// The window's size in Avalonia's units: the layout's size given to <see cref="XsdkPlatform.UseXsdk"/>. It's fixed:
    /// <see cref="Resize"/> and the scaling never change it.
    /// </summary>
    public Size ClientSize { get; }
    /// <inheritdoc/>
    public Size? FrameSize => null;
    /// <inheritdoc/>
    public double RenderScaling { get; }
    /// <inheritdoc/>
    public double DesktopScaling { get; }
    /// <inheritdoc/>
    public IPlatformRenderSurface[] Surfaces { get; }
    /// <inheritdoc/>
    public Action<RawInputEventArgs> Input { get; set; }
    /// <inheritdoc/>
    public Action<ITopLevelImpl.PaintOptions?> Paint { get; set; }
    /// <inheritdoc/>
    public Action<Size, WindowResizeReason> Resized { get; set; }
    /// <inheritdoc/>
    public Action<double> ScalingChanged { get; set; }
    /// <inheritdoc/>
    public Action<WindowTransparencyLevel> TransparencyLevelChanged { get; set; }
    /// <inheritdoc/>
    public Compositor Compositor => XsdkPlatform.Compositor;
    /// <summary>
    /// The window's input root, as Avalonia set it (<see cref="SetInputRoot"/>).
    /// </summary>
    public IInputRoot InputRoot { get; private set; }
    /// <summary>
    /// The window's mouse, which a USB mouse's events come from (<see cref="Adk360.Input.MouseInput"/>).
    /// </summary>
    public IMouseDevice MouseDevice { get; }
    /// <inheritdoc/>
    public Action Closed { get; set; }
    /// <inheritdoc/>
    public Action LostFocus { get; set; }
    /// <inheritdoc/>
    public WindowTransparencyLevel TransparencyLevel => WindowTransparencyLevel.None;
    /// <inheritdoc/>
    public AcrylicPlatformCompensationLevels AcrylicCompensationLevels => new(1, 1, 1);
    /// <inheritdoc/>
    public PixelPoint Position => default;
    /// <inheritdoc/>
    public Action<PixelPoint> PositionChanged { get; set; }
    /// <inheritdoc/>
    public Action Deactivated { get; set; }
    /// <inheritdoc/>
    public Action Activated { get; set; }
    /// <inheritdoc/>
    public IPlatformHandle Handle { get; } = new PlatformHandle(IntPtr.Zero, "XSDK");
    /// <inheritdoc/>
    public Size MaxAutoSizeHint => ClientSize;
    /// <inheritdoc/>
    public WindowState WindowState { get; set; } = WindowState.FullScreen;
    /// <inheritdoc/>
    public bool WindowStateGetterIsUsable => true;
    /// <inheritdoc/>
    public Action<WindowState> WindowStateChanged { get; set; }
    /// <inheritdoc/>
    public Func<WindowCloseReason, bool> Closing { get; set; }
    /// <inheritdoc/>
    public Action GotInputWhenDisabled { get; set; }
    /// <inheritdoc/>
    public bool IsClientAreaExtendedToDecorations => false;
    /// <inheritdoc/>
    public Action<bool> ExtendClientAreaToDecorationsChanged { get; set; }
    /// <inheritdoc/>
    public bool NeedsManagedDecorations => false;
    /// <inheritdoc/>
    public PlatformRequestedDrawnDecoration RequestedDrawnDecorations => default;
    /// <inheritdoc/>
    public Thickness ExtendedMargins => default;
    /// <inheritdoc/>
    public Thickness OffScreenMargin => default;

    /// <inheritdoc/>
    public void SetInputRoot(IInputRoot inputRoot) => InputRoot = inputRoot;
    /// <inheritdoc/>
    public Point PointToClient(PixelPoint point) => point.ToPoint(1);
    /// <inheritdoc/>
    public PixelPoint PointToScreen(Point point) => PixelPoint.FromPoint(point, 1);
    /// <inheritdoc/>
    public void SetCursor(ICursorImpl cursor) { }
    /// <summary>
    /// Returns null: popups are drawn in the window's overlay layer.
    /// </summary>
    public IPopupImpl CreatePopup() => null;
    /// <inheritdoc/>
    public void SetTransparencyLevelHint(IReadOnlyList<WindowTransparencyLevel> transparencyLevels) { }
    /// <inheritdoc/>
    public void SetFrameThemeVariant(PlatformThemeVariant? themeVariant) { }
    /// <inheritdoc/>
    public object TryGetFeature(Type featureType) =>
        featureType == typeof(IScreenImpl) ? screens : featureType == typeof(IClipboard) ? clipboard : null;
    readonly AppClipboard clipboard = new();

    /// <inheritdoc/>
    public void Show(bool activate, bool isDialog)
    {
        if (activate)
            Dispatcher.UIThread.Post(() => Activated?.Invoke(), DispatcherPriority.Input);
    }

    /// <inheritdoc/>
    public void Hide() { }
    /// <inheritdoc/>
    public void Activate() => Dispatcher.UIThread.Post(() => Activated?.Invoke(), DispatcherPriority.Input);
    /// <inheritdoc/>
    public void SetTopmost(bool value) { }
    /// <inheritdoc/>
    public void Resize(Size clientSize, WindowResizeReason reason) { }
    /// <inheritdoc/>
    public void Move(PixelPoint point) { }
    /// <inheritdoc/>
    public void SetMinMaxSize(Size minSize, Size maxSize) { }
    /// <inheritdoc/>
    public void SetTitle(string title) { }
    /// <inheritdoc/>
    public void SetParent(IWindowImpl parent) { }
    /// <inheritdoc/>
    public void SetEnabled(bool enable) { }
    /// <summary>
    /// Does nothing: the window is full screen, without decorations.
    /// </summary>
    public void SetSystemDecorations(bool enabled) { }
    /// <inheritdoc/>
    public void SetWindowDecorations(WindowDecorations enabled) { }
    /// <inheritdoc/>
    public void SetIcon(IWindowIconImpl icon) { }
    /// <inheritdoc/>
    public void ShowTaskbarIcon(bool value) { }
    /// <inheritdoc/>
    public void CanResize(bool value) { }
    /// <inheritdoc/>
    public void SetCanMinimize(bool value) { }
    /// <inheritdoc/>
    public void SetCanMaximize(bool value) { }
    /// <inheritdoc/>
    public void BeginMoveDrag(PointerPressedEventArgs e) { }
    /// <inheritdoc/>
    public void BeginResizeDrag(WindowEdge edge, PointerPressedEventArgs e) { }
    /// <inheritdoc/>
    public void SetExtendClientAreaToDecorationsHint(bool extendIntoClientAreaHint) { }
    /// <inheritdoc/>
    public void SetExtendClientAreaTitleBarHeightHint(double titleBarHeight) { }
    /// <summary>
    /// Does nothing: the window has no shadow.
    /// </summary>
    public void SetWindowManagerAddShadowHint(bool enabled) { }
    /// <summary>
    /// Does nothing: the one window always has the focus.
    /// </summary>
    public void TakeFocus() { }
    /// <summary>
    /// Does nothing: there is no pointer to hit-test.
    /// </summary>
    public void SetHitTestVisible(bool isHitTestVisible) { }

    /// <inheritdoc/>
    public unsafe void Dispose()
    {
        Closed?.Invoke();
        if (framebuffer != 0)
            NativeMemory.AlignedFree((void*)framebuffer);
        framebuffer = 0;
    }
}
