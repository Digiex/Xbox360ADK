// Plays a video or audio file, or an http:// URL, through the kit's native playback (native\adk_media.c, over
// FFmpeg): the sound through the console's audio, the pictures for a VideoView (Adk360.Controls) to show. Its runtime
// profile has to be made with media (tools\New-RuntimeProfile.ps1 -Media; docs/media.md); in any other, Open throws.
//
//     var player = await MediaPlayer.OpenAsync("Assets/clip.mp4");
//     video.Player = player;          // a VideoView in the layout
//     player.Ended += () => ...;
//     player.Play();
//     ...
//     player.Dispose();               // stops it; one player plays at a time
//
// The player decodes on threads of its own; what it does is read on the UI thread, once a frame (XboxApp.Frame), where
// its events are raised. Times are in milliseconds, as the native side keeps them.
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace Adk360.Platform;

public enum MediaState
{
    Paused = 1,
    Playing = 2,
    // Every stream played to its end; Seek and Play play again.
    Ended = 3,
    // Reading the file or the stream failed partway (a network error, a damaged file).
    Failed = 4,
}

public readonly record struct MediaStats(int FramesDecoded, int FramesShown, int FramesDropped, int AudioFramesQueued,
    int AudioFramesPlayed, int AudioFramesSilent, int VideoPacketsQueued, int AudioPacketsQueued);

public sealed class MediaException : Exception
{
    public int Error { get; }
    public MediaException(string message, int error) : base($"{message} (FFmpeg error {error})") => Error = error;
}

public sealed unsafe class MediaPlayer : IDisposable
{
    int id;
    MediaState lastState;

    // The duration, if the file says; the video's size (0 without video) and frame rate; the audio's channels and
    // rate (0 without audio); and the decoders' and the container's names ("h264 aac mov,mp4,m4a,3gp,3g2,mj2").
    public TimeSpan? Duration { get; }
    public int Width { get; }
    public int Height { get; }
    public double FrameRate { get; }
    public int AudioChannels { get; }
    public int AudioRate { get; }
    public string Codecs { get; }

    // Raised on the UI thread: the state changed (Play and Pause too); every stream played to its end; reading failed.
    public event Action<MediaState> StateChanged;
    public event Action Ended;
    public event Action Failed;

    MediaPlayer(int id)
    {
        this.id = id;
        int* info = stackalloc int[7];
        Check(adk_media_info(id, info), "reading the media's streams");
        Duration = info[0] < 0 ? null : TimeSpan.FromMilliseconds(info[0]);
        Width = info[1];
        Height = info[2];
        AudioChannels = info[3];
        AudioRate = info[4];
        FrameRate = info[6] == 0 ? 0 : (double)info[5] / info[6];
        byte* codecs = stackalloc byte[128];
        Codecs = adk_media_codecs(id, codecs, 128) == 0 ? Marshal.PtrToStringUTF8((nint)codecs) : "";
        lastState = MediaState.Paused;
        XboxApp.Frame += Poll;
    }

    // Opens a file (a path from the app's folder, such as "Assets/clip.mp4", or a whole one, such as "usb:/Videos/a.mkv")
    // or an http:// URL, paused at its start. Reading the start of it can take seconds, over the network more: OpenAsync
    // does it off the UI thread. Throws MediaException if it can't be played, or while another player is open.
    public static MediaPlayer Open(string pathOrUrl)
    {
        string target = pathOrUrl.Contains("://") ? pathOrUrl : Path.GetFullPath(pathOrUrl);
        int id;
        try
        {
            id = adk_media_open(target);
        }
        catch (EntryPointNotFoundException)
        {
            throw new MediaException("this app's runtime profile has no media playback: make it with tools\\New-RuntimeProfile.ps1 -Media", -38);
        }
        if (id <= 0)
            throw new MediaException(id == -16 ? "another MediaPlayer is open: dispose it first" : $"can't play {pathOrUrl}", id);
        return new MediaPlayer(id);
    }

    public static Task<MediaPlayer> OpenAsync(string pathOrUrl) => Task.Run(() => Open(pathOrUrl));

