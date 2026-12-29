// Runs an Avalonia app full screen on the console: Skia draws on the GPU (XsdkGpu.cs) into the screen's swapchain, one
// window, and the controllers' input as GamePad's routed events (GamePad.cs). An app's Main is:
//
//     public static int Main(string[] args) => XboxApp.Run<App>(() => new MainView());
//
// A frame, once a vblank: the four controllers' states, and the remote's and the keyboards' keys, turned into events
// (GamePadInputs: any of them drives the app unless GamePadUserIndex picks one), the dispatcher's jobs (input, layout, animation),
// then the render, on a thread of its own on another hardware thread, while the next frame's jobs run (as Avalonia's
// desktop platforms do: XsdkPlatform.RenderThread). A frame where nothing changed draws and presents nothing, but a
// still screen presents once a second: XAM takes a title with no frame for 5 s as hung when the console is turned off.
//
// The splash screen stays up until the first frame, or longer while the app holds it (SplashScreen.cs).
//
// The app ends when it calls XboxApp.Exit, or when a controller's BACK and START are held together for a second
// (ExitChord: off with ExitOnBackAndStart = false); Run then returns its exit code to the host, which goes back to the
// dashboard.
//
// An exception the app's code throws on the UI thread goes to Dispatcher.UIThread.UnhandledException, whether it was
// thrown in a dispatcher job or in a handler the frame loop calls itself (Frame, FirstPresented, the controller's
// events): a handler that sets e.Handled keeps the app running. One no handler takes ends the app, and Run returns 1
// once the user has been told in the console's message box (CrashReport.cs).
//
// While the Guide or one of XAM's dialogs is up the frames go on, as XAM's UI shows only with them, but the animations
// in them stand still (PausesForGuide, AnimationClock.cs).
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Adk360.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Fonts;
using Avalonia.Threading;

namespace Adk360.Platform;

/// <summary>
/// Runs an Avalonia app full screen on the console: one window, drawn by Skia on the GPU, with the controllers' input
/// as <see cref="Adk360.Input.GamePad"/>'s routed events. An app's <c>Main</c> calls <see cref="Run{TApp}"/>, which
/// returns when the app ends.
/// </summary>
/// <remarks>
/// <para>
/// Each frame, once a vblank, Run raises <see cref="Frame"/>, turns the four controllers' states into events (any of
/// them drives the app unless <see cref="GamePadUserIndex"/> picks one; each event's <c>UserIndex</c> says which) and the
/// media remote's, USB keyboards' and chatpads' keys into events, runs the
/// dispatcher's jobs (input, layout, animation, the app's own) and starts the render on a thread of its own, which draws
/// while the next frame's jobs run. A frame where nothing changed draws and presents nothing.
/// </para>
/// <para>
/// The splash screen stays up until the first frame, or longer while the app holds it (<see cref="SplashScreen"/>).
/// The app ends when it calls <see cref="Exit"/>, or when BACK and START are held together on one controller for a
/// second (<see cref="ExitOnBackAndStart"/>).
/// </para>
/// <para>
/// An exception the app's code throws on the UI thread is offered to Avalonia's
/// <see cref="Dispatcher.UnhandledException"/> on <see cref="Dispatcher.UIThread"/>: one thrown in a dispatcher job
/// (a posted callback, layout, a pointer or key event) at once, and one thrown in a handler the frame
/// loop calls itself (<see cref="Frame"/>, <see cref="FirstPresented"/>, <see cref="Adk360.Input.GamePad"/>'s events)
/// in a job of its own, which the next RunJobs runs before its other jobs (the same frame's; the next frame's for
/// <see cref="FirstPresented"/>, which is raised after the jobs). A handler that sets
/// <see cref="DispatcherUnhandledExceptionEventArgs.Handled"/> keeps the app running; an exception no handler takes
/// is written to the log and ends the app: the console's message box tells the user (<see cref="ShowsCrashBox"/>), and
/// Run returns 1. Subscribe once Run has set Avalonia up: in the content
/// function, say, not in <c>Main</c> before Run. A <see cref="DispatcherTimer"/>'s <c>Tick</c> handler is the
/// exception: Avalonia keeps its exception in the tick's task, raises nothing, and stops the timer, so a handler that
/// may throw catches its own exceptions.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// public static int Main(string[] args) => XboxApp.Run&lt;App&gt;(() => new MainView());
/// </code>
/// </example>
public static partial class XboxApp
{
    /// <summary>
    /// The screen's size in Avalonia's units: 1280x720. Where the console's output is 1080p and widescreen, the app draws
    /// at 1920x1080 by default, the layout scaled 1.5 (<see cref="Native1080p"/>); elsewhere at 1280x720, which the
    /// console scales.
    /// </summary>
    public const int Width = 1280, Height = 720;

