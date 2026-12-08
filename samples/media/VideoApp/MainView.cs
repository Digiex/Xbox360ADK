// VideoApp's view: opens the clip off the UI thread, shows it in the VideoView, and takes the controller's buttons. Its
// layout is in MainView.Layout.cs.
using System;
using System.IO;
using System.Threading.Tasks;
using Adk360.Input;
using Adk360.Platform;
using Avalonia.Controls;

namespace VideoApp;

sealed partial class MainView : UserControl
{
    static readonly string ClipPath = Path.Combine(AppContext.BaseDirectory, "Assets", "clip.mp4");

    MediaPlayer player;

    public MainView(double seconds)
    {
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
                case GamePadButton.X:
                    player.Seek(TimeSpan.Zero);
                    player.Play();
                    break;
            }
        });

        if (seconds > 0)
            Checks.Run(seconds, Check);
        else
            _ = Open(play: true);
    }

    async Task Open(bool play)
    {
        try
        {
            Show(await MediaPlayer.OpenAsync(ClipPath));
            if (play)
                player.Play();
        }
        catch (MediaException e)
        {
            title.Text = "Can't play the clip: " + e.Message;
        }
    }

    void Show(MediaPlayer opened)
    {
        player = opened;
        video.Player = opened;
        title.Text = $"clip.mp4: {opened.Width}x{opened.Height}, {opened.FrameRate:0.##} fps, {opened.AudioChannels} channels at {opened.AudioRate} Hz ({opened.Codecs})";
    }

    void ShowStatus()
    {
        if (player == null)
            return;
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
    }

    // The red square in the clip's top left corner, from the newest frame: whether its middle is red, and the pixel.
    unsafe (bool red, string pixel) Corner()
    {
        bool red = false;
        string pixel = "no frame";
        player.CopyFrame(-1, (pixels, width, height, pitch, number) =>
        {
            byte* at = (byte*)pixels + 32 * pitch + 32 * 4;
            pixel = $"B {at[0]} G {at[1]} R {at[2]} A {at[3]}";
            red = at[2] > 200 && at[1] < 60 && at[0] < 60;
        });
        return (red, pixel);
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
        Checks.Check("the red corner comes out red (BGRA byte order)", red, pixel);

        player.Play();
        double playFrom = XboxApp.Now;
        int framesBefore = video.FramesCopied;
        await Checks.Wait(2000);
        double played = XboxApp.Now - playFrom, position = player.Position.TotalMilliseconds;
        var stats = player.Stats;
        Checks.Check("playing, the position follows the time", Math.Abs(position - played) < 400,
            $"{position:0} ms after {played:0} ms");
        Checks.Check("playing, frames are shown", video.FramesCopied - framesBefore >= 20 && player.State == MediaState.Playing,
            $"{video.FramesCopied - framesBefore} copied, {stats}");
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
