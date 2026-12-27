#pragma warning disable CS0618 // Bitmap.Save with a quality
// The kit's own MediaPlayer, VideoView and ScreenSaver on Windows, over adkmedia.dll built for it (build.sh), with
// Avalonia's headless platform: what they say, and pictures of the view to look at.
//
//   dotnet run -c Release -- FILES SHOTS
//
// FILES is the folder of files run.py made; the pictures go to SHOTS. docs/media.md, "Trying it on a PC".
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using Adk360.Controls;
using Adk360.Platform;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Threading;

class App : Application { }
static class P
{
    static int failed;
    static void Check(bool ok, string what, object more = null) { Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}  {more}"); if (!ok) failed++; }
    static FieldInfo frame = typeof(XboxApp).GetField("Frame", BindingFlags.NonPublic | BindingFlags.Static);
    static Window window; static string files, shots;
    static async Task Run(int ms, Action each = null)
    {
        var w = Stopwatch.StartNew();
        while (w.ElapsedMilliseconds < ms)
        {
            ((Action)frame.GetValue(null))?.Invoke(); each?.Invoke();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            await Task.Delay(10);
        }
    }
    static void Shot(string name)
    {
        Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
        using var f = window.CaptureRenderedFrame(); f?.Save(Path.Combine(shots, name + ".png"), (int?)null);
    }
    [STAThread]
    static int Main(string[] a)
    {
        files = a[0] + "\\"; shots = a[1]; Directory.CreateDirectory(shots);
        NativeLibrary.SetDllImportResolver(typeof(MediaPlayer).Assembly, (n, asm, p) => n == "__Internal" ? NativeLibrary.Load(Path.Combine(AppContext.BaseDirectory, "adkmedia.dll")) : 0);
        AppBuilder.Configure<App>().UseSkia().UseHarfBuzz().WithInterFont().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
        var done = Test(); 
        done.ContinueWith(_ => Dispatcher.UIThread.Post(() => Dispatcher.UIThread.BeginInvokeShutdown(DispatcherPriority.Send)));
        Dispatcher.UIThread.MainLoop(CancellationToken.None);
        if (done.IsFaulted) { Console.WriteLine(done.Exception); failed++; }
        Console.WriteLine(failed == 0 ? "all passed" : $"{failed} failed");
        return failed;
    }
    static async Task Test()
    {
        ScreenSaver.Suppressed = true; Check(ScreenSaver.Suppressed, "ScreenSaver off the console"); ScreenSaver.Suppressed = false;
        var view = new VideoView();
        window = new Window { Width = 1280, Height = 720, Content = view, Background = Brushes.Black }; window.Show();
        // many.mkv
        var p = await MediaPlayer.OpenAsync(files + "many.mkv", new MediaOptions { PreferredLanguages = ["fi", "en"],
            SubtitleFiles = [files + "latin.fi.srt", files + "nothing.srt"] });
        Check(Dispatcher.UIThread.CheckAccess(), "back on the UI thread");
        foreach (var t in p.AudioTracks.Concat(p.SubtitleTracks)) Console.WriteLine("     " + t);
        Check(p.AudioTracks.Count == 3 && p.AudioTrack == 1 && p.SubtitleTracks.Count == 5 && p.SubtitleTrack == 2, "tracks");
        Check(Math.Abs(p.AspectRatio - 640 / 352.0) < 1e-6, "aspect", p.AspectRatio);
        view.Player = p; p.SubtitleTrack = 0; p.Play();
        int changes = 0; MediaSubtitle last = null; var seen = new List<string>();
        Action watch = () => { if (p.Subtitle != last) { last = p.Subtitle; changes++; seen.Add($"{p.Position.TotalMilliseconds:0} {p.SubtitleText.Replace('\n', '|')}"); } };
        await Run(1600, watch); Shot("text");
        Check(p.SubtitleText == "First line\nand second" && p.Subtitle.Italics.SequenceEqual(new[] { (15, 6) }), "text and italics", p.SubtitleText.Replace('\n', '|'));
        view.SubtitleBottomMargin = 200; await Run(100, watch); Shot("margin"); view.SubtitleBottomMargin = 0;
        await Run(1800, watch); Check(p.SubtitleText == "" && p.Subtitle == null, "gone"); Check(changes == 2, "two changes", string.Join("; ", seen));
        p.SubtitleTrack = 1; p.Seek(TimeSpan.FromSeconds(2.2)); await Run(500); Shot("two"); Console.WriteLine("     " + p.SubtitleText.Replace('\n', '|'));
        p.SubtitleTrack = 3; p.Seek(TimeSpan.FromSeconds(0.2)); await Run(500); Shot("picture"); Check(p.Subtitle?.IsPicture == true, "picture", p.Subtitle?.CanvasWidth);
        view.SubtitleBottomMargin = 200; await Run(100); Shot("picture-margin"); view.SubtitleBottomMargin = 0;
        p.SubtitleTrack = 4; await Run(300); await Run(900); Check(p.SubtitleText == "Hämärä “yö”", "a file", p.SubtitleText); Shot("file");
        var bands = new float[24]; int Highest() => Array.IndexOf(bands, bands.Max());
        Check(p.GetSpectrum(bands) && Highest() is >= 11 and <= 12 && p.Level is > 0.08 and < 0.1, "the spectrum of an 880 Hz sine", $"{Highest()} {p.Level:0.000}");
        p.Volume = 0; await Run(100); Check(p.Level > 0.08, "before the volume", p.Level); p.Volume = 1;
        p.Pause(); await Run(200); Check(!p.GetSpectrum(bands) && bands.All(b => b == 0) && p.Level == 0, "none paused"); p.Play(); await Run(100);
        p.AudioTrack = 2; Check(p.AudioTrack == 2, "audio track"); 
        try { p.AudioTrack = 3; Check(false, "range"); } catch (ArgumentOutOfRangeException) { Check(true, "range"); }
        p.SubtitleTrack = -1; await Run(50); Check(p.SubtitleText == "" && p.SubtitleTrack == -1, "off"); Shot("off");
        try { await MediaPlayer.OpenAsync(files + "text.mp4"); Check(false, "busy"); } catch (MediaException e) { Check(e.Error == -16, "busy", e.Message); }
        var stats = p.Stats; Check(stats.FramesDropped == 0, "no frame dropped", stats);
        p.Dispose(); p.Dispose(); Check(p.SubtitleText == "" && p.AudioTrack == -1 && !p.GetSpectrum(bands) && p.Level == 0, "disposed");
        // aspect
        p = await MediaPlayer.OpenAsync(files + "change.ts"); view.Player = p; p.Play(); await Run(500); Check(Math.Abs(p.AspectRatio - 16 / 9.0) < 1e-6, "16:9", p.AspectRatio); Shot("wide");
        await Run(4500); Check(Math.Abs(p.AspectRatio - 4 / 3.0) < 1e-6, "then 4:3", p.AspectRatio); Shot("narrow"); p.Dispose();
        var panel = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal }; var small = new VideoView(); panel.Children.Add(small); window.Content = panel;
        p = await MediaPlayer.OpenAsync(files + "wide.ts"); small.Player = p; await Run(100); Check(Math.Abs(small.Bounds.Width - 1024) < 1, "asks for 1024x576", small.Bounds); p.Dispose();
        // protected
        foreach (var f in new[] { "protected.mp4", "protected.wmv" })
            try { await MediaPlayer.OpenAsync(files + f); Check(false, f); } catch (MediaException e) { Check(e.IsProtected, f, e.Message); }
        // a dead server
        var silent = new TcpListener(IPAddress.Loopback, 0); silent.Start(); string url = $"http://127.0.0.1:{((IPEndPoint)silent.LocalEndpoint).Port}/a.mp4";
        var cts = new CancellationTokenSource(400); var w = Stopwatch.StartNew();
        try { await MediaPlayer.OpenAsync(url, new MediaOptions(), cts.Token); Check(false, "cancel"); } catch (OperationCanceledException) { Check(w.ElapsedMilliseconds < 600, "cancelled", w.ElapsedMilliseconds); }
        w.Restart(); p = await MediaPlayer.OpenAsync(files + "text.mp4"); Check(w.ElapsedMilliseconds < 500, "another opens at once", w.ElapsedMilliseconds); p.Dispose();
        w.Restart();
        try { await MediaPlayer.OpenAsync(url, new MediaOptions { Timeout = TimeSpan.FromSeconds(1) }); Check(false, "timeout"); } catch (MediaException e) { Check(w.ElapsedMilliseconds < 5000, "timed out", $"{w.ElapsedMilliseconds} {e.Message}"); }
        // the app's fetch, with a subtitle by it
        int fetches = 0;
        void Fetch(MediaFetch f) { Interlocked.Increment(ref fetches); byte[] b = File.ReadAllBytes(files + f.Url.Split('/')[^1]); f.Start(b.Length); f.Write(b.AsSpan((int)f.Offset)); }
        p = await MediaPlayer.OpenAsync("https://x/many.mkv", Fetch, new MediaOptions { SubtitleFiles = ["https://x/latin.fi.srt"], PreferredLanguages = ["en"] });
        view = new VideoView { Player = p }; window.Content = view; p.SubtitleTrack = 4; p.Play(); await Run(1500); Check(p.SubtitleText == "Hämärä “yö”" && p.State == MediaState.Playing, "fetched", fetches); p.Dispose();
        p = await MediaPlayer.OpenAsync("https://x/text.mp4", Fetch, new MediaOptions { SubtitleFiles = [files + "latin.fi.srt"] });
        Check(p.SubtitleTracks[^1].Title == "latin.fi.srt", "a subtitle file from the disk beside fetched media"); p.Dispose();
        p = await Task.Run(() => MediaPlayer.Open("https://x/text.mp4", Fetch)); Check(p.Width == 640, "the old overload"); p.Dispose();
        cts = new CancellationTokenSource(300); bool gone = false; w.Restart();
        try { await MediaPlayer.OpenAsync("https://x/never", f => { f.Cancelled.WaitHandle.WaitOne(); gone = true; }, null, cts.Token); Check(false, "fetch cancel"); } catch (OperationCanceledException) { await Task.Delay(300); Check(gone, "a fetch cancelled with its open", w.ElapsedMilliseconds); }
        try { await MediaPlayer.OpenAsync(files + "nothing.mp4"); } catch (MediaException e) { Check(!e.IsProtected, "missing", e.Message); }
    }
}
