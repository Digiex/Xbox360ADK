// Runs an Avalonia app full screen on the console: Skia draws on the GPU (XsdkGpu.cs) into the screen's swapchain, one
// window, and the controller's input as GamePad's routed events (GamePad.cs). An app's Main is:
//
//     public static int Main(string[] args) => XboxApp.Run<App>(() => new MainView());
//
// A frame, once a vblank: the controller's state turned into events, the dispatcher's jobs (input, layout, animation),
// then the render, on a thread of its own on another hardware thread, while the next frame's jobs run (as Avalonia's
// desktop platforms do: XsdkPlatform.RenderThread). A frame where nothing changed draws and presents nothing.
//
// The splash screen stays up until the first frame, or longer while the app holds it (SplashScreen.cs).
//
// The app ends when it calls XboxApp.Exit, or when the controller's BACK and START are held together for a second
// (ExitChord: off with ExitOnBackAndStart = false); Run then returns its exit code to the host, which goes back to the
// dashboard.
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using Adk360.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Fonts;
using Avalonia.Threading;

namespace Adk360.Platform;

public static class XboxApp
{
    // The screen's size in Avalonia's units: 720p. Where the console's output is 1080p and widescreen, the app draws at
    // 1920x1080 by default, the layout scaled 1.5 (Native1080p); elsewhere at 1280x720, which the console scales.
    public const int Width = 1280, Height = 720;

    // Draw at 1920x1080 where the output is 1080p: sharper text, at 2.25 times the pixels. Set before Run; the
    // environment's ADK360_DISPLAY=720p (an env: line in app.txt) turns it off too.
    public static bool Native1080p { get; set; } = Environment.GetEnvironmentVariable("ADK360_DISPLAY") != "720p";

    // The hardware thread (0-5) the render runs on; the UI thread runs on 0. -1 keeps it on the UI thread's. 2, a core
    // of its own: on 1 it shared the UI thread's core, each getting about half of it while both were busy. The
    // runtime leaves 2 out when it spreads the threads it starts. The environment's ADK360_RENDER_HW sets another.
    public static int RenderHardwareThread =
        int.TryParse(Environment.GetEnvironmentVariable("ADK360_RENDER_HW"), out int renderHardwareThread) ? renderHardwareThread : 2;

    // Whether BACK and START held together for a second end the app.
    public static bool ExitOnBackAndStart = true;

    // The app's window, once Run has made it.
    public static Window Window { get; private set; }

    // The GPU the app draws with, once Run has opened it: its display counts (DisplayStats) for a check or a counter.
    public static XsdkGpu Gpu { get; private set; }

    // A panel over the app's content, the whole screen, for what shows above every page: the kit's OverlayDialog
    // puts itself here. Empty, it takes no input.
    public static Panel Overlay { get; private set; }

    // Frames rendered, and frames that presented something new.
    public static long Frames { get; private set; }
    public static int Presented => XsdkPlatform.Window?.Frames ?? 0;

    // Microseconds spent since Run started, for a counter to take the difference of over a stretch: the UI thread's
    // frames (the Frame event, input and the dispatcher's jobs: layout, animation, the app's own), the UI thread waiting
    // for the render thread, and the render thread drawing (before it waits for the vblank).
    public static long UiMicroseconds { get; private set; }
    public static long WaitMicroseconds { get; private set; }
    // The UI thread starting a render: until the render thread has taken the frame's batch.
    public static long BeginMicroseconds { get; private set; }
    public static long RenderMicroseconds => Interlocked.Read(ref renderUs);
    static long renderUs;

    // Milliseconds since Run started, as the controller's repeats and the app's own timing see it.
    public static double Now => clock.Elapsed.TotalMilliseconds;

    // Raised on the UI thread once a frame, before its jobs and render (Silverlight's CompositionTarget.Rendering).
    public static event Action Frame;

    static readonly Stopwatch clock = new();
    static int? exitCode;
    static bool firstPresented;

    public static void Exit(int code = 0) => exitCode = code;

