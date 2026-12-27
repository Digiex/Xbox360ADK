// GuideApp: the console's own dialogs over the app, its language, its clock, and starting the app again. Guide.ShowMessageBoxAsync and Guide.ShowKeyboardAsync open XAM's
// message box and keyboard; OverlayDialog, for comparison, is drawn by the app itself.
//
// The view is MainView.cs, its layout MainView.Layout.cs. An argument, a number of seconds, runs a short check
// instead, logs PASS or FAIL for each step, and ends: dotnet run -c Release -p:Adk360Arguments=20.
using System;
using System.Globalization;
using System.Threading.Tasks;
using Adk360.Controls;
using Adk360.Input;
using Adk360.Platform;
using Avalonia;
using Avalonia.Threading;

namespace GuideApp;

public class App : Application
{
    public override void Initialize() => Styles.Add(new XboxTheme());
}

public static class Program
{
    public static int Main(string[] args)
    {
        double seconds = args.Length > 0 ? double.Parse(args[0], CultureInfo.InvariantCulture) : 0;
        return XboxApp.Run<App>(() => new MainView(seconds));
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
        Console.WriteLine($"GuideApp: {(ok ? "PASS" : "FAIL")} {what}{(detail.Length > 0 ? ": " + detail : "")}");
    }

    public static void Press(GamePadButton button) =>
        GamePadInput.Target(XboxApp.Window)?.RaiseEvent(new GamePadButtonEventArgs(GamePad.ButtonDownEvent, button, false));

    public static Task Wait(double ms)
    {
        var done = new TaskCompletionSource();
        DispatcherTimer.RunOnce(() => done.SetResult(), TimeSpan.FromMilliseconds(ms));
        return done.Task;
    }

    // Runs the steps, then waits out the seconds given and ends the app.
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
            Console.WriteLine($"GuideApp: {passed} of {run} passed; {XboxApp.Frames} frames, {XboxApp.Presented} presented");
            double left = seconds * 1000 - (DateTime.UtcNow - start).TotalMilliseconds;
            if (left > 0)
                await Wait(left);
            XboxApp.Exit(passed == run ? 0 : 1);
        }, DispatcherPriority.Background);
    }
}
