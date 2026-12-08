// Plays a video or audio file, or an http:// URL, through the kit's native playback, adkmedia.dll (native\media, over
// FFmpeg): the sound through the console's audio, the pictures for a VideoView (Adk360.Controls) to show. The DLL goes
// beside default.xex (Adk360Media in the app's project; docs/media.md) and is loaded the first time a player opens;
// without it, Open throws.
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

// What a player makes of its video frames: BGRA for CopyFrame, or the Y, U and V planes for CopyPlanes, which a GPU
// converts as it draws.
public enum VideoOutput
{
    Bgra = 0,
    Planes = 1,
}

// A frame as 8-bit 4:2:0 planes (MediaPlayer.CopyPlanes): Y at Width x Height, U (Cb) and V (Cr) at half each, rounded
// up, with each plane's bytes a row. Matrix is 709 (BT.709) or 601 (BT.601); FullRange is 0-255 rather than video range
// (Y 16-235, U and V 16-240).
public readonly record struct VideoPlanes(nint Y, nint U, nint V, int Width, int Height, int StrideY, int StrideU,
    int StrideV, int Number, int Matrix, bool FullRange);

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
        open = this;
    }

    // The player open, if any (one at a time), which XboxApp.Run closes as the app ends.
    static MediaPlayer open;

    internal static void CloseOpen() => open?.Dispose();

    // Opens a file (a path from the app's folder, such as "Assets/clip.mp4", or a whole one, such as "usb:/Videos/a.mkv")
    // or an http:// URL, paused at its start. Reading the start of it can take seconds, over the network more: OpenAsync
    // does it off the UI thread. Throws MediaException if it can't be played, or while another player is open.
    public static MediaPlayer Open(string pathOrUrl)
    {
        string target = pathOrUrl.Contains("://") ? pathOrUrl : Path.GetFullPath(pathOrUrl);
        Start();
        int id = adk_media_open(target);
        if (id <= 0)
            throw new MediaException(id == -16 ? "another MediaPlayer is open: dispose it first" : $"can't play {pathOrUrl}", id);
        return new MediaPlayer(id);
    }

    public static Task<MediaPlayer> OpenAsync(string pathOrUrl) => Task.Run(() => Open(pathOrUrl));

    // The heap adkmedia.dll's C runtime keeps for FFmpeg's small blocks; its frames are mapped apart.
    const int HeapMB = 64;
    static readonly object startLock = new();
    static bool started;

    // Loads adkmedia.dll, the first time, and sets its runtime up, its log lines going to the app's log.
    internal static void Start()
    {
        lock (startLock)
        {
            if (started)
                return;
            nint sink = 0;
            try
            {
                sink = adk_native_log_sink();
            }
            catch (EntryPointNotFoundException)
            {
                // A runtime profile older than the sink: the DLL's lines go nowhere.
            }
            int result;
            long loading = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                result = adk_media_init(HeapMB, sink);
                Console.WriteLine($"MediaPlayer: adkmedia.dll loaded and started in {System.Diagnostics.Stopwatch.GetElapsedTime(loading).TotalMilliseconds:0} ms");
            }
            catch (DllNotFoundException)
            {
                throw new MediaException("adkmedia.dll isn't beside default.xex, or its base address is taken: set Adk360Media in the app's project (docs/media.md)", -2);
            }
            if (result != 0)
                throw new MediaException("starting adkmedia.dll", result);
            started = true;
        }
    }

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

    // What a statistics overlay shows, by key: "video" and "audio" (FFmpeg's description of each stream, such as
    // "Video: hevc (Main 10), yuv420p10le(tv), 1920x1080"), "container", "bitrate", "video_bitrate" and "audio_bitrate"
    // (bits a second as the file gives them, 0 if not), "read_bytes" (read so far), "video_queue_bytes" and
    // "audio_queue_bytes", "clock_ms" and "shown_ms" (the clock, and the time of the frame shown last),
    // "decoder_threads", "threading" (frame, slice or none), "scale_threads" and "skip" (0 decoding everything, 1
    // skipping the loop filter, 2 and the frames nothing refers to, to keep up). Empty with an adkmedia.dll older
    // than the call.
    public System.Collections.Generic.Dictionary<string, string> Details()
    {
        var details = new System.Collections.Generic.Dictionary<string, string>();
        if (id == 0 || noDetails)
            return details;
        byte* buffer = stackalloc byte[2048];
        try
        {
            if (adk_media_details(id, buffer, 2048) != 0)
                return details;
        }
        catch (EntryPointNotFoundException)
        {
            noDetails = true;
            return details;
        }
        foreach (string line in Marshal.PtrToStringUTF8((nint)buffer).Split('\n'))
        {
            int equals = line.IndexOf('=');
            if (equals > 0)
                details[line.Substring(0, equals)] = line.Substring(equals + 1);
        }
        return details;
    }

    static bool noDetails;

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

    VideoOutput output;

    // What the player makes of its video frames from now on: Bgra (the default) for CopyFrame, converted on the CPU, or
    // Planes for CopyPlanes, left for the GPU to convert (VideoView does, when the app draws on the GPU). Frames made
    // before stay as they were. Throws NotSupportedException with an adkmedia.dll older than planes.
    public VideoOutput Output
    {
        get => output;
        set
        {
            try
            {
                Check(adk_media_set_output(Live, (int)value), "setting the video output");
            }
            catch (EntryPointNotFoundException)
            {
                throw new NotSupportedException("this adkmedia.dll hands out BGRA frames only");
            }
            output = value;
        }
    }

    // The newest video frame as planes (Output Planes), for as long as copy runs. False before the first frame, while
    // the output is Bgra, and when its number is the one given (nothing new to copy).
    public bool CopyPlanes(int lastNumber, Action<VideoPlanes> copy)
    {
        if (id == 0)
            return false;
        byte** planes = stackalloc byte*[3];
        int* frame = stackalloc int[8];
        if (adk_media_lock_planes(id, planes, frame) != 1)
            return false;
        try
        {
            if (frame[5] == lastNumber)
                return false;
            copy(new VideoPlanes((nint)planes[0], (nint)planes[1], (nint)planes[2], frame[0], frame[1], frame[2], frame[3],
                frame[4], frame[5], frame[6], frame[7] != 0));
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

    // adkmedia.dll's heap in use, in KB (FFmpeg's memory, its frames among it), for a check that players give it back.
    public static int NativeHeapKB
    {
        get
        {
            Start();
            return adk_media_heap_kb();
        }
    }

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
        if (open == this)
            open = null;
    }

    // adkmedia.dll's exports, by the ordinals native\media\adk_media.c gives them.
    const string Dll = "adkmedia.dll";
    [DllImport(Dll, EntryPoint = "#1")] static extern int adk_media_init(int heapMB, nint logSink);
    [DllImport(Dll, EntryPoint = "#2")] static extern int adk_media_open([MarshalAs(UnmanagedType.LPUTF8Str)] string url);
    [DllImport(Dll, EntryPoint = "#3")] static extern int adk_media_info(int id, int* info);
    [DllImport(Dll, EntryPoint = "#4")] static extern int adk_media_codecs(int id, byte* buffer, int bytes);
    [DllImport(Dll, EntryPoint = "#5")] static extern int adk_media_play(int id);
    [DllImport(Dll, EntryPoint = "#6")] static extern int adk_media_pause(int id);
    [DllImport(Dll, EntryPoint = "#7")] static extern int adk_media_seek(int id, int ms);
    [DllImport(Dll, EntryPoint = "#8")] static extern int adk_media_position(int id);
    [DllImport(Dll, EntryPoint = "#9")] static extern int adk_media_state(int id);
    [DllImport(Dll, EntryPoint = "#10")] static extern int adk_media_set_volume(int id, int perMille);
    [DllImport(Dll, EntryPoint = "#11")] static extern int adk_media_lock_frame(int id, byte** pixels, int* frame);
    [DllImport(Dll, EntryPoint = "#12")] static extern int adk_media_unlock_frame(int id);
    [DllImport(Dll, EntryPoint = "#13")] static extern int adk_media_stats(int id, int* stats);
    [DllImport(Dll, EntryPoint = "#14")] static extern int adk_media_close(int id);
    [DllImport(Dll, EntryPoint = "#15")] static extern int adk_media_heap_kb();
    [DllImport(Dll, EntryPoint = "#16")] static extern int adk_media_details(int id, byte* buffer, int bytes);
    [DllImport(Dll, EntryPoint = "#17")] static extern int adk_media_set_output(int id, int output);
    [DllImport(Dll, EntryPoint = "#18")] static extern int adk_media_lock_planes(int id, byte** planes, int* frame);

    [DllImport("__Internal")] static extern nint adk_native_log_sink();
}
