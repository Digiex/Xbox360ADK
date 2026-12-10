// Starfall: catch the falling stars, dodge the rocks. Game.cs is the game itself, moved on once a frame; MainView draws
// it with Avalonia's shapes, moved by transforms, its HUD and screens in MainView.axaml bound to the game. The sounds
// are made in code (Sounds.cs). The left stick or the D-pad steers, A starts, Start pauses.
//
// An argument, a number of seconds, runs a short check instead, logs PASS or FAIL for each step, and ends. "demo" has
// the game play itself (Autopilot in MainView): dotnet run -c Release -p:Adk360Arguments=demo.
using System;
using System.Globalization;
using System.Threading.Tasks;
using Adk360.Input;
using Adk360.Platform;
using Avalonia;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;

namespace StarfallApp;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);
}

public static class Program
{
    public static int Main(string[] args)
    {
        bool demo = args.Length > 0 && args[0] == "demo";
        double seconds = args.Length > 0 && !demo ? double.Parse(args[0], CultureInfo.InvariantCulture) : 0;
        return XboxApp.Run<App>(() => new MainView(seconds, demo));
    }
}

// The check an argument asks for: steps logged PASS or FAIL, the controller's presses raised in code.
static class Checks
{
    static int passed, run;

    public static void Check(string what, bool ok, string detail = "")
    {
        run++;
        passed += ok ? 1 : 0;
        Console.WriteLine($"StarfallApp: {(ok ? "PASS" : "FAIL")} {what}{(detail.Length > 0 ? ": " + detail : "")}");
    }

    public static void Press(GamePadButton button) =>
        GamePadInput.Target(XboxApp.Window)?.RaiseEvent(new GamePadButtonEventArgs(GamePad.ButtonDownEvent, button, false));

    public static void Stick(double x) =>
        GamePadInput.Target(XboxApp.Window)?.RaiseEvent(new GamePadThumbStickMovedEventArgs(GamePadSide.Left, x, 0));

    public static Task Wait(double ms)
    {
        var done = new TaskCompletionSource();
        DispatcherTimer.RunOnce(() => done.SetResult(), TimeSpan.FromMilliseconds(ms));
        return done.Task;
    }

    /// <summary>Waits, up to a time, for something to come true; true if it did.</summary>
    public static async Task<bool> Until(Func<bool> condition, double ms)
    {
        var start = DateTime.UtcNow;
        while (!condition())
        {
            if ((DateTime.UtcNow - start).TotalMilliseconds > ms)
                return false;
            await Wait(50);
        }
        return true;
    }

    public static void Run(double seconds, Func<Task> steps)
    {
        Dispatcher.UIThread.Post(async () =>
        {
            var start = DateTime.UtcNow;
            try
            {
                await Wait(1000);
                await steps();
            }
            catch (Exception e)
            {
                Check("the check ran", false, e.ToString());
            }
            Console.WriteLine($"StarfallApp: {passed} of {run} passed; {XboxApp.Frames} frames, {XboxApp.Presented} presented");
            double left = seconds * 1000 - (DateTime.UtcNow - start).TotalMilliseconds;
            if (left > 0)
                await Wait(left);
            XboxApp.Exit(passed == run ? 0 : 1);
        }, DispatcherPriority.Background);
    }
}
