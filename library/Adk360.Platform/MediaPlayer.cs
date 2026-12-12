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

/// <summary>
/// Whether a <see cref="MediaPlayer"/> is playing, and how it stopped.
/// </summary>
public enum MediaState
{
    /// <summary>Paused: the state a player opens in, and the one <see cref="MediaPlayer.Pause"/> puts it in.</summary>
    Paused = 1,
    /// <summary>Playing.</summary>
    Playing = 2,
    /// <summary>Every stream played to its end; <see cref="MediaPlayer.Seek"/> and <see cref="MediaPlayer.Play"/> play again.</summary>
    Ended = 3,
    /// <summary>Reading the file or the stream failed partway (a network error, a damaged file).</summary>
    Failed = 4,
}

/// <summary>
/// What a <see cref="MediaPlayer"/> makes of its video frames (<see cref="MediaPlayer.Output"/>).
/// </summary>
public enum VideoOutput
{
    /// <summary>BGRA pixels, converted on the CPU, for <see cref="MediaPlayer.CopyFrame"/>. The default.</summary>
    Bgra = 0,
    /// <summary>The Y, U and V planes as decoded, for <see cref="MediaPlayer.CopyPlanes"/>, for a GPU to convert as it draws.</summary>
    Planes = 1,
}

/// <summary>
/// A video frame as 8-bit 4:2:0 planes, as <see cref="MediaPlayer.CopyPlanes"/> hands it out: Y at
/// <paramref name="Width"/> x <paramref name="Height"/>, U (Cb) and V (Cr) at half that each way, rounded up. The
/// pointers are good only while the copy callback runs.
/// </summary>
/// <param name="Y">The Y (luma) plane's first byte.</param>
/// <param name="U">The U (Cb) plane's first byte.</param>
/// <param name="V">The V (Cr) plane's first byte.</param>
/// <param name="Width">The frame's width in pixels.</param>
/// <param name="Height">The frame's height in pixels.</param>
/// <param name="StrideY">The bytes from one row of the Y plane to the next.</param>
/// <param name="StrideU">The bytes from one row of the U plane to the next.</param>
/// <param name="StrideV">The bytes from one row of the V plane to the next.</param>
/// <param name="Number">The frame's number: from 1, one more each frame shown.</param>
/// <param name="Matrix">The colour matrix: 709 (BT.709) or 601 (BT.601).</param>
/// <param name="FullRange">Whether the values are 0-255 rather than video range (Y 16-235, U and V 16-240).</param>
public readonly record struct VideoPlanes(nint Y, nint U, nint V, int Width, int Height, int StrideY, int StrideU,
    int StrideV, int Number, int Matrix, bool FullRange);

/// <summary>
/// A <see cref="MediaPlayer"/>'s counts since it opened (<see cref="MediaPlayer.Stats"/>), for a check that playback
/// keeps up.
/// </summary>
/// <param name="FramesDecoded">Video frames decoded.</param>
/// <param name="FramesShown">Video frames shown.</param>
/// <param name="FramesDropped">Video frames dropped, too late to show.</param>
/// <param name="AudioFramesQueued">Blocks of audio samples handed to the console's audio.</param>
/// <param name="AudioFramesPlayed">Blocks of audio the console has played.</param>
/// <param name="AudioFramesSilent">Blocks the console's audio played as silence, with nothing queued in time.</param>
/// <param name="VideoPacketsQueued">Video packets read from the file and waiting for the decoder now.</param>
/// <param name="AudioPacketsQueued">Audio packets read from the file and waiting for the decoder now.</param>
public readonly record struct MediaStats(int FramesDecoded, int FramesShown, int FramesDropped, int AudioFramesQueued,
    int AudioFramesPlayed, int AudioFramesSilent, int VideoPacketsQueued, int AudioPacketsQueued);

/// <summary>
/// Thrown when a <see cref="MediaPlayer"/> can't open, play or start: the message says what it was doing.
/// </summary>
public sealed class MediaException : Exception
{
    /// <summary>
    /// The error code, negative: FFmpeg's (an <c>AVERROR</c> code), -2 when adkmedia.dll can't be loaded, or -16 when
    /// another player is open.
    /// </summary>
    public int Error { get; }
    /// <summary>
    /// Makes the exception, its message <paramref name="message"/> with the error code after it.
    /// </summary>
    /// <param name="message">What failed.</param>
    /// <param name="error">The error code, kept in <see cref="Error"/>.</param>
    public MediaException(string message, int error) : base($"{message} (FFmpeg error {error})") => Error = error;
}

/// <summary>
/// Plays a video or audio file, or an http:// URL: the sound through the console's audio, the pictures for a
/// <c>VideoView</c> (Adk360.Controls) to show. adkmedia.dll, the kit's native playback over FFmpeg, goes beside
/// default.xex (<c>Adk360Media</c> in the app's project) and is loaded the first time a player opens.
/// <code>
/// var player = await MediaPlayer.OpenAsync("Assets/clip.mp4");
/// video.Player = player;          // a VideoView in the layout
/// player.Ended += () =&gt; ...;
/// player.Play();
/// ...
/// player.Dispose();               // stops it; one player plays at a time
/// </code>
/// The player decodes on threads of its own. Its state is read on the UI thread once a frame
/// (<see cref="XboxApp.Frame"/>), and its events are raised there.
/// </summary>
public sealed unsafe class MediaPlayer : IDisposable
{
    int id;
    MediaState lastState;

