// VideoApp's view: opens the clip off the UI thread, shows it in the VideoView, and takes the controller's buttons. Its
// layout is in MainView.Layout.cs.
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Adk360.Input;
using Adk360.Platform;
using Avalonia.Controls;
using Avalonia;

namespace VideoApp;

sealed partial class MainView : UserControl
{
    static readonly string ClipPath = Path.Combine(AppContext.BaseDirectory, "Assets", "clip.mp4");

    MediaPlayer player;
    // With "play <file>": the file, and when its status was logged last.
    readonly string playPath;
    double loggedAt;
    bool playOnceDrawn;
    readonly bool loop;
    readonly float[] bands = new float[BarCount];
    readonly double[] heights = new double[BarCount];
    double barsAt;

    public MainView(double seconds, string play = null, bool loop = false)
    {
        this.loop = loop;
        playPath = play == null ? null : Path.Combine(AppContext.BaseDirectory, play);
        InitializeLayout();
        XboxApp.Frame += ShowStatus;
        AddHandler(GamePad.ButtonDownEvent, (object _, GamePadButtonEventArgs e) =>
        {
            if (player == null)
                return;
            switch (e.Button)
            {
                case GamePadButton.A when player.State == MediaState.Playing:
                    player.Pause();
                    break;
                case GamePadButton.A:
                    if (player.State == MediaState.Ended)
                        player.Seek(TimeSpan.Zero);
                    player.Play();
                    break;
                case GamePadButton.LeftShoulder:
                    player.Seek(player.Position - TimeSpan.FromSeconds(1));
                    break;
                case GamePadButton.RightShoulder:
                    player.Seek(player.Position + TimeSpan.FromSeconds(1));
                    break;
                case GamePadButton.Y when player.SubtitleTracks.Count > 0:
                    // The next track, and after the last none (-1).
                    player.SubtitleTrack = player.SubtitleTrack + 1 < player.SubtitleTracks.Count ? player.SubtitleTrack + 1 : -1;
                    break;
                case GamePadButton.X:
                    player.Seek(TimeSpan.Zero);
                    player.Play();
                    break;
            }
        });

        // In the XAML previewer and adk360-preview: what the clip's line says once it's open, and nothing played (there's
        // no MediaPlayer on the PC).
        if (Design.IsDesignMode)
        {
            title.Text = "clip.mp4: 854x480, 30 fps, 2 channels at 48000 Hz (h264, aac)";
            status.Text = "Playing  0:01.2 of 0:05.0    frames 36 shown, 0 late    audio 57 played, 0 silent";
        }
        else if (seconds > 0)
            Checks.Run(seconds, Check);
        else
            _ = Open(play: true);
    }

    async Task Open(bool play)
    {
        try
        {
            string path = playPath ?? ClipPath;
            // The subtitles beside the video (clip.srt), if there are any; a file that isn't there is left out.
            Show(await MediaPlayer.OpenAsync(path, new MediaOptions { SubtitleFiles = new[] { Path.ChangeExtension(path, ".srt") } }));
            playOnceDrawn = play;
        }
        catch (MediaException e)
        {
            title.Text = "Can't play the clip: " + e.Message;
            if (playPath != null)
            {
                Console.WriteLine("VideoApp: " + title.Text);
                XboxApp.Exit(1);
            }
        }
    }

    void Show(MediaPlayer opened)
    {
        player = opened;
        video.Player = opened;
        if (loop)
            opened.Ended += () =>
            {
                opened.Seek(TimeSpan.Zero);
                opened.Play();
            };
        // Subtitles start off.
        if (opened.SubtitleTracks.Count > 0)
            opened.SubtitleTrack = 0;
        title.Text = $"{Path.GetFileName(playPath ?? ClipPath)}: {opened.Width}x{opened.Height}, {opened.FrameRate:0.##} fps, {opened.AudioChannels} channels at {opened.AudioRate} Hz ({opened.Codecs})";
    }

