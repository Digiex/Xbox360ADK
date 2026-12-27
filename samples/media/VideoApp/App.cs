// VideoApp: a video with its sound. MediaPlayer plays Assets/clip.mp4 (H.264 and AAC, 854x480, 5 seconds) through
// FFmpeg, and a VideoView shows it, with the subtitles of clip.srt and the
// sound's spectrum under it. A plays and pauses, the shoulder buttons seek back and on 1 second, X starts over, Y turns the subtitles off and on.
//
// It needs adkmedia.dll, which tools\Build-MediaDll.ps1 builds and the project's Adk360Media puts beside default.xex.
// The view is MainView.cs, its layout MainView.Layout.cs. An argument, a number of seconds, runs a
// short check instead, logs PASS or FAIL for each step, and ends: dotnet run -c Release
// -p:Adk360Arguments=30.
using System;
using System.Globalization;
using System.Threading.Tasks;
using Adk360.Controls;
using Adk360.Platform;
using Avalonia;
using Avalonia.Threading;

namespace VideoApp;

public class App : Application
{
    public override void Initialize() => Styles.Add(new XboxTheme());
}

public static class Program
{
    public static int Main(string[] args)
    {
        // "play <file>": plays a file from the package's folder, logs how it plays every 2 seconds and ends with it.
        if (args.Length > 1 && args[0] == "play")
            return XboxApp.Run<App>(() => new MainView(0, args[1]));
        // "loop": the clip over and over, for the documentation's picture.
        if (args.Length > 0 && args[0] == "loop")
            return XboxApp.Run<App>(() => new MainView(0, loop: true));
        double seconds = args.Length > 0 ? double.Parse(args[0], CultureInfo.InvariantCulture) : 0;
        return XboxApp.Run<App>(() => new MainView(seconds));
    }
}

// The check an argument asks for: steps logged PASS or FAIL.
static class Checks
{
    static int passed, run;

    public static void Check(string what, bool ok, string detail = "")
    {
        run++;
        passed += ok ? 1 : 0;
        Console.WriteLine($"VideoApp: {(ok ? "PASS" : "FAIL")} {what}{(detail.Length > 0 ? ": " + detail : "")}");
    }

    public static Task Wait(double ms)
    {
        var done = new TaskCompletionSource();
        DispatcherTimer.RunOnce(() => done.SetResult(), TimeSpan.FromMilliseconds(ms));
        return done.Task;
    }

    // Waits, a frame at a time, until done says so or ms have gone by; whether it did.
    public static async Task<bool> Until(Func<bool> done, double ms)
    {
        double end = XboxApp.Now + ms;
        while (!done())
        {
            if (XboxApp.Now > end)
                return false;
            await Wait(16);
        }
        return true;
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
            Console.WriteLine($"VideoApp: {passed} of {run} passed; {XboxApp.Frames} frames, {XboxApp.Presented} presented");
            double left = seconds * 1000 - (DateTime.UtcNow - start).TotalMilliseconds;
            if (left > 0)
                await Wait(left);
            XboxApp.Exit(passed == run ? 0 : 1);
        }, DispatcherPriority.Background);
    }
}