    /// <summary>
    /// The media's length, or null when the file or stream doesn't say.
    /// </summary>
    public TimeSpan? Duration { get; }
    /// <summary>
    /// The video's width in pixels; 0 without video.
    /// </summary>
    public int Width { get; }
    /// <summary>
    /// The video's height in pixels; 0 without video.
    /// </summary>
    public int Height { get; }
    /// <summary>
    /// The video's frames a second; 0 without video or when the file doesn't say.
    /// </summary>
    public double FrameRate { get; }
    /// <summary>
    /// The audio's channels; 0 without audio.
    /// </summary>
    public int AudioChannels { get; }
    /// <summary>
    /// The audio's samples a second; 0 without audio.
    /// </summary>
    public int AudioRate { get; }
    /// <summary>
    /// The decoders' and the container's names, such as <c>"h264 aac mov,mp4,m4a,3gp,3g2,mj2"</c>.
    /// </summary>
    public string Codecs { get; }

    /// <summary>
    /// Raised on the UI thread when the state changes, <see cref="Play"/> and <see cref="Pause"/> included.
    /// </summary>
    public event Action<MediaState> StateChanged;
    /// <summary>
    /// Raised on the UI thread when every stream has played to its end, after <see cref="StateChanged"/>.
    /// </summary>
    public event Action Ended;
    /// <summary>
    /// Raised on the UI thread when reading the file or the stream fails partway, after <see cref="StateChanged"/>.
    /// </summary>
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

    /// <summary>
    /// Opens a file or an http:// URL, paused at its start. Reading the start of it can take seconds, over the network
    /// more: <see cref="OpenAsync"/> does it off the UI thread.
    /// </summary>
    /// <param name="pathOrUrl">A path from the app's folder, such as <c>"Assets/clip.mp4"</c>, a whole path, such as
    /// <c>"usb:/Videos/a.mkv"</c>, or a URL.</param>
    /// <exception cref="MediaException">It can't be played, another player is open, or adkmedia.dll isn't beside
    /// default.xex.</exception>
    public static MediaPlayer Open(string pathOrUrl)
    {
        string target = pathOrUrl.Contains("://") ? pathOrUrl : Path.GetFullPath(pathOrUrl);
        Start();
        int id = adk_media_open(target);
        if (id <= 0)
            throw new MediaException(id == -16 ? "another MediaPlayer is open: dispose it first" : $"can't play {pathOrUrl}", id);
        return new MediaPlayer(id);
    }

    /// <summary>
    /// <see cref="Open(string)"/> on a thread-pool thread, so the UI keeps going while the start of the media is read.
    /// </summary>
    public static Task<MediaPlayer> OpenAsync(string pathOrUrl) => Task.Run(() => Open(pathOrUrl));

    /// <summary>
    /// Opens media whose bytes the app fetches itself, paused at its start: url, and each URL an HLS playlist names,
    /// go to <paramref name="fetch"/>, on a thread of its own each time, for the bytes the player wants. The player
    /// opens no socket: an app with a source of its own (an HTTP client with its headers, HTTPS, a file in a package)
    /// serves it this way rather than through a server on loopback, which a title's sockets would have to share XAM's
    /// network memory with (docs/media.md, "Network memory").
    /// </summary>
    /// <param name="url">The media's URL as the app knows it; the player only passes it back, and resolves a
    /// playlist's relative URLs against it.</param>
    /// <param name="fetch">Writes the bytes a <see cref="MediaFetch"/> asks for.</param>
    /// <exception cref="MediaException">It can't be played, another player is open, or adkmedia.dll is older than
    /// callback I/O or isn't beside default.xex.</exception>
    public static MediaPlayer Open(string url, Action<MediaFetch> fetch)
    {
        ArgumentNullException.ThrowIfNull(fetch);
        Start();
        // The fetch is the one player's: another open, refused below, mustn't take its place.
        if (open != null)
            throw new MediaException("another MediaPlayer is open: dispose it first", -16);
        MediaIo.Use(fetch);
        int id;
        try
        {
            id = MediaIo.adk_media_open_io(url);
        }
        catch (EntryPointNotFoundException)
        {
            throw new MediaException("adkmedia.dll is older than callback I/O", -38);
        }
        if (id <= 0)
            throw new MediaException(id == -16 ? "another MediaPlayer is open: dispose it first" : $"can't play {url}", id);
        return new MediaPlayer(id);
    }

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

    /// <summary>
    /// The player's state, as of the last frame: it changes on the UI thread, with <see cref="StateChanged"/>.
    /// </summary>
    public MediaState State { get; private set; } = MediaState.Paused;