    /// <summary>
    /// Whether to draw at 1920x1080 where the output is 1080p and widescreen: sharper text, at 2.25 times the pixels.
    /// On by default. Set it before <see cref="Run{TApp}"/>; the environment variable <c>ADK360_DISPLAY=720p</c> (an
    /// <c>env:</c> line in app.txt) turns it off too.
    /// </summary>
    public static bool Native1080p { get; set; } = Environment.GetEnvironmentVariable("ADK360_DISPLAY") != "720p";

    /// <summary>
    /// The hardware thread (0-5) the render thread runs on; the UI thread runs on 0, and -1 keeps the render thread on
    /// the UI thread's hardware thread. The default, 2, gives the render a core of its own, which the runtime leaves out
    /// when it spreads the threads it starts. The environment variable <c>ADK360_RENDER_HW</c> sets another. Set it
    /// before <see cref="Run{TApp}"/>.
    /// </summary>
    // On 1 the render shared the UI thread's core, each getting about half of it while both were busy.
    public static int RenderHardwareThread =
        int.TryParse(Environment.GetEnvironmentVariable("ADK360_RENDER_HW"), out int renderHardwareThread) ? renderHardwareThread : 2;

    /// <summary>
    /// Whether BACK and START held together on one controller for a second end the app. On by default; not counted
    /// while the Guide or one of XAM's dialogs has the controller (in XAM's keyboard they're editing keys). An app
    /// whose own controls use BACK and START, such as a dashboard, turns it off.
    /// </summary>
    public static bool ExitOnBackAndStart = true;

    /// <summary>
    /// Whether the app's animations stand still while the Guide or one of XAM's dialogs is up, and go on from where they
    /// were as it closes. On by default. All of Avalonia's animations and transitions do, and what the kit's controls
    /// move themselves; the app's own movement takes its time from <see cref="AnimationNow"/> to do the same, and a
    /// video or a game is paused from <see cref="Guide.IsSystemUiOpenChanged"/>. The frames themselves go on, as the
    /// console's UI shows only while the app presents them.
    /// </summary>
    public static bool PausesForGuide = true;

    /// <summary>
    /// Whether the console's message box tells the user when the app ended by itself: at once for an exception on the UI
    /// thread that nothing handled, before the app ends, and as the app next starts for an end it couldn't show then
    /// (an exception on another thread, an abort in the runtime). On by default. An app that keeps ending soon after it
    /// starts shows three boxes in a row and then none, until it has run for a minute. The texts are
    /// <see cref="CrashText"/>; <see cref="Crashed"/> tells the app first. Set it before <see cref="Run{TApp}"/>.
    /// </summary>
    public static bool ShowsCrashBox = true;

    /// <summary>
    /// The texts of the box <see cref="ShowsCrashBox"/> shows, in English by default.
    /// </summary>
    public static CrashText CrashText { get; set; } = new();

    /// <summary>
    /// Raised on the UI thread before the box of <see cref="ShowsCrashBox"/>, whether it's shown or not: as an exception
    /// ends the app, or after the first frame when the last run ended by itself (<see cref="CrashEventArgs.WasLastRun"/>).
    /// A handler can send a report, or show the app's own message and turn the box off
    /// (<see cref="CrashEventArgs.ShowsBox"/>). In the first case the app ends as soon as the box is answered, so a
    /// handler does its work before it returns. Subscribe before <see cref="Run{TApp}"/>.
    /// </summary>
    public static event EventHandler<CrashEventArgs> Crashed;

    /// <summary>
    /// Whether the console's message box tells the user, once a run, that HTTPS failed because the app has no certificate
    /// file, <c>game:\ssl\cert.pem</c>. On by default; the log says it either way. The build puts the file in every app's
    /// package unless the project says otherwise (<c>Adk360CertificateFile</c>), so it's missing when it wasn't copied
    /// to the console, or was deleted.
    /// </summary>
    public static bool ShowsCertificateBox = true;

    /// <summary>
    /// The texts of the box <see cref="ShowsCertificateBox"/> shows, in English by default.
    /// </summary>
    public static CertificateText CertificateText { get; set; } = new();

