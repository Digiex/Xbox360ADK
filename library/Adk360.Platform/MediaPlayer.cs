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
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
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
/// An audio or subtitle track of a <see cref="MediaPlayer"/>'s media (<see cref="MediaPlayer.AudioTracks"/>,
/// <see cref="MediaPlayer.SubtitleTracks"/>).
/// </summary>
/// <param name="Index">Its place in its list, which <see cref="MediaPlayer.AudioTrack"/> or
/// <see cref="MediaPlayer.SubtitleTrack"/> takes.</param>
/// <param name="Language">Its language's code as the file has it, such as "fin" or "fi"; empty when it doesn't
/// say.</param>
/// <param name="Title">Its name, such as "Commentary", a subtitle file's own name, or empty.</param>
/// <param name="Codec">FFmpeg's name for its codec, such as "ac3", "subrip" or "hdmv_pgs_subtitle".</param>
/// <param name="IsDefault">Whether the file marks it as the one to play by default.</param>
/// <param name="IsForced">Whether it's a forced subtitle track: only what's said in another language than the
/// rest.</param>
public sealed record MediaTrack(int Index, string Language, string Title, string Codec, bool IsDefault, bool IsForced);

/// <summary>
/// How <see cref="MediaPlayer.OpenAsync(string, MediaOptions, CancellationToken)"/> opens media.
/// </summary>
public sealed class MediaOptions
{
    /// <summary>
    /// What the player calls itself to an HTTP server (the User-Agent header); null for FFmpeg's own. Not used with a
    /// fetch of the app's, whose headers are its own.
    /// </summary>
    public string UserAgent { get; set; }

    /// <summary>
    /// How long to wait for a server that sends nothing, 15 seconds by default: then the player connects again, and
    /// gives up, with a <see cref="MediaException"/> or <see cref="MediaPlayer.Failed"/>, at the latest after four
    /// times this while opening, or three while playing. <see cref="Timeout.InfiniteTimeSpan"/> waits for ever.
    /// </summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(15);

    /// <summary>
    /// The languages to play in, as ISO 639 codes ("fi", "fin" or "fi-FI"), the most wanted first. The audio starts
    /// with the first of them the media has, else with the file's own choice. A forced subtitle track in the audio's
    /// language is on from the start; other subtitles start off.
    /// </summary>
    public IReadOnlyList<string> PreferredLanguages { get; set; }

    /// <summary>
    /// Subtitle files to list after the media's own tracks: paths or URLs of .srt, .ass, .ssa, .vtt, .sup or .idx files.
    /// A name such as "film.fi.forced.srt" gives the track its language and whether it's forced. One that can't be read
    /// is left out, with a line in the log.
    /// </summary>
    public IReadOnlyList<string> SubtitleFiles { get; set; }

    /// <summary>
    /// Whether the console's GPU may decode the video, true by default: H.264, progressive and 8-bit, when the app draws on
    /// the GPU (<see cref="XboxApp.Gpu"/>). The CPU decodes everything else, and a video the GPU turns out not to manage.
    /// Its frames are for the GPU to draw, as <c>VideoView</c> does; the CPU reads them slowly, so set it to false for an
    /// app that takes them with <see cref="MediaPlayer.CopyFrame"/> or <see cref="MediaPlayer.CopyPlanes"/>.
    /// </summary>
    public bool GpuDecoding { get; set; } = true;
}

/// <summary>
/// A video frame the GPU decoded, in the GPU's memory (<see cref="MediaPlayer.TakeGpuFrame"/>): three planes, each a
/// texture of one byte a sample whose rows are as long as it's wide, the picture within its borders. It stays as it is
/// until disposed, past its player's end too.
/// </summary>
public sealed unsafe class GpuVideoFrame : IDisposable
{
    nint hold;