    public MediaState State { get; private set; } = MediaState.Paused;

    // Where it's playing: the audio's position where there is audio, else the clock the video goes by.
    public TimeSpan Position => TimeSpan.FromMilliseconds(id == 0 ? 0 : Math.Max(0, adk_media_position(id)));

    public void Play() => Check(adk_media_play(Live), "playing");
    public void Pause() => Check(adk_media_pause(Live), "pausing");

    // To the key frame at or before the time, then on from the time itself, playing or paused as it was.
    public void Seek(TimeSpan position) => Check(adk_media_seek(Live, (int)Math.Max(0, position.TotalMilliseconds)), "seeking");

    double volume = 1;
    // 0 to 1.
    public double Volume
    {
        get => volume;
        set
        {
            volume = Math.Clamp(value, 0, 1);
            Check(adk_media_set_volume(Live, (int)Math.Round(volume * 1000)), "setting the volume");
        }
    }

    public MediaStats Stats
    {
        get
        {
            int* s = stackalloc int[8];
            Check(adk_media_stats(Live, s), "reading the counts");
            return new MediaStats(s[0], s[1], s[2], s[3], s[4], s[5], s[6], s[7]);
        }
    }

    // The newest video frame, BGRA (Bgra8888's byte order), for as long as copy runs: copy gets its pixels, width,
    // height, bytes a row and number (from 1, one more each frame shown). False before the first frame, and when its
    // number is the one given (nothing new to copy).
    public bool CopyFrame(int lastNumber, Action<nint, int, int, int, int> copy)
    {
        if (id == 0)
            return false;
        byte* pixels;
        int* frame = stackalloc int[4];
        if (adk_media_lock_frame(id, &pixels, frame) != 1)
            return false;
        try
        {
            if (frame[3] == lastNumber)
                return false;
            copy((nint)pixels, frame[0], frame[1], frame[2], frame[3]);
            return true;
        }
        finally
        {
            adk_media_unlock_frame(id);
        }
    }

    void Poll()
    {
        if (id == 0)
            return;
        var state = (MediaState)adk_media_state(id);
        if (state == lastState)
            return;
        lastState = state;
        State = state;
        StateChanged?.Invoke(state);
        if (state == MediaState.Ended)
            Ended?.Invoke();
        else if (state == MediaState.Failed)
            Failed?.Invoke();
    }

    // The C library's heap in use, in KB (FFmpeg's memory among the rest), for a check that players give it back.
    public static int NativeHeapKB => adk_media_heap_kb();

    int Live => id != 0 ? id : throw new ObjectDisposedException(nameof(MediaPlayer));

    static void Check(int result, string what)
    {
        if (result < 0)
            throw new MediaException(what, result);
    }

    public void Dispose()
    {
        if (id == 0)
            return;
        XboxApp.Frame -= Poll;
        adk_media_close(id);
        id = 0;
    }

    [DllImport("__Internal")] static extern int adk_media_open([MarshalAs(UnmanagedType.LPUTF8Str)] string url);
    [DllImport("__Internal")] static extern int adk_media_info(int id, int* info);
    [DllImport("__Internal")] static extern int adk_media_codecs(int id, byte* buffer, int bytes);
    [DllImport("__Internal")] static extern int adk_media_play(int id);
    [DllImport("__Internal")] static extern int adk_media_pause(int id);
    [DllImport("__Internal")] static extern int adk_media_seek(int id, int ms);
    [DllImport("__Internal")] static extern int adk_media_position(int id);
    [DllImport("__Internal")] static extern int adk_media_state(int id);
    [DllImport("__Internal")] static extern int adk_media_set_volume(int id, int perMille);
    [DllImport("__Internal")] static extern int adk_media_lock_frame(int id, byte** pixels, int* frame);
    [DllImport("__Internal")] static extern int adk_media_unlock_frame(int id);
    [DllImport("__Internal")] static extern int adk_media_stats(int id, int* stats);
    [DllImport("__Internal")] static extern int adk_media_close(int id);
    [DllImport("__Internal")] static extern int adk_media_heap_kb();
}