    /// <summary>
    /// The app's window, once <see cref="Run{TApp}"/> has made it; null before.
    /// </summary>
    public static Window Window { get; internal set; }

    /// <summary>
    /// The GPU the app draws with, once <see cref="Run{TApp}"/> has opened it: its display counts
    /// (<see cref="XsdkGpu.DisplayStats"/>) for a check or a counter.
    /// </summary>
    public static XsdkGpu Gpu { get; private set; }

    /// <summary>
    /// A panel over the app's content, the whole screen, for what shows above every page: the kit's
    /// <c>OverlayDialog</c> puts itself here. Empty, it takes no input.
    /// </summary>
    public static Panel Overlay { get; private set; }

    /// <summary>
    /// Frames rendered since <see cref="Run{TApp}"/> started, one a vblank, whether they drew anything or not. While the
    /// splash is held (<see cref="SplashScreen.Hold(double)"/>), frames are rendered only while XAM may be showing a
    /// toast.
    /// </summary>
    public static long Frames { get; private set; }

    /// <summary>
    /// Frames that presented something new since <see cref="Run{TApp}"/> started. A frame where nothing changed
    /// presents nothing and isn't counted.
    /// </summary>
    public static int Presented => IsDesktop ? (int)Frames : XsdkPlatform.Window?.Frames ?? 0;

    // How long a still screen goes without a frame: well inside the 5 s XAM allows when the console is turned off.
    const int StillPresentMs = 1000;

    /// <summary>
    /// Microseconds the UI thread has spent on its part of the frames since <see cref="Run{TApp}"/> started: the
    /// <see cref="Frame"/> event, input and the dispatcher's jobs (layout, animation, the app's own). A counter takes
    /// the difference over a stretch.
    /// </summary>
    public static long UiMicroseconds { get; private set; }

    /// <summary>
    /// Microseconds the UI thread has spent waiting for the render thread to finish a frame, since
    /// <see cref="Run{TApp}"/> started.
    /// </summary>
    public static long WaitMicroseconds { get; private set; }

    /// <summary>
    /// Microseconds the UI thread has spent starting renders, until the render thread had taken each frame's batch,
    /// since <see cref="Run{TApp}"/> started.
    /// </summary>
    public static long BeginMicroseconds { get; private set; }

    /// <summary>
    /// Microseconds the render thread has spent drawing since <see cref="Run{TApp}"/> started, not counting its wait for
    /// the vblank.
    /// </summary>
    public static long RenderMicroseconds => Interlocked.Read(ref renderUs);
    static long renderUs;

    /// <summary>
    /// Milliseconds since <see cref="Run{TApp}"/> started, the clock the controller's repeats and the app's own timing
    /// use.
    /// </summary>
    public static double Now => clock.Elapsed.TotalMilliseconds;

    /// <summary>
    /// <see cref="Now"/> less the time the animations have stood still for the Guide (<see cref="PausesForGuide"/>):
    /// the clock for what an app moves itself, in <see cref="Frame"/> say, so that it stops and goes on with them.
    /// </summary>
    public static double AnimationNow => AnimationClock.Now;

    /// <summary>
    /// Raised on the UI thread once a frame, before the frame's jobs and render (as Silverlight's
    /// <c>CompositionTarget.Rendering</c>). Each handler is called on its own: one that throws doesn't keep the others
    /// from running, and its exception goes to <see cref="Dispatcher.UnhandledException"/> (see the remarks on
    /// <see cref="XboxApp"/>).
    /// </summary>
    public static event Action Frame;

    static readonly Stopwatch clock = new();
    static int? exitCode;
    static bool firstPresented;

    /// <summary>
    /// Ends the app: once the frame in progress is done, <see cref="Run{TApp}"/> returns <paramref name="code"/> to the
    /// host, which goes back to the dashboard.
    /// </summary>
    /// <param name="code">The exit code Run returns.</param>
    public static void Exit(int code = 0) => exitCode = code;

    /// <summary>
    /// Raised on the UI thread once the first frame has been presented: the app is on screen, or, while the app holds
    /// its splash (<see cref="SplashScreen.Hold(double)"/>), the splash's image alone, drawn by the app in place of the
    /// host's while the first page is still being built. <see cref="SplashScreen.Dismissed"/> then says when the app's
    /// own frames show. A handler's exception goes to <see cref="Dispatcher.UnhandledException"/>, as
    /// <see cref="Frame"/>'s do.
    /// </summary>
    public static event Action FirstPresented;