    void ShowStatus()
    {
        // The console would dim the screen after a few minutes without a button. Set each frame, so it's let go however the
        // player stops, closed too, which raises no StateChanged; setting what's set already does nothing.
        ScreenSaver.Suppressed = player?.State == MediaState.Playing;
        if (player == null)
            return;
        ShowSpectrum();
        // Once the app's first frame is on the screen, not before: while the app starts, decoding would take the CPU
        // from it, and the clip's first seconds would go by behind the splash screen.
        if (playOnceDrawn && XboxApp.Presented > 0)
        {
            playOnceDrawn = false;
            player.Play();
        }
        MediaStats s;
        try
        {
            s = player.Stats;
        }
        catch (ObjectDisposedException)
        {
            return;
        }
        status.Text = $"{player.State}  {player.Position:m\\:ss\\.f} of {player.Duration:m\\:ss\\.f}    " +
            $"frames {s.FramesShown} shown, {s.FramesDropped} late    audio {s.AudioFramesPlayed} played, {s.AudioFramesSilent} silent";
        if (playPath != null && (XboxApp.Now - loggedAt > 2000 || player.State == MediaState.Ended))
        {
            if (loggedAt == 0)
                Console.WriteLine("VideoApp: " + title.Text);
            loggedAt = XboxApp.Now;
            var d = player.Details();
            string Get(string key) => d.TryGetValue(key, out string value) ? value : "?";
            Console.WriteLine($"VideoApp: {status.Text}; {s.FramesDecoded} decoded, skipping level {Get("skip")}, " +
                $"{Get("video_queue_bytes")} bytes of video queued, {Get("clock_ms")} ms on the clock and {Get("shown_ms")} shown, decoded on the {Get("decoder").ToUpperInvariant()}, {Get("free_bytes")} bytes free; " +
                $"{XboxApp.Frames} frames drawn, {XboxApp.Presented} presented");
            if (player.State == MediaState.Ended)
                XboxApp.Exit(0);
        }
    }

    // The sound's spectrum as it's heard: each bar up at once and down slowly. A bar is scaled, not made higher, so nothing is
    // laid out again each frame.
    void ShowSpectrum()
    {
        double now = XboxApp.Now, fall = (now - barsAt) / 1000 * 1.5;
        barsAt = now;
        player.GetSpectrum(bands);      // zeros while paused
        for (int i = 0; i < bars.Length; i++)
        {
            heights[i] = Math.Max(bands[i], heights[i] - fall);
            bars[i].ScaleY = Math.Max(0.03, heights[i]);
        }
    }

    // The red square in the clip's top left corner, from the newest frame as the player hands it out (BGRA, or planes
    // when the view converts on the GPU): whether its middle is red, and the pixel.
    unsafe (bool red, string pixel) Corner()
    {
        bool red = false;
        string pixel = "no frame";
        if (video.ConvertsOnGpu)
            player.CopyPlanes(-1, p =>
            {
                byte y = ((byte*)p.Y)[32 * p.StrideY + 32], u = ((byte*)p.U)[16 * p.StrideU + 16], v = ((byte*)p.V)[16 * p.StrideV + 16];
                pixel = $"Y {y} U {u} V {v}, BT.{p.Matrix}, {(p.FullRange ? "full" : "video")} range";
                // Red is Y 81, U 90, V 240 in BT.601's video range.
                red = v > 200 && u < 128 && y < 128;
            });
        else
            player.CopyFrame(-1, (pixels, width, height, pitch, number) =>
            {
                byte* at = (byte*)pixels + 32 * pitch + 32 * 4;
                pixel = $"B {at[0]} G {at[1]} R {at[2]} A {at[3]}";
                red = at[2] > 200 && at[1] < 60 && at[0] < 60;
            });
        return (red, pixel);
    }