    // Writes a step of the app's start to the log, at milliseconds on the clock the host's own marks read (the
    // monotonic clock, Environment.TickCount64): "startup: <what> at <ms> ms". The host writes when its main started,
    // .NET's start and the app's assembly opened; the kit when Run starts, Avalonia is set up, the window's content is
    // made and shown, and the first frames are drawn and presented; an app adds its own (docs/console-runs.md, "Startup").
    // Raised on the UI thread once the first frame has been presented: the app is on screen.
    public static event Action FirstPresented;

    public static void Mark(string what) => Console.WriteLine($"startup: {what} at {Environment.TickCount64} ms");

    // Runs TApp with the window's content from content(); returns the exit code given to Exit. configure, when given,
    // adds to the AppBuilder before setup (more fonts, say).
    public static int Run<TApp>(Func<Control> content, Action<AppBuilder> configure = null) where TApp : Application, new()
    {
        Mark("XboxApp.Run");
        // The first Console write sets the console up (0.3 s with System.Console left to the JIT): marked apart.
        Mark("console written");
        clock.Start();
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
        var inter = !noInter && File.Exists(Path.Combine(AppContext.BaseDirectory, "Avalonia.Fonts.Inter.dll"))
            ? Type.GetType("Avalonia.AppBuilderExtension, Avalonia.Fonts.Inter")?.GetMethod("WithInterFont")
            : null;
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
        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            Console.WriteLine($"XboxApp: unhandled: {e.Exception}");
            exitCode ??= 1;
        };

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
        Control appContent = content();
        Mark("content made");
        Window = new Window
        {
            Width = Width,
            Height = Height,
            Background = Brushes.Black,
            Content = SplashScreen.Wrap(new Panel { Children = { appContent, Overlay } }, appContent),
        };
        Mark("window made");
        Window.Show();
        Mark("window shown");

        var pad = new GamePadInput();
        var renderer = new XsdkPlatform.RenderThread(RenderHardwareThread);
        bool inFlight = false;
        double chordSince = -1;
        // Whether the controller is XAM's: from the Guide opening until every button is let go after it closes.
        bool padHeld = false;
        while (exitCode == null)
        {
            double now = Now;
            long frameStart = Stopwatch.GetTimestamp();
            Guide.Poll();
            Frame?.Invoke();
            if (Guide.IsVisible)
                padHeld = true;
            if (Guide.KeepsPresenting)
                keepPresenting.Background = keepBrushes[Frames & 1];
            if (GamePadInput.ReadController(out GamePadState state))
            {
                if (padHeld && !Guide.IsVisible && (state.Buttons & ~GamePadState.Guide) == 0)
                    padHeld = false;
                if (!padHeld)
                    pad.Update(state, Window, (long)now);
                const int chord = GamePadState.Back | GamePadState.Start;
                if (ExitOnBackAndStart && (state.Buttons & chord) == chord)
                {
                    if (chordSince < 0)
                        chordSince = now;
                    else if (now - chordSince >= 1000)
                        exitCode = 0;
                }
                else
                    chordSince = -1;
            }
            XsdkPlatform.RunJobs();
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
                    return 1;
                }
                inFlight = false;
                WaitMicroseconds += (long)Stopwatch.GetElapsedTime(jobsDone).TotalMicroseconds;
            }
            // A held splash (SplashScreen.Hold) stays on screen: nothing renders until the app dismisses it, but while
            // XAM may be showing a toast, frames of the splash alone, so that it moves (Guide.KeepsPresenting).
            if (!SplashScreen.Rendering(Now) && !(Guide.KeepsPresenting && SplashScreen.ShowAloneWhileHeld()))
            {
                gpu.WaitForVblank();
                continue;
            }
            // One frame a vblank, drawn or not.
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
            if (!firstPresented && Presented > 0)
            {
                firstPresented = true;
                Mark("first frame presented");
                FirstPresented?.Invoke();
            }
        }
        if (inFlight)
            renderer.End();
        // A player still open is closed, so adkmedia.dll's threads have ended before the host does.
        MediaPlayer.CloseOpen();
        return exitCode.Value;
    }
}