    /// <summary>
    /// Writes a step of the app's start to the log as <c>startup: &lt;what&gt; at &lt;ms&gt; ms</c>, in milliseconds
    /// on the clock the host's own marks read (<see cref="Environment.TickCount64"/>). The host marks when its
    /// <c>main</c> started, .NET's start and the app's assembly opening; the kit marks when Run starts, Avalonia is set
    /// up, the window's content is made and shown, and the first frames are drawn and presented. An app adds its own
    /// (docs/console-runs.md, "Startup").
    /// </summary>
    /// <param name="what">The step, as the log shows it.</param>
    public static void Mark(string what) => Console.WriteLine(StartTrace
        ? $"startup: {what} at {Environment.TickCount64} ms; thread {Environment.CurrentManagedThreadId}{StartCounters()}"
        : $"startup: {what} at {Environment.TickCount64} ms");

    /// <summary>
    /// Whether the start is traced: <c>env:XSDK_START_TRACE=1</c> in <c>app.txt</c>. Each mark then names its thread and
    /// carries the host's counters (what the JIT, compiled methods' first calls, file reads and opens and the
    /// collector have cost so far, on the main thread and on the others), and the kit marks more steps: the first
    /// layout, the first jobs, the render thread's first frame, the splash going (docs/console-runs.md, "A start, step by step").
    /// </summary>
    public static bool StartTrace { get; } = Environment.GetEnvironmentVariable("XSDK_START_TRACE") != null;

    [DllImport("__Internal")] static extern int xsdk_host_start_counters(long[] values, int count);

    static string StartCounters()
    {
        try
        {
            long[] values = new long[40];
            int count = xsdk_host_start_counters(values, values.Length);
            return count > 0 ? "; counters " + string.Join(' ', values.AsSpan(0, Math.Min(count, values.Length)).ToArray()) : "";
        }
        catch (Exception)
        {
            // A host without them (an older one, or the desktop).
            return "";
        }
    }

    // A step only a traced start marks.
    internal static void TraceMark(string what)
    {
        if (StartTrace)
            Mark(what);
    }

    /// <summary>
    /// Ends a traced start's list of files: the host writes <c>start-files.txt</c> beside <c>default.xex</c>, a line for each
    /// file opened, looked for or listed since the start, with when, how long it took, on which thread and what was read
    /// from it. The kit calls it when the splash has faded out; an app that holds no splash can call it itself. Does
    /// nothing in a start that isn't traced.
    /// </summary>
    public static void WriteStartFiles()
    {
        if (!StartTrace)
            return;
        try
        {
            xsdk_host_start_counters(null, -1);
        }
        catch (Exception)
        {
        }
    }

    /// <summary>
    /// Runs the app full screen until it ends, and returns its exit code for <c>Main</c> to return to the host.
    /// </summary>
    /// <typeparam name="TApp">The app's <see cref="Application"/> class.</typeparam>
    /// <param name="content">Makes the window's content, once Avalonia is set up.</param>
    /// <param name="configure">When given, adds to the <see cref="AppBuilder"/> before setup (the app's own fonts with
    /// <see cref="AppFonts.Use"/>, say).</param>
    /// <returns>The code given to <see cref="Exit"/>; 0 when BACK and START end the app; 1 when there's no GPU, a render
    /// fails, the app can't be set up or an exception on the UI thread isn't handled (<see cref="Dispatcher.UnhandledException"/>, see the
    /// remarks on <see cref="XboxApp"/>).</returns>
    public static int Run<TApp>(Func<Control> content, Action<AppBuilder> configure = null) where TApp : Application, new()
    {
        Mark("XboxApp.Run");
        // The first Console write sets the console up (0.3 s with System.Console left to the JIT): marked apart.
        Mark("console written");
        clock.Start();
        // The app's images that its build left to the console: the first start ends here, to compile them (docs/aot.md).
        if (File.Exists("/game:/aot-pending.txt"))
            NativeImages.CompilePending();
        CrashReport.AppName = AppName(typeof(TApp).Assembly);
        CrashEventArgs lastExit = CrashReport.TakeLastExit();
        AppDomain.CurrentDomain.UnhandledException += CrashReport.OnUnhandled;
        try
        {
            Certificates.Watch();
            ConsoleClock.Start();
            int code = RunApp<TApp>(content, configure, lastExit);
            if (restarting && code == 0)
                StartAgain();
            if (launchPath != null && code == 0)
                StartOther();
            return code;
        }
        catch (Exception e)
        {
            // Before there was a window to show the box over: the next start tells.
            Console.WriteLine($"XboxApp: unhandled: {e}");
            CrashReport.OnUnhandled(null, new UnhandledExceptionEventArgs(e, true));
            return 1;
        }
        finally
        {
            Certificates.Unwatch();
            AppDomain.CurrentDomain.UnhandledException -= CrashReport.OnUnhandled;
            // A held splash's image, read ahead and never taken: Run failed before it made the window.
            SplashScreen.ReleaseRaw();
        }
    }