    // The same corner as drawn on the screen, read back from the GPU's next frame (XsdkGpu.CaptureNext): with planes,
    // what the GPU's conversion made of it. Null when the app draws without a GPU or no frame was read back.
    async Task<(bool red, string pixel)?> ScreenCorner()
    {
        XsdkGpu gpu = XboxApp.Gpu;
        TopLevel top = TopLevel.GetTopLevel(video);
        if (gpu == null || top == null)
            return null;
        Size room = video.Bounds.Size;
        double scale = Math.Min(room.Width / player.Width, room.Height / player.Height);
        var at = new Point((room.Width - player.Width * scale) / 2 + 32.5 * scale,
            (room.Height - player.Height * scale) / 2 + 32.5 * scale);
        Point? onScreen = video.TranslatePoint(at, top);
        if (onScreen == null)
            return null;
        int x = (int)(onScreen.Value.X * top.RenderScaling), y = (int)(onScreen.Value.Y * top.RenderScaling);
        var pixels = new byte[gpu.Width * gpu.Height * 4];
        gpu.CaptureDone = false;
        gpu.CaptureNext = pixels;
        // The status line changes each frame, so a frame is drawn and read back.
        if (!await Checks.Until(() => gpu.CaptureDone, 2000))
            return null;
        int i = (y * gpu.Width + x) * 4;
        return (pixels[i + 2] > 200 && pixels[i + 1] < 60 && pixels[i] < 60,
            $"at {x},{y} of {gpu.Width}x{gpu.Height}: B {pixels[i]} G {pixels[i + 1]} R {pixels[i + 2]}");
    }