    /// <summary>
    /// Where it's playing: the audio's position where there is audio, else the clock the video goes by. Zero once
    /// disposed.
    /// </summary>
    public TimeSpan Position => TimeSpan.FromMilliseconds(id == 0 ? 0 : Math.Max(0, adk_media_position(id)));

    /// <summary>
    /// Plays from where it is.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The player is disposed.</exception>
    public void Play() => Check(adk_media_play(Live), "playing");
    /// <summary>
    /// Pauses where it is.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The player is disposed.</exception>
    public void Pause() => Check(adk_media_pause(Live), "pausing");

    /// <summary>
    /// Moves to <paramref name="position"/>: decoding goes back to the key frame at or before it, and playback goes on
    /// from the time itself, playing or paused as it was.
    /// </summary>
    public void Seek(TimeSpan position) => Check(adk_media_seek(Live, (int)Math.Max(0, position.TotalMilliseconds)), "seeking");

    double volume = 1;
    /// <summary>
    /// The sound's volume, 0 (silent) to 1 (as the file has it, the default). Values past either end are clamped.
    /// </summary>
    public double Volume
    {
        get => volume;
        set
        {
            volume = Math.Clamp(value, 0, 1);
            Check(adk_media_set_volume(Live, (int)Math.Round(volume * 1000)), "setting the volume");
        }
    }

    /// <summary>
    /// The player's counts now: frames decoded, shown and dropped, the audio's blocks queued, played and silent, and
    /// the packets queued.
    /// </summary>
    public MediaStats Stats
    {
        get
        {
            int* s = stackalloc int[8];
            Check(adk_media_stats(Live, s), "reading the counts");
            return new MediaStats(s[0], s[1], s[2], s[3], s[4], s[5], s[6], s[7]);
        }
    }

    /// <summary>
    /// What a statistics overlay shows, by key: "video" and "audio" (FFmpeg's description of each stream, such as
    /// "Video: hevc (Main 10), yuv420p10le(tv), 1920x1080"), "container", "bitrate", "video_bitrate" and "audio_bitrate"
    /// (bits a second as the file gives them, 0 if not), "read_bytes" (read so far), "video_queue_bytes" and
    /// "audio_queue_bytes", "clock_ms" and "shown_ms" (the clock, and the time of the frame shown last),
    /// "decoder_threads", "threading" (frame, slice or none), "scale_threads" and "skip" (0 decoding everything, 1
    /// skipping the loop filter, 2 and the frames nothing refers to, to keep up). Empty once disposed, and with an
    /// adkmedia.dll too old to give them.
    /// </summary>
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

    /// <summary>
    /// Hands <paramref name="copy"/> the newest video frame as BGRA pixels (<c>Bgra8888</c>'s byte order), when
    /// <see cref="Output"/> is <see cref="VideoOutput.Bgra"/>. The pixels are good only while <paramref name="copy"/>
    /// runs.
    /// </summary>
    /// <param name="lastNumber">The number of the frame copied last, or 0: that frame isn't handed out again.</param>
    /// <param name="copy">Gets the frame's pixels, width, height, bytes a row and number (from 1, one more each frame
    /// shown).</param>
    /// <returns>Whether <paramref name="copy"/> ran: false before the first frame, once disposed, and when the newest
    /// frame is <paramref name="lastNumber"/> (nothing new to copy).</returns>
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

    /// <summary>
    /// What the player makes of its video frames from now on: <see cref="VideoOutput.Bgra"/> (the default) for
    /// <see cref="CopyFrame"/>, converted on the CPU, or <see cref="VideoOutput.Planes"/> for <see cref="CopyPlanes"/>,
    /// left for the GPU to convert (<c>VideoView</c> sets it when the app draws on the GPU). Frames made before stay as
    /// they were.
    /// </summary>
    /// <exception cref="NotSupportedException">Set with an adkmedia.dll too old to hand out planes.</exception>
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

    /// <summary>
    /// Hands <paramref name="copy"/> the newest video frame as Y, U and V planes, when <see cref="Output"/> is
    /// <see cref="VideoOutput.Planes"/>. The planes are good only while <paramref name="copy"/> runs.
    /// </summary>
    /// <param name="lastNumber">The number of the frame copied last (<see cref="VideoPlanes.Number"/>), or 0: that
    /// frame isn't handed out again.</param>
    /// <param name="copy">Gets the frame's planes.</param>
    /// <returns>Whether <paramref name="copy"/> ran: false before the first frame, once disposed, while the output is
    /// <see cref="VideoOutput.Bgra"/>, and when the newest frame is <paramref name="lastNumber"/> (nothing new to
    /// copy).</returns>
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

    /// <summary>
    /// adkmedia.dll's heap in use, in KB (FFmpeg's memory, its frames among it), for a check that players give it back.
    /// Loads adkmedia.dll if no player has.
    /// </summary>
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

    /// <summary>
    /// Stops the player and frees what it holds, so another can open. Disposing it again does nothing.
    /// </summary>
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