    static string AppName(Assembly app) =>
        app.GetCustomAttribute<AssemblyTitleAttribute>()?.Title is { Length: > 0 } title ? title : app.GetName().Name;

    static int RunApp<TApp>(Func<Control> content, Action<AppBuilder> configure, CrashEventArgs lastExit) where TApp : Application, new()
    {
        XsdkGpu gpu = Gpu = XsdkGpu.Open(Native1080p);
        Mark("GPU open");
        if (gpu == null)
        {
            Console.WriteLine("XboxApp: no GPU (is this the console, and the host XEX the ADK's?)");
            return 1;
        }
        AppBuilder builder = AppBuilder.Configure<TApp>()
            .UseSkia()
            .UseHarfBuzz()
            .UseXsdk(Width, Height, gpu)
            .LogToTextWriter(Console.Out, Avalonia.Logging.LogEventLevel.Warning);
        // Inter, the default font, when the app has it (Adk360InterFont): an app with fonts of its own leaves it out
        // and gives its own in configure (AppFonts.cs). Its assembly says so (Adk360.targets), as the folder may still
        // hold the Inter of an older build: registered, Inter's fonts cost 0.06 s of the start.
        bool noInter = typeof(TApp).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Any(a => a.Key == "Adk360.InterFont" && a.Value == "false");
        // Not by its file: a package in one file (Adk360SingleFile) has its assemblies in default.xex.
        var inter = noInter ? null : Type.GetType("Avalonia.AppBuilderExtension, Avalonia.Fonts.Inter")?.GetMethod("WithInterFont");
        if (inter != null)
        {
            inter.Invoke(null, new object[] { builder });
            builder.With(new FontManagerOptions { DefaultFamilyName = "fonts:Inter#Inter" });
        }
        configure?.Invoke(builder);
        Mark("Avalonia configured");
        builder.AfterPlatformServicesSetup(_ => Mark("Avalonia's platform services set up"));
        builder.SetupWithoutStarting();
        Mark("Avalonia set up");
        // An exception on the UI thread goes to Dispatcher.UIThread.UnhandledException, where the app may handle it;
        // one no handler takes leaves RunJobs, and the loop below ends the app with it.

        // The app's content, the overlay above it (dialogs), and the splash above both while it fades out. The overlay
        // holds a pixel that changes every frame while the Guide is up or XAM may show a toast (Guide.KeepsPresenting),
        // so each frame presents and XAM's UI shows.
        var keepPresenting = new Border
        {
            Width = 1,
            Height = 1,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top,
            IsHitTestVisible = false,
        };
        IBrush[] keepBrushes = { new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)), new SolidColorBrush(Color.FromArgb(2, 0, 0, 0)) };
        Overlay = new Panel { Children = { keepPresenting } };
        // An exception as the content is made ends the app as a later one does, over a black window.
        Exception crash = null;
        Control appContent;
        try
        {
            appContent = content();
        }
        catch (Exception e)
        {
            (crash, appContent) = (e, new Panel());
        }
        Mark("content made");
        var root = new Panel { Children = { appContent, Overlay } };
        Window = new Window
        {
            Width = Width,
            Height = Height,
            Background = Brushes.Black,
            Content = SplashScreen.Wrap(root, appContent),
        };
        Mark("window made");
        if (StartTrace)
        {
            EventHandler layout = null;
            layout = (_, _) => { Window.LayoutUpdated -= layout; Mark("first layout done"); };
            Window.LayoutUpdated += layout;
            Window.Opened += (_, _) => Mark("window opened");
        }
        Window.Show();
        Mark("window shown");

        TakePointer(Window);

        // The four controllers, each holding its input back from the app while the Guide is up, and until everything on
        // it is let go after it closes; a thread of their own reads them between the frames.
        var pads = GamePads = new GamePadInputs { UserIndex = gamePadUserIndex };
        var poller = pads.Source = new InputPoller(pads);
        poller.Start();
        var renderer = new XsdkPlatform.RenderThread(RenderHardwareThread);
        bool inFlight = false, renders = true;
        int lastPresented = 0;
        long lastPresentAt = Environment.TickCount64;
        bool firstJobs = StartTrace;
        bool warmedUp = false;
        // One frame a vblank, drawn or not.
        void BeginFrame()
        {
            long beginning = Stopwatch.GetTimestamp();
            renderer.Begin(us =>
            {
                Interlocked.Add(ref renderUs, us);
                gpu.WaitForVblank();
            });
            BeginMicroseconds += (long)Stopwatch.GetElapsedTime(beginning).TotalMicroseconds;
            inFlight = true;
            Frames++;
            if (Frames == 1)
                Mark("first frame begun");
        }
        TraceMark("frame loop entered");
        try
        {
            if (crash != null)
                throw new InvalidOperationException("the app's content failed", crash);
            while (exitCode == null || ClosingDialogs())
            {
                double now = Now;
                long frameStart = Stopwatch.GetTimestamp();
                Guide.Poll();
                AnimationClock.Pause(PausesForGuide && Guide.IsSystemUiOpen);
                CrashReport.Settle(now);
                RaiseFrame();
                // XAM takes a title that hasn't presented for 5 s as hung when the console is turned off, and stops
                // there (it raised an exception on the devkit); an app on a still screen presents a frame a second.
                if (Presented != lastPresented)
                {
                    lastPresented = Presented;
                    lastPresentAt = Environment.TickCount64;
                }
                bool stale = Environment.TickCount64 - lastPresentAt >= StillPresentMs;
                if (Guide.KeepsPresenting || stale)
                    keepPresenting.Background = keepBrushes[Frames & 1];
                if (pads.Poll(Window, (long)now, Guide.IsVisible) && ExitOnBackAndStart)
                    exitCode = 0;
                // No mouse input under a held splash either, whose own frames count as presented: the page beneath
                // it is not on screen yet.
                MouseInput.Frame(XsdkPlatform.Window, Window, Guide.IsVisible || !firstPresented || SplashScreen.IsHeld);
                if (!warmedUp)
                {
                    warmedUp = true;
                    // A held splash's first frame, the splash's image alone, is rendered before the app's first jobs
                    // rather than after them: the first render of all takes about 0.2 s whatever it draws (Skia and
                    // the GPU start up), and this way the render thread spends them while this one builds the first
                    // page, where it used to wait for them afterwards. Only what lays out and commits runs first.
                    if (SplashScreen.IsHeld && SplashScreen.ShowAloneWhileHeld())
                    {
                        Dispatcher.UIThread.RunJobs(DispatcherPriority.UiThreadRender);
                        BeginFrame();
                    }
                }
                XsdkPlatform.RunJobs();
                if (firstJobs)
                {
                    firstJobs = false;
                    Mark("first jobs run");
                }
                long jobsDone = Stopwatch.GetTimestamp();
                UiMicroseconds += (long)Stopwatch.GetElapsedTime(frameStart, jobsDone).TotalMicroseconds;
                if (inFlight)
                {
                    try
                    {
                        renderer.End();
                    }
                    catch (Exception e)
                    {
                        Console.WriteLine($"XboxApp: render failed: {e}");
                        inFlight = renders = false;
                        crash = e.InnerException ?? e;
                        exitCode ??= 1;
                        break;
                    }
                    inFlight = false;
                    WaitMicroseconds += (long)Stopwatch.GetElapsedTime(jobsDone).TotalMicroseconds;
                }
                if (!firstPresented && Presented > 0)
                {
                    firstPresented = true;
                    Mark("first frame presented");
                    Raise(FirstPresented);
                    if (lastExit != null)
                        Dispatcher.UIThread.Post(() => _ = ShowLastExit(lastExit));
                }
                Certificates.ShowIfMissing();
                // A held splash (SplashScreen.Hold) stays on screen: nothing renders until the app dismisses it, but while
                // XAM may be showing a toast, frames of the splash alone, so that it moves (Guide.KeepsPresenting).
                if (!SplashScreen.Rendering(Now) && !((Guide.KeepsPresenting || stale) && SplashScreen.ShowAloneWhileHeld()))
                {
                    gpu.WaitForVblank();
                    continue;
                }
                BeginFrame();
            }
        }
        catch (Exception e)
        {
            // No handler of Dispatcher.UIThread.UnhandledException took it (RunJobs rethrows such an exception), or the
            // loop itself failed: the app ends, past the frame in flight and the player's threads.
            crash ??= e;
            Console.WriteLine($"XboxApp: unhandled: {crash}");
            exitCode ??= 1;
        }
        if (inFlight)
        {
            try
            {
                renderer.End();
            }
            catch (Exception e)
            {
                Console.WriteLine($"XboxApp: render failed: {e}");
                exitCode ??= 1;
                renders = false;
            }
        }
        poller.Stop();
        MouseInput.Stop();
        // A player still open is closed, so adkmedia.dll's threads have ended before the host does.
        MediaPlayer.CloseOpen();
        if (crash != null)
        {
            // Its exit code may be 0 still, from Exit or Restart before the exception.
            restarting = false;
            launchPath = null;
            if (exitCode == 0)
                exitCode = 1;
            CrashEventArgs report = CrashReport.FromException(crash);
            if (CrashReport.Announce(report, Crashed) && !(renders && ShowCrash(report, root, keepPresenting, keepBrushes, renderer, gpu)))
                CrashReport.WriteLastExit(report);
        }
        else if (exitCode == 0)
            CrashReport.Settle(Now, ending: true);
        return exitCode.Value;
    }

    // XAM writes a dialog's answer into the app's memory, so an app that ends with one open (the kit's certificate box,
    // or its own) takes it down first, its frames going on meanwhile. True until it's gone, for up to
    // CrashCloseMs. The Guide itself, which the user opened, isn't waited for.
    static double closeDialogsBy;

    static bool ClosingDialogs()
    {
        if (closeDialogsBy == 0)
        {
            if (!Guide.HasDialogs)
                return false;
            closeDialogsBy = Now + CrashCloseMs;
        }
        // Each frame: one the app opened as its last was cancelled goes too.
        Guide.CancelDialogs();
        return Guide.IsVisible && Now < closeDialogsBy;
    }

    // How long the box of an app that's ending waits for an answer, and how long for XAM to take it down after.
    const int CrashBoxMs = 120_000, CrashCloseMs = 3_000;

    // Shows the box over the app's last frame, the app's own code no longer running: no controller's events, no Frame,
    // and of the dispatcher's jobs only the ones that draw. False when it couldn't be shown.
    static bool ShowCrash(CrashEventArgs report, Panel root, Border keepPresenting, IBrush[] keepBrushes,
                          XsdkPlatform.RenderThread renderer, XsdkGpu gpu)
    {
        (string title, string text) = CrashReport.Texts(report);
        Task<int?> box = null;
        // Avalonia holds the drawing back for input jobs that don't come here, timed by the clock this stops.
        AnimationClock.Pause(true);
        Guide.Quiet = true;
        long deadline = Environment.TickCount64 + CrashBoxMs;
        bool cancelled = false;
        while (true)
        {
            Guide.Poll();
            long now = Environment.TickCount64;
            if (box == null)
            {
                // The Guide, or a dialog of the app's, is up: the box comes once the user has closed it.
                if (Guide.IsVisible)
                    deadline = now + CrashBoxMs;
                else
                {
                    try
                    {
                        box = Guide.ShowMessageBoxAsync(title, text, new[] { CrashText.Button }, 0, MessageBoxIcon.Error);
                        // Refused at once, with no box: nothing to wait for.
                        if (box.IsCompleted && !Guide.IsVisible)
                            return box.Status == TaskStatus.RanToCompletion && box.Result != null;
                    }
                    catch (GuideAlreadyVisibleException)
                    {
                        // Just closed: XAM takes the next one 0.4 s after.
                    }
                    catch (Exception e)
                    {
                        Console.WriteLine($"XboxApp: the crash box: {e.Message}");
                        return false;
                    }
                }
            }
            // Ending while XAM's UI is up would hang the console, so it's gone first.
            else if (!Guide.IsVisible)
                return true;
            if (now >= deadline)
            {
                if (cancelled || box == null)
                {
                    Console.WriteLine("XboxApp: the crash box: given up on");
                    return box != null;
                }
                cancelled = true;
                deadline = now + CrashCloseMs;
                Guide.CancelDialogs();
            }
            keepPresenting.Background = keepBrushes[Frames++ & 1];
            try
            {
                // Not the dispatcher's pump: it would run every job that waits, the app's timers among them.
                Dispatcher.UIThread.RunJobs(DispatcherPriority.UiThreadRender);
            }
            catch (Exception e)
            {
                // The app's content fails each time it's laid out, say: the box is shown over black.
                Console.WriteLine($"XboxApp: while ending: {e.GetType().Name}: {e.Message}");
                if (root.Children.Count > 1 || Overlay.Children.Count > 1)
                {
                    root.Children.Clear();
                    Overlay.Children.Clear();
                    Overlay.Children.Add(keepPresenting);
                    root.Children.Add(Overlay);
                }
            }
            try
            {
                renderer.Begin(_ => gpu.WaitForVblank());
                renderer.End();
            }
            catch (Exception e)
            {
                Console.WriteLine($"XboxApp: render failed: {e}");
                return false;
            }
        }
    }

    // The last run ended by itself: the box comes over this one, which goes on.
    static async Task ShowLastExit(CrashEventArgs report)
    {
        if (!CrashReport.Announce(report, Crashed))
            return;
        (string title, string text) = CrashReport.Texts(report);
        await ShowBox(title, text, CrashText.Button, "the crash box");
    }

    // A box of the kit's own over the running app, after any dialog that's up; given up on after 30 s.
    internal static async Task ShowBox(string title, string text, string button, string what)
    {
        long deadline = Environment.TickCount64 + 30_000;
        while (Environment.TickCount64 < deadline && exitCode == null)
        {
            try
            {
                await Guide.ShowMessageBoxAsync(title, text, new[] { button }, 0, MessageBoxIcon.Error);
                return;
            }
            catch (GuideAlreadyVisibleException)
            {
                // The app's own dialog came first, or a sign-in: after it.
                await Task.Delay(500);
            }
            catch (Exception e)
            {
                Console.WriteLine($"XboxApp: {what}: {e.Message}");
                return;
            }
        }
    }

    // Frame's handlers as an array, made again only when they change: each is called on its own, so that one that
    // throws doesn't keep the rest from running.
    static Action frameCached;
    static Delegate[] frameHandlers;

    static void RaiseFrame()
    {
        Action frame = Frame;
        if (frame == null)
            return;
        if (!ReferenceEquals(frame, frameCached))
        {
            frameHandlers = frame.GetInvocationList();
            frameCached = frame;
        }
        foreach (Delegate handler in frameHandlers)
        {
            try
            {
                ((Action)handler)();
            }
            catch (Exception e)
            {
                OfferToDispatcher(e);
            }
        }
    }

    static void Raise(Action handlers)
    {
        if (handlers == null)
            return;
        foreach (Delegate handler in handlers.GetInvocationList())
        {
            try
            {
                ((Action)handler)();
            }
            catch (Exception e)
            {
                OfferToDispatcher(e);
            }
        }
    }

    /// <summary>
    /// Hands an exception caught on the UI thread outside a dispatcher job (a handler the frame loop calls) to
    /// Dispatcher.UIThread.UnhandledException: rethrown, its stack trace kept, in a job of the highest priority, which
    /// the next RunJobs runs first. A handler that sets Handled keeps the app running; otherwise RunJobs rethrows it and
    /// Run ends the app.
    /// </summary>
    // The event's arguments can't be made outside Avalonia, so the exception goes through a job, as one thrown there
    // does.
    internal static void OfferToDispatcher(Exception e) =>
        Dispatcher.UIThread.Post(ExceptionDispatchInfo.Capture(e).Throw, DispatcherPriority.Send);

    static int gamePadUserIndex = -1;

    /// <summary>
    /// Which controller drives the app: -1, the default, any of the four, as on the Silverlight runtime, each event
    /// saying which one it came from (<see cref="GamePadButtonEventArgs.UserIndex"/>); 0 to 3 only that one, the
    /// others not read. It can be set before <see cref="Run{TApp}"/> or while the app runs, such as to give one player
    /// the controls; once Run has started it's <see cref="GamePads"/>' <see cref="GamePadInputs.UserIndex"/>.
    /// </summary>
    public static int GamePadUserIndex
    {
        get => GamePads?.UserIndex ?? gamePadUserIndex;
        set
        {
            gamePadUserIndex = value;
            if (GamePads != null)
                GamePads.UserIndex = value;
        }
    }

    /// <summary>
    /// The controllers' input <see cref="Run{TApp}"/> reads each frame, once it has started; null before. Its
    /// <see cref="GamePadInputs.LastUserIndex"/> is the controller that last pressed a button.
    /// </summary>
    public static GamePadInputs GamePads { get; private set; }
}
