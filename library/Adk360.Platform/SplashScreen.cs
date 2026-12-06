// The app's splash screen: the host puts the package's splash.raw (SplashScreenImage.png beside the project), or
// vulkan4xenon's logo without one, up as the app starts, and the app's first frame takes it down. By default that
// first frame comes as soon as XboxApp.Run has the window. An app with more to load holds the splash instead, as
// Silverdash keeps its splash up until it's ready:
//
//     SplashScreen.Hold();                        // before XboxApp.Run
//     ...
//     SplashScreen.Dismiss();                     // once the first screen has what it shows
//
// or SplashScreen.Hold(LoadAsync()) to dismiss it when a task ends. While the splash is held, Run keeps running the
// dispatcher's jobs (input, layout, the app's own work, timers) once a vblank, but renders and presents nothing, so
// the console keeps showing the splash and the GPU draws nothing. The first frame after Dismiss replaces the splash.
using System;
using System.Threading.Tasks;
using Avalonia.Threading;

namespace Adk360.Platform;

public static class SplashScreen
{
    static volatile bool held;
    static double heldUntil;

    // Whether the splash is being held: Run renders nothing until Dismiss.
    public static bool IsHeld => held;

    // Raised on the UI thread when a held splash is dismissed, just before the app's first frame is rendered.
    public static event Action Dismissed;

    // Keeps the splash up past the app's first frame, until Dismiss. maxSeconds above 0 dismisses it after that long
    // from the start, in case the app never does. Called before XboxApp.Run: once the app shows frames, the splash is
    // gone.
    public static void Hold(double maxSeconds = 0)
    {
        if (XboxApp.Window != null)
            throw new InvalidOperationException("SplashScreen.Hold comes before XboxApp.Run: the splash is gone once the app shows a frame.");
        heldUntil = maxSeconds > 0 ? maxSeconds * 1000 : double.PositiveInfinity;
        held = true;
    }

    // Holds the splash until loading ends, then dismisses it (whether it ended well or not: the app shows its error).
    public static void Hold(Task loading, double maxSeconds = 0)
    {
        Hold(maxSeconds);
        loading.ContinueWith(_ => Dismiss(), TaskScheduler.Default);
    }

    // Lets the app's frames show: the next one replaces the splash. From any thread; again does nothing.
    public static void Dismiss() => held = false;

    // XboxApp.Run's check, once a frame: whether to render. Raises Dismissed the first frame after Dismiss.
    internal static bool Rendering(double now)
    {
        if (held && now >= heldUntil)
        {
            Console.WriteLine($"SplashScreen: dismissed after {now / 1000:0.0} s, the most Hold allowed");
            held = false;
        }
        if (held)
            return false;
        if (!double.IsNaN(heldUntil))
        {
            bool wasHeld = heldUntil != 0;
            heldUntil = double.NaN;
            if (wasHeld)
            {
                Console.WriteLine($"SplashScreen: dismissed at {now / 1000:0.0} s");
                Dispatcher.UIThread.VerifyAccess();
                Dismissed?.Invoke();
            }
        }
        return true;
    }
}