    internal GpuVideoFrame(void* hold, byte** planes, int* frame)
    {
        this.hold = (nint)hold;
        (Y, U, V) = ((nint)planes[0], (nint)planes[1], (nint)planes[2]);
        (Width, Height, Number, Matrix, FullRange) = (frame[0], frame[1], frame[5], frame[6], frame[7] != 0);
        LumaSize = (frame[2], frame[4]);
        ChromaSize = (frame[3], frame[8]);
        (LumaBorder, ChromaBorder) = (frame[9], frame[10]);
    }

    /// <summary>The Y plane's memory, its borders with it.</summary>
    public nint Y { get; }
    /// <summary>The U (Cb) plane's.</summary>
    public nint U { get; }
    /// <summary>The V (Cr) plane's.</summary>
    public nint V { get; }
    /// <summary>The picture's width in pixels.</summary>
    public int Width { get; }
    /// <summary>The picture's height in pixels.</summary>
    public int Height { get; }
    /// <summary>The Y plane's size, borders and all: its width is its rows' bytes.</summary>
    public (int Width, int Height) LumaSize { get; }
    /// <summary>The U and the V plane's size, as <see cref="LumaSize"/>.</summary>
    public (int Width, int Height) ChromaSize { get; }
    /// <summary>The samples left of the picture in Y, and the rows above it.</summary>
    public int LumaBorder { get; }
    /// <summary>The samples left of the picture in U and in V, and the rows above it.</summary>
    public int ChromaBorder { get; }
    /// <summary>The frame's number: from 1, one more each frame shown.</summary>
    public int Number { get; }
    /// <summary>The colour matrix: 709 (BT.709) or 601 (BT.601).</summary>
    public int Matrix { get; }
    /// <summary>Whether the values are 0-255 rather than video range.</summary>
    public bool FullRange { get; }

    /// <summary>
    /// Lets the frame go, for the decoder to use its memory again. What draws it has to be submitted to the GPU first:
    /// a custom draw operation disposes it in its own Dispose.
    /// </summary>
    public void Dispose()
    {
        nint held = Interlocked.Exchange(ref hold, 0);
        if (held != 0)
            MediaPlayer.Release(held);
    }
}

/// <summary>
/// The subtitle a <see cref="MediaPlayer"/> shows (<see cref="MediaPlayer.Subtitle"/>): text, or a picture, as Blu-ray,
/// DVD and DVB subtitles are.
/// </summary>
public sealed class MediaSubtitle
{
    internal MediaSubtitle(int number, string text, IReadOnlyList<(int Start, int Length)> italics, ReadOnlySpan<int> picture)
    {
        Number = number;
        Text = text;
        Italics = italics;
        X = picture[0];
        Y = picture[1];
        Width = picture[2];
        Height = picture[3];
        CanvasWidth = picture[4];
        CanvasHeight = picture[5];
    }

    internal int Number { get; }