    async Task Check()
    {
        try
        {
            using var missing = MediaPlayer.Open(Path.Combine(AppContext.BaseDirectory, "Assets", "none.mp4"));
            Checks.Check("a missing file doesn't open", false, "it opened");
        }
        catch (MediaException e)
        {
            Checks.Check("a missing file doesn't open", true, e.Message);
        }

        double started = XboxApp.Now;
        await Open(play: false);
        Checks.Check("the clip opens", player != null, $"{XboxApp.Now - started:0} ms: {title.Text}");
        if (player == null)
            return;
        Checks.Check("its streams", player.Width == 854 && player.Height == 480 && player.AudioChannels == 2 &&
            player.AudioRate == 48000 && player.Codecs.StartsWith("h264 aac") &&
            Math.Abs((player.Duration ?? TimeSpan.Zero).TotalMilliseconds - 5000) < 100, title.Text);
        try
        {
            using var second = MediaPlayer.Open(ClipPath);
            Checks.Check("a second player is refused while one is open", false, "it opened");
        }
        catch (MediaException e)
        {
            Checks.Check("a second player is refused while one is open", true, e.Message);
        }

        bool first = await Checks.Until(() => video.FramesCopied > 0, 3000);
        Checks.Check("paused at the start, the first frame shows", first, $"{video.FramesCopied} copied");
        var (red, pixel) = Corner();
        Checks.Check(video.ConvertsOnGpu ? "the red corner comes out red (planes)" : "the red corner comes out red (BGRA byte order)", red, pixel);
        var screen = await ScreenCorner();
        if (screen != null)
            Checks.Check(video.ConvertsOnGpu ? "on the screen, the red corner is red (converted on the GPU)" : "on the screen, the red corner is red",
                screen.Value.red, screen.Value.pixel);

        player.Play();
        double playFrom = XboxApp.Now;
        int framesBefore = video.FramesCopied;
        // Skia's flush and submit for each frame presented while it plays: mostly the planes' uploads.
        long flushUs = 0, flushMaxUs = 0;
        int flushes = 0, presented = XboxApp.Presented;
        void TimeFlush()
        {
            if (XboxApp.Gpu == null || XboxApp.Presented == presented)
                return;
            presented = XboxApp.Presented;
            flushUs += XboxApp.Gpu.FlushUs;
            flushMaxUs = Math.Max(flushMaxUs, XboxApp.Gpu.FlushUs);
            flushes++;
        }
        XboxApp.Frame += TimeFlush;
        // Not longer: in xenia, while code is still compiled, a wait can take twice its time, and the clip has 5 seconds.
        await Checks.Wait(1000);
        XboxApp.Frame -= TimeFlush;
        if (flushes > 0)
            Console.WriteLine($"VideoApp: playing, Skia's flush {flushUs / flushes / 1000.0:0.0} ms a frame on average, " +
                $"{flushMaxUs / 1000.0:0.0} at most, over {flushes} frames presented");
        double played = XboxApp.Now - playFrom, position = player.Position.TotalMilliseconds;
        var stats = player.Stats;
        Checks.Check("playing, the position follows the time", Math.Abs(position - played) < 400,
            $"{position:0} ms after {played:0} ms");
        Checks.Check("playing, frames are shown", video.FramesCopied - framesBefore >= 20 && player.State == MediaState.Playing,
            $"{video.FramesCopied - framesBefore} copied, {stats}");
        Checks.Check("playing, the subtitle of the moment shows", player.SubtitleText == "Subtitles from clip.srt", $"'{player.SubtitleText}'");
        Checks.Check("playing, the spectrum has the sound in it", bands.Max() > 0.1, $"loudest band {bands.Max():0.00}, level {player.Level:0.000}");
        Checks.Check("playing, the screen is kept from dimming", ScreenSaver.Suppressed);
        Checks.Check("playing, the audio plays", stats.AudioFramesPlayed > 100, $"{stats.AudioFramesPlayed} frames played, {stats.AudioFramesSilent} silent");

        player.Pause();
        await Checks.Wait(100);
        double pausedAt = player.Position.TotalMilliseconds;
        await Checks.Wait(600);
        Checks.Check("paused, the position holds", Math.Abs(player.Position.TotalMilliseconds - pausedAt) < 20 && player.State == MediaState.Paused,
            $"{pausedAt:0} then {player.Position.TotalMilliseconds:0} ms");

        int beforeSeek = video.FramesCopied;
        player.Seek(TimeSpan.FromMilliseconds(1000));
        bool seekFrame = await Checks.Until(() => video.FramesCopied > beforeSeek, 2000);
        Checks.Check("paused, a seek shows the frame there", seekFrame && Math.Abs(player.Position.TotalMilliseconds - 1000) < 50,
            $"at {player.Position.TotalMilliseconds:0} ms");

        bool ended = false;
        player.Ended += () => ended = true;
        player.Seek(TimeSpan.FromMilliseconds(4000));
        player.Play();
        bool reached = await Checks.Until(() => ended, 3000);
        Checks.Check("played on from 4 s, it ends", reached && player.State == MediaState.Ended,
            $"{player.State} at {player.Position.TotalMilliseconds:0} ms");

        player.Seek(TimeSpan.Zero);
        player.Play();
        await Checks.Wait(500);
        Checks.Check("after the end, it plays again from the start", player.State == MediaState.Playing && player.Position.TotalMilliseconds > 200,
            $"{player.State} at {player.Position.TotalMilliseconds:0} ms");

        // Closing while it plays, then opening again, a few times over; the native heap, with each player closed.
        int reopened = 0;
        var heap = new int[5];
        // The heap with a player open, so the check shows it counts FFmpeg's memory at all.
        int heapOpen = MediaPlayer.NativeHeapKB;
        for (int i = 0; i < 5; i++)
        {
            player.Dispose();
            video.Player = null;
            player = null;
            heap[i] = MediaPlayer.NativeHeapKB;
            await Open(play: true);
            if (player == null)
                break;
            await Checks.Wait(300 + 100 * i);
            if (player.State == MediaState.Playing && player.Position.TotalMilliseconds > 100)
                reopened++;
        }
        Checks.Check("closed while playing and opened again, 5 times", reopened == 5, $"{reopened} played");
        player?.Dispose();
        player = null;
        video.Player = null;
        Checks.Check("closing gives the native heap back", heapOpen > 1024 && heap[4] - heap[1] < 1024,
            $"KB in use with one open: {heapOpen}; with none open: {string.Join(", ", heap)}, then {MediaPlayer.NativeHeapKB}");

        // A clip without sound: the video keeps time by the clock alone.
        try
        {
            player = MediaPlayer.Open(Path.Combine(AppContext.BaseDirectory, "Assets", "silent.mp4"));
            video.Player = player;
            bool silentEnded = false;
            player.Ended += () => silentEnded = true;
            int copied = video.FramesCopied;
            player.Play();
            double from = XboxApp.Now;
            await Checks.Wait(1000);
            double at = player.Position.TotalMilliseconds, waited = XboxApp.Now - from;
            Checks.Check("without sound, the position follows the time", player.AudioChannels == 0 && Math.Abs(at - waited) < 300,
                $"{at:0} ms after {waited:0} ms, {video.FramesCopied - copied} frames copied");
            bool done = await Checks.Until(() => silentEnded, 2500);
            Checks.Check("without sound, it ends", done, $"{player.State} at {player.Position.TotalMilliseconds:0} ms");
        }
        catch (MediaException e)
        {
            Checks.Check("a clip without sound plays", false, e.Message);
        }
        player?.Dispose();
        player = null;
        video.Player = null;
    }
}