    /// <summary>Its text, with "\n" between its lines; empty for a picture.</summary>
    public string Text { get; }
    /// <summary>The parts of <see cref="Text"/> in italics.</summary>
    public IReadOnlyList<(int Start, int Length)> Italics { get; }
    /// <summary>Whether it's a picture, which <see cref="MediaPlayer.CopySubtitle"/> gives the pixels of.</summary>
    public bool IsPicture => Width > 0 && Height > 0;
    /// <summary>The picture's left edge on its canvas.</summary>
    public int X { get; }
    /// <summary>The picture's top edge on its canvas.</summary>
    public int Y { get; }
    /// <summary>The picture's width in pixels; 0 for text.</summary>
    public int Width { get; }
    /// <summary>The picture's height in pixels; 0 for text.</summary>
    public int Height { get; }
    /// <summary>The width of the canvas the picture is placed on: the whole video picture's, as the disc or broadcast had
    /// it, such as 1920.</summary>
    public int CanvasWidth { get; }
    /// <summary>The canvas's height, such as 1080.</summary>
    public int CanvasHeight { get; }
}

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
    /// Whether the media is protected (DRM): it's there and can be read, but nothing here can decrypt it.
    /// </summary>
    public bool IsProtected => Error == ProtectedError;
    // adk_media.c's ERROR_PROTECTED.
    internal const int ProtectedError = -0x44524D;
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

    // The open's name to the native side (adk_media_open_options), and for its fetches (MediaIo).
    int token;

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
    /// The video picture's shape, width to height, as it's meant to be seen: 16/9 for a widescreen DVD's, whose 720x576
    /// pixels aren't square. <see cref="Width"/> over <see cref="Height"/> where they are; 0 without video. Can change
    /// while playing, as in a broadcast recorded over two programmes.
    /// </summary>
    public double AspectRatio { get; private set; }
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

    MediaPlayer(int id, int token)
    {
        this.id = id;
        this.token = token;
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
        AspectRatio = ReadAspect();
        AudioTracks = ReadTracks(AudioKind);
        SubtitleTracks = ReadTracks(SubtitleKind);
        XboxApp.Frame += Poll;
        open = this;
    }

    // The player open, if any (one at a time), which XboxApp.Run closes as the app ends.
    static MediaPlayer open;

    internal static void CloseOpen()
    {
        open?.Dispose();
        // An app that ends with the screen's dimming held off mustn't leave it so.
        ScreenSaver.Suppressed = false;
    }

    /// <summary>
    /// Opens a file or an http:// URL, paused at its start. Reading the start of it can take seconds, over the network
    /// more: <see cref="OpenAsync(string)"/> does it off the UI thread.
    /// </summary>
    /// <param name="pathOrUrl">A path from the app's folder, such as <c>"Assets/clip.mp4"</c>, a whole path, such as
    /// <c>"usb:/Videos/a.mkv"</c>, or a URL.</param>
    /// <exception cref="MediaException">It can't be played, another player is open, or adkmedia.dll isn't beside
    /// default.xex.</exception>
    public static MediaPlayer Open(string pathOrUrl) => Open(pathOrUrl, null, new MediaOptions(), NextToken(), default);

    /// <summary>
    /// <see cref="Open(string)"/> on a thread of its own, so the UI keeps going while the start of the media is read.
    /// </summary>
    public static Task<MediaPlayer> OpenAsync(string pathOrUrl) => OpenAsync(pathOrUrl, new MediaOptions(), default);

    /// <summary>
    /// Opens a file or an http:// URL, paused at its start, on a thread of its own.
    /// </summary>
    /// <param name="pathOrUrl">A path from the app's folder, a whole path or a URL.</param>
    /// <param name="options">How to open it, or null for the defaults.</param>
    /// <param name="cancellation">Gives the open up: the task is cancelled at once, whatever the player was waiting for,
    /// and another can open right away.</param>
    /// <exception cref="MediaException">It can't be played, its server didn't answer in time, it's protected
    /// (<see cref="MediaException.IsProtected"/>), another player is open, or adkmedia.dll isn't beside
    /// default.xex.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellation"/> was cancelled.</exception>
    public static Task<MediaPlayer> OpenAsync(string pathOrUrl, MediaOptions options, CancellationToken cancellation = default) =>
        OpenOnThread(pathOrUrl, null, options, cancellation);

    /// <summary>
    /// <see cref="Open(string, Action{MediaFetch})"/> on a thread of its own, with options: media whose bytes the app
    /// fetches itself. A subtitle file given as a URL is fetched by <paramref name="fetch"/> too. The timeout is how long
    /// to wait for a fetch to begin, and for its next bytes.
    /// </summary>
    /// <param name="url">The media's URL as the app knows it.</param>
    /// <param name="fetch">Writes the bytes a <see cref="MediaFetch"/> asks for.</param>
    /// <param name="options">How to open it, or null for the defaults.</param>
    /// <param name="cancellation">Gives the open up; the fetches running are cancelled too.</param>
    /// <exception cref="MediaException">As <see cref="OpenAsync(string, MediaOptions, CancellationToken)"/>'s.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellation"/> was cancelled.</exception>
    public static Task<MediaPlayer> OpenAsync(string url, Action<MediaFetch> fetch, MediaOptions options,
        CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(fetch);
        return OpenOnThread(url, fetch, options, cancellation);
    }

    static int lastToken;

    static int NextToken() => Interlocked.Increment(ref lastToken);

    // Not a thread-pool thread: an open waiting on a server would keep it from the app's other work.
    static Task<MediaPlayer> OpenOnThread(string pathOrUrl, Action<MediaFetch> fetch, MediaOptions options, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(pathOrUrl);
        if (cancellation.IsCancellationRequested)
            return Task.FromCanceled<MediaPlayer>(cancellation);
        var opened = new TaskCompletionSource<MediaPlayer>(TaskCreationOptions.RunContinuationsAsynchronously);
        int token = NextToken();
        CancellationTokenRegistration registration = cancellation.Register(() =>
        {
            opened.TrySetCanceled(cancellation);
            CancelOpen(token);
        });
        new Thread(() =>
        {
            try
            {
                MediaPlayer player = Open(pathOrUrl, fetch, options ?? new MediaOptions(), token, cancellation);
                if (!opened.TrySetResult(player))
                    player.Dispose(); // cancelled as it opened
            }
            catch (OperationCanceledException)
            {
                opened.TrySetCanceled(cancellation);
            }
            catch (Exception e)
            {
                opened.TrySetException(e);
            }
            finally
            {
                registration.Dispose();
            }
        })
        { IsBackground = true, Name = "Media open" }.Start();
        return opened.Task;
    }

    static void CancelOpen(int token)
    {
        // Before the DLL has started there's nothing to cancel: the open looks at its CancellationToken after that.
        if (!started)
            return;
        try
        {
            adk_media_cancel(token);
        }
        catch (EntryPointNotFoundException)
        {
            // An older DLL: the open goes on, and its player is disposed.
        }
    }

    static MediaPlayer Open(string pathOrUrl, Action<MediaFetch> fetch, MediaOptions options, int token, CancellationToken cancellation)
    {
        string target = fetch != null || pathOrUrl.Contains("://") ? pathOrUrl : Path.GetFullPath(pathOrUrl);
        Start();
        cancellation.ThrowIfCancellationRequested();
        if (fetch != null)
            MediaIo.Use(token, fetch);
        int id = 0;
        try
        {
            id = OpenNative(target, fetch != null, options, ref token);
        }
        finally
        {
            if (id <= 0)
                MediaIo.Forget(token);
        }
        if (id == ExitError)
            throw new OperationCanceledException(cancellation);
        if (id <= 0)
            throw new MediaException(id switch
            {
                BusyError => "another MediaPlayer is open: dispose it first",
                MediaException.ProtectedError => $"{pathOrUrl} is protected (DRM), which can't be played",
                TimedOutError => $"can't play {pathOrUrl}: its server didn't answer in time",
                _ => $"can't play {pathOrUrl}",
            }, id);
        return new MediaPlayer(id, token);
    }

    // AVERROR(EBUSY), AVERROR(ETIMEDOUT) with the console's C library, and AVERROR_EXIT: an open cancelled.
    const int BusyError = -16, TimedOutError = -116, ExitError = -('E' | 'X' << 8 | 'I' << 16 | 'T' << 24);

    static bool? gpuReady;

    [MethodImpl(MethodImplOptions.NoInlining)]
    static bool HandOverGpu()
    {
        nint gpu = adk_native_gpu();
        return gpu != 0 && adk_media_set_gpu(gpu) == 0;
    }

    // Hands adkmedia.dll the GPU, once the app draws on it.
    static bool GpuReady()
    {
        lock (startLock)
        {
            if (gpuReady != null || XboxApp.Gpu == null)
                return gpuReady == true;
            try
            {
                // An older host or DLL doesn't have them, which compiled code ends the app over; Prelink throws.
                Marshal.Prelink(((Func<nint>)adk_native_gpu).Method);
                Marshal.Prelink(((Func<nint, int>)adk_media_set_gpu).Method);
                gpuReady = HandOverGpu();
                if (gpuReady == false)
                    Console.WriteLine("MediaPlayer: the runtime profile and adkmedia.dll are of different versions: no decoding on the GPU");
            }
            catch (Exception e)
            {
                Console.WriteLine($"MediaPlayer: the runtime profile or adkmedia.dll is older than decoding on the GPU ({e.GetType().Name}: {e.Message})");
                gpuReady = false;
            }
            return gpuReady == true;
        }
    }

    static int OpenNative(string target, bool fetched, MediaOptions options, ref int token)
    {
        var lines = new StringBuilder();
        void Add(string key, string value) => lines.Append(key).Append('=').Append(value.ReplaceLineEndings(" ")).Append('\n');
        if (fetched)
            Add("io", "1");
        if (options.GpuDecoding && GpuReady())
            Add("gpu", "1");
        Add("timeout_ms", (options.Timeout < TimeSpan.Zero ? 0 : (long)Math.Clamp(options.Timeout.TotalMilliseconds, 1, int.MaxValue / 8)).ToString());
        if (!string.IsNullOrEmpty(options.UserAgent))
            Add("user_agent", options.UserAgent);
        if (options.PreferredLanguages is { Count: > 0 } languages)
            Add("languages", string.Join(',', languages));
        foreach (string file in options.SubtitleFiles ?? [])
            Add("subtitles", file.Contains("://") ? file : Path.GetFullPath(file));
        try
        {
            return adk_media_open_options(target, lines.ToString(), token);
        }
        catch (EntryPointNotFoundException)
        {
            Console.WriteLine("MediaPlayer: this adkmedia.dll is older than MediaOptions: opening without them");
        }
        // Its fetches have no token.
        if (fetched)
        {
            MediaIo.Rename(token, 0);
            token = 0;
        }
        try
        {
            return fetched ? MediaIo.adk_media_open_io(target) : adk_media_open(target);
        }
        catch (EntryPointNotFoundException)
        {
            throw new MediaException("adkmedia.dll is older than callback I/O", -38);
        }
    }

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
        // No timeout but the native side's own, for a fetch to begin: the app's fetches have theirs.
        return Open(url, fetch, new MediaOptions { Timeout = Timeout.InfiniteTimeSpan }, NextToken(), default);
    }

    // The heap adkmedia.dll's C runtime keeps for FFmpeg's small blocks; its frames are mapped apart.
    const int HeapMB = 64;
    static readonly object startLock = new();
    static volatile bool started;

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

    /// <summary>
    /// The audio tracks, in the file's order; empty without audio. Of media with several programmes or qualities, those
    /// that go with the video playing.
    /// </summary>
    public IReadOnlyList<MediaTrack> AudioTracks { get; }

    /// <summary>
    /// The subtitle tracks: the media's own, in the file's order, then those of <see cref="MediaOptions.SubtitleFiles"/>.
    /// </summary>
    public IReadOnlyList<MediaTrack> SubtitleTracks { get; }

    /// <summary>
    /// The audio track playing, an index into <see cref="AudioTracks"/>, or -1 without audio. Setting it changes the
    /// sound from where it is, playing or paused, the picture going on as it was (an HLS stream's hesitates a moment).
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Set to no track's index.</exception>
    public int AudioTrack
    {
        get => AudioTracks.Count == 0 ? -1 : Track(AudioKind);
        set => SetTrack(AudioKind, value, 0, AudioTracks.Count);
    }

    /// <summary>
    /// The subtitle track showing, an index into <see cref="SubtitleTracks"/>, or -1 for none. Setting it shows the
    /// track's subtitle of the moment at once.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Set to neither a track's index nor -1.</exception>
    public int SubtitleTrack
    {
        get => SubtitleTracks.Count == 0 ? -1 : Track(SubtitleKind);
        set
        {
            if (value == -1 && SubtitleTracks.Count == 0)
                return;
            SetTrack(SubtitleKind, value, -1, SubtitleTracks.Count);
        }
    }

    /// <summary>
    /// The subtitle showing now, or null for none, as of the last frame. A new object each time it changes.
    /// <c>VideoView</c> draws it; this is for an app that draws its own.
    /// </summary>
    public MediaSubtitle Subtitle { get; private set; }

    /// <summary>
    /// The text of the subtitle showing now, "\n" between its lines; empty for none, and for one that's a picture.
    /// </summary>
    public string SubtitleText => Subtitle?.Text ?? "";

    /// <summary>
    /// Copies the pixels of a subtitle that's a picture, <see cref="MediaSubtitle.Width"/> by
    /// <see cref="MediaSubtitle.Height"/>, B, G, R, A premultiplied, to <paramref name="pixels"/>.
    /// </summary>
    /// <param name="subtitle">The player's <see cref="Subtitle"/>.</param>
    /// <param name="pixels">Where its first row goes.</param>
    /// <param name="stride">The bytes from one row to the next, at least four for each pixel.</param>
    /// <returns>Whether it was copied: false once it no longer shows.</returns>
    public bool CopySubtitle(MediaSubtitle subtitle, nint pixels, int stride)
    {
        ArgumentNullException.ThrowIfNull(subtitle);
        ArgumentOutOfRangeException.ThrowIfLessThan(stride, subtitle.Width * 4);
        return id != 0 && subtitle.IsPicture && adk_media_subtitle_pixels(id, subtitle.Number, (byte*)pixels, stride) == 1;
    }

    const int AudioKind = 0, SubtitleKind = 1;
    const int TracksBytes = 32 * 256, SubtitleBytes = 4096;

    int Track(int kind) => id == 0 ? -1 : adk_media_track(id, kind);

    void SetTrack(int kind, int track, int least, int count)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(track, least);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(track, count);
        Check(adk_media_set_track(Live, kind, track), "changing the track");
    }

    // With an older DLL, no tracks to choose from.
    IReadOnlyList<MediaTrack> ReadTracks(int kind)
    {
        var tracks = new List<MediaTrack>();
        byte[] buffer = new byte[TracksBytes];
        try
        {
            fixed (byte* bytes = buffer)
                if (adk_media_tracks(id, kind, bytes, buffer.Length) <= 0)
                    return tracks;
        }
        catch (EntryPointNotFoundException)
        {
            return tracks;
        }
        string lines = Encoding.UTF8.GetString(buffer, 0, Array.IndexOf(buffer, (byte)0));
        foreach (string line in lines.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] parts = line.Split('\t');
            if (parts.Length != 4 || !int.TryParse(parts[3], out int flags))
                break;
            tracks.Add(new MediaTrack(tracks.Count, parts[0], parts[1], parts[2], (flags & 1) != 0, (flags & 2) != 0));
        }
        return tracks;
    }

    // Square pixels with an older DLL.
    double ReadAspect()
    {
        if (Width <= 0 || Height <= 0)
            return 0;
        int* aspect = stackalloc int[2];
        if (!noAspect)
        {
            try
            {
                if (adk_media_aspect(id, aspect) == 0 && aspect[0] > 0 && aspect[1] > 0)
                    return (double)aspect[0] / aspect[1];
            }
            catch (EntryPointNotFoundException)
            {
                noAspect = true;
            }
        }
        return (double)Width / Height;
    }

    static bool noAspect;

    byte[] subtitleText;
    int subtitleNumber;

    // Once a frame: the native side says only whether the subtitle has changed, until it has.
    void PollSubtitle()
    {
        if (SubtitleTracks.Count == 0)
            return;
        subtitleText ??= new byte[SubtitleBytes];
        int* picture = stackalloc int[6];
        int number;
        fixed (byte* text = subtitleText)
            number = adk_media_subtitle(id, subtitleNumber, text, SubtitleBytes, picture);
        if (number <= 0 || number == subtitleNumber)
            return;
        subtitleNumber = number;
        string marked = Encoding.UTF8.GetString(subtitleText, 0, Array.IndexOf(subtitleText, (byte)0));
        Subtitle = marked.Length == 0 && picture[2] == 0 ? null :
            new MediaSubtitle(number, Unmark(marked, out var italics), italics, new ReadOnlySpan<int>(picture, 6));
    }

    // The native side's text has the bytes 2 and 3 around italics.
    static string Unmark(string marked, out IReadOnlyList<(int Start, int Length)> italics)
    {
        var parts = new List<(int, int)>();
        italics = parts;
        if (!marked.Contains('\x02'))
            return marked;
        var text = new StringBuilder(marked.Length);
        int from = -1;
        foreach (char c in marked)
        {
            if (c == '\x02')
                from = text.Length;
            else if (c == '\x03' && from >= 0)
            {
                parts.Add((from, text.Length - from));
                from = -1;
            }
            else
                text.Append(c);
        }
        return text.ToString();
    }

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
    /// How loud what's heard now is, by pitch, for bars that move with music: as many bands as <paramref name="bands"/> has
    /// room for, up to 256, from 40 Hz to 16 kHz, each 0 (quiet: 70 dB under the loudest a file can have, or less) to 1
    /// (10 dB under it, or more). It's of what the speakers play now, not of what's queued for them, and doesn't change
    /// with <see cref="Volume"/>. Ask once a frame; it costs nothing when it isn't asked for.
    /// </summary>
    /// <returns><c>false</c>, and all zeros, when nothing is heard: paused, waiting for the network, ended, no audio; and
    /// with an adkmedia.dll older than this.</returns>
    public bool GetSpectrum(Span<float> bands)
    {
        bands.Clear();
        if (id == 0 || noSamples || bands.IsEmpty)
            return false;
        if (bands.Length > 256)
            throw new ArgumentException("at most 256 bands", nameof(bands));
        try
        {
            fixed (float* to = bands)
                return adk_media_spectrum(id, to, bands.Length) == 1;
        }
        catch (EntryPointNotFoundException)
        {
            noSamples = true;
            return false;
        }
    }

    /// <summary>
    /// The newest samples heard, for a wave or a level of the app's own: as many as <paramref name="samples"/> has room for,
    /// up to 4096, the oldest first, 48,000 a second, the channels mixed into one, -1 to 1 but for loud surround sound. As
    /// <see cref="GetSpectrum"/>, they're of what the speakers play now, before <see cref="Volume"/>.
    /// </summary>
    /// <returns><c>false</c>, and all zeros, as <see cref="GetSpectrum"/>.</returns>
    public bool GetSamples(Span<float> samples)
    {
        samples.Clear();
        if (id == 0 || noSamples || samples.IsEmpty)
            return false;
        if (samples.Length > 4096)
            throw new ArgumentException("at most 4096 samples", nameof(samples));
        try
        {
            fixed (float* to = samples)
                return adk_media_samples(id, to, samples.Length) == 1;
        }
        catch (EntryPointNotFoundException)
        {
            noSamples = true;
            return false;
        }
    }

    /// <summary>
    /// How loud what's heard now is, 0 to 1: the root mean square of the last 21 ms (<see cref="GetSamples"/>), 0.71 for a
    /// sine as loud as a file can have it. Music is mostly 0.05 to 0.3.
    /// </summary>
    public double Level
    {
        get
        {
            Span<float> samples = stackalloc float[1024];
            if (!GetSamples(samples))
                return 0;
            double power = 0;
            foreach (float sample in samples)
                power += sample * sample;
            return Math.Min(1, Math.Sqrt(power / samples.Length));
        }
    }

    static bool noSamples;

    /// <summary>
    /// What a statistics overlay shows, by key: "video" and "audio" (FFmpeg's description of each stream, such as
    /// "Video: hevc (Main 10), yuv420p10le(tv), 1920x1080"), "container", "bitrate", "video_bitrate" and "audio_bitrate"
    /// (bits a second as the file gives them, 0 if not), "read_bytes" (read so far), "video_queue_bytes" and
    /// "audio_queue_bytes", "clock_ms" and "shown_ms" (the clock, and the time of the frame shown last),
    /// "decoder_threads", "threading" (frame, slice or none), "scale_threads" and "skip" (0 decoding everything, 1
    /// skipping the loop filter, 2 and every other frame nothing refers to, 3 all of those, to keep up). Empty once
    /// disposed, and with an adkmedia.dll too old to give them.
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

    /// <summary>
    /// The newest video frame when the GPU decoded it, to draw from where it is; the caller disposes it.
    /// </summary>
    /// <param name="lastNumber">The number of the frame taken last, or 0: that frame isn't given again.</param>
    /// <param name="frame">The frame, or null when there's none newer or the CPU decoded it.</param>
    /// <returns>Whether that settles it: false for a frame the CPU decoded, which <see cref="CopyPlanes"/> gives.</returns>
    public bool TakeGpuFrame(int lastNumber, out GpuVideoFrame frame)
    {
        frame = null;
        if (id == 0)
            return true;
        if (gpuReady != true)
            return false;
        void* hold;
        byte** planes = stackalloc byte*[3];
        int* values = stackalloc int[11];
        int taken = adk_media_take_planes(id, lastNumber, &hold, planes, values);
        if (taken == 1)
            frame = new GpuVideoFrame(hold, planes, values);
        return taken != 2;
    }

    internal static void Release(nint hold) => adk_media_release_planes(hold);

    void Poll()
    {
        if (id == 0)
            return;
        AspectRatio = ReadAspect();
        PollSubtitle();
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
    /// Stops the player and frees what it holds, so another can open. Disposing it again does nothing. A player waiting
    /// for its server is freed a moment later, on a thread of its own: this returns within about a second.
    /// </summary>
    public void Dispose()
    {
        if (id == 0)
            return;
        XboxApp.Frame -= Poll;
        adk_media_close(id);
        MediaIo.Forget(token);
        id = 0;
        Subtitle = null;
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
    [DllImport(Dll, EntryPoint = "#27")]
    static extern int adk_media_open_options([MarshalAs(UnmanagedType.LPUTF8Str)] string url,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string options, int token);
    [DllImport(Dll, EntryPoint = "#28")] static extern int adk_media_cancel(int token);
    [DllImport(Dll, EntryPoint = "#30")] static extern int adk_media_aspect(int id, int* aspect);
    [DllImport(Dll, EntryPoint = "#31")] static extern int adk_media_tracks(int id, int kind, byte* buffer, int bytes);
    [DllImport(Dll, EntryPoint = "#32")] static extern int adk_media_track(int id, int kind);
    [DllImport(Dll, EntryPoint = "#33")] static extern int adk_media_set_track(int id, int kind, int track);
    [DllImport(Dll, EntryPoint = "#34")] static extern int adk_media_subtitle(int id, int number, byte* text, int bytes, int* picture);
    [DllImport(Dll, EntryPoint = "#35")] static extern int adk_media_subtitle_pixels(int id, int number, byte* pixels, int stride);
    [DllImport(Dll, EntryPoint = "#36")] static extern int adk_media_samples(int id, float* samples, int count);
    [DllImport(Dll, EntryPoint = "#37")] static extern int adk_media_spectrum(int id, float* bands, int count);

    [DllImport(Dll, EntryPoint = "#38")] static extern int adk_media_set_gpu(nint gpu);
    [DllImport(Dll, EntryPoint = "#39")] static extern int adk_media_take_planes(int id, int last, void** hold, byte** planes, int* frame);
    [DllImport(Dll, EntryPoint = "#40")] static extern int adk_media_release_planes(nint hold);

    [DllImport("__Internal")] static extern nint adk_native_gpu();
    [DllImport("__Internal")] static extern nint adk_native_log_sink();
}
