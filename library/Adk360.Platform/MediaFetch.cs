// Callback I/O for MediaPlayer.Open(url, fetch): the player reads the media, and every playlist, segment and key an HLS
// stream names, from the app instead of opening sockets of its own. Each time the player opens one of those URLs, or
// seeks in it, the native side (native\media\adk_media.c, "Callback I/O") posts a fetch; a thread here takes it and
// runs the app's fetch on a thread of its own, which writes the bytes from the asked offset on. The player holds at
// most 256 KB of a stream it hasn't read, and Write waits for room, so the app reads its source no faster than the
// player plays. Nothing goes over loopback, and nothing waits unread in XAM's network memory, which a title's sockets
// share, but what the app's own connection holds (docs/media.md, "Network memory").
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace Adk360.Platform;

/// <summary>
/// What the player asks of an app's source (<see cref="MediaPlayer.Open(string, Action{MediaFetch})"/>): the bytes of
/// <see cref="Url"/> from <see cref="Offset"/> on. The fetch calls <see cref="Start"/>, then <see cref="Write"/> as the
/// bytes come, and returns at the end; throwing fails it (the player sees a read error). It runs on a thread of its own
/// and may block.
/// </summary>
public sealed unsafe class MediaFetch
{
    readonly int stream, generation;
    bool started;

    // The player refused a start or write: it no longer wants these bytes.
    internal bool Stale { get; private set; }

    internal MediaFetch(int stream, int generation, string url, long offset, long end, CancellationToken cancelled)
    {
        this.stream = stream;
        this.generation = generation;
        Url = url;
        Offset = offset;
        End = end;
        Cancelled = cancelled;
    }

    /// <summary>The URL the player opened: the one given to Open, or one an HLS playlist names.</summary>
    public string Url { get; }

    /// <summary>The first byte wanted.</summary>
    public long Offset { get; }

    /// <summary>Where the bytes wanted end (exclusive), or -1 for the end of the resource.</summary>
    public long End { get; }

    /// <summary>Cancelled once the player no longer wants these bytes: it closed the stream, or seeks elsewhere.</summary>
    public CancellationToken Cancelled { get; }

    /// <summary>
    /// Says the fetch has begun: the whole resource's size in bytes (not what is left past <see cref="Offset"/>), or
    /// -1 if it isn't known, which leaves the player unable to seek in it. A first <see cref="Write"/> without it
    /// starts with -1.
    /// </summary>
    /// <exception cref="OperationCanceledException">The player no longer wants it.</exception>
    public void Start(long size)
    {
        if (started)
            return;
        started = true;
        if (MediaIo.adk_media_io_start(stream, generation, size, 0) < 0)
        {
            Stale = true;
            throw new OperationCanceledException(Cancelled);
        }
    }

    /// <summary>
    /// Hands data over, waiting while the player's buffer for the stream is full.
    /// </summary>
    /// <exception cref="OperationCanceledException">The player no longer wants it: stop fetching.</exception>
    public void Write(ReadOnlySpan<byte> data)
    {
        Start(-1);
        fixed (byte* bytes = data)
        {
            int at = 0;
            while (at < data.Length)
            {
                int taken = MediaIo.adk_media_io_write(stream, generation, bytes + at, data.Length - at, MediaIo.WriteWaitMs);
                if (taken < 0)
                {
                    Stale = true;
                    throw new OperationCanceledException(Cancelled);
                }
                at += taken;
            }
        }
    }

    // After the fetch returns or throws.
    internal void Finish(Exception failure)
    {
        int error = failure == null ? 0 : failure is System.IO.FileNotFoundException ? MediaIo.NotFound : MediaIo.IoError;
        if (!started && failure != null)
            MediaIo.adk_media_io_start(stream, generation, -1, error);
        else
            MediaIo.adk_media_io_end(stream, generation, error);
    }
}

// The thread that takes the player's fetches and runs the app's for each.
static unsafe class MediaIo
{
    internal const int WriteWaitMs = 200;
    const int NextWaitMs = 1000;
    const int Fetch = 1, Cancel = 2;
    // AVERROR(EIO) and AVERROR_HTTP_NOT_FOUND.
    internal const int IoError = -5;
    internal const int NotFound = -(0xF8 | ('4' << 8) | ('0' << 16) | ('4' << 24));

    static readonly object sync = new();
    // Each open's fetch by its token (adk_media_open_options); 0 is that of a DLL too old for them. Several only while one
    // open takes the place of another, given up or closing.
    static readonly Dictionary<int, Action<MediaFetch>> sources = new();
    static Thread thread;
    static readonly Dictionary<(int, int), CancellationTokenSource> running = new();

    // The fetch for the player opening now.
    internal static void Use(int token, Action<MediaFetch> source)
    {
        lock (sync)
        {
            sources[token] = source;
            if (thread != null)
                return;
            thread = new Thread(Run) { IsBackground = true, Name = "Media fetches" };
            thread.Start();
        }
    }

    internal static void Rename(int token, int to)
    {
        lock (sync)
        {
            if (sources.Remove(token, out Action<MediaFetch> source))
                sources[to] = source;
        }
    }

    // The player has closed, or didn't open.
    internal static void Forget(int token)
    {
        lock (sync)
            sources.Remove(token);
    }

    static int TokenOf(int stream)
    {
        try
        {
            return adk_media_io_token(stream);
        }
        catch (EntryPointNotFoundException)
        {
            return 0;
        }
    }

    static void Run()
    {
        int* streamGeneration = stackalloc int[2];
        long* range = stackalloc long[2];
        byte* url = stackalloc byte[4096];
        while (true)
        {
            int type = adk_media_io_next(NextWaitMs, streamGeneration, range);
            var key = (streamGeneration[0], streamGeneration[1]);
            if (type == Cancel)
            {
                lock (sync)
                {
                    if (running.Remove(key, out CancellationTokenSource gone))
                        gone.Cancel();
                }
            }
            else if (type == Fetch && adk_media_io_url(key.Item1, url, 4096) == 0)
            {
                var cancel = new CancellationTokenSource();
                Action<MediaFetch> source;
                int token = TokenOf(key.Item1);
                lock (sync)
                {
                    running[key] = cancel;
                    sources.TryGetValue(token, out source);
                }
                var request = new MediaFetch(key.Item1, key.Item2, Marshal.PtrToStringUTF8((nint)url), range[0], range[1], cancel.Token);
                new Thread(() => RunFetch(source, request, key)) { IsBackground = true, Name = "Media fetch" }.Start();
            }
        }
    }

    static void RunFetch(Action<MediaFetch> source, MediaFetch request, (int, int) key)
    {
        Exception failure = null;
        try
        {
            if (source == null)
                throw new InvalidOperationException("no fetch for the player's URLs");
            source(request);
        }
        catch (OperationCanceledException) when (request.Stale || request.Cancelled.IsCancellationRequested)
        {
            // The player no longer wants it.
        }
        catch (Exception e)
        {
            failure = e;
            Console.WriteLine($"MediaPlayer: fetching {request.Url} from {request.Offset} failed: {e.GetBaseException().Message}");
        }
        request.Finish(failure);
        lock (sync)
        {
            if (running.TryGetValue(key, out CancellationTokenSource mine) && mine.Token == request.Cancelled)
                running.Remove(key);
        }
    }

    const string Dll = "adkmedia.dll";
    [DllImport(Dll, EntryPoint = "#21")] internal static extern int adk_media_open_io([MarshalAs(UnmanagedType.LPUTF8Str)] string url);
    [DllImport(Dll, EntryPoint = "#22")] static extern int adk_media_io_next(int timeoutMs, int* streamGeneration, long* range);
    [DllImport(Dll, EntryPoint = "#23")] static extern int adk_media_io_url(int stream, byte* buffer, int bytes);
    [DllImport(Dll, EntryPoint = "#24")] internal static extern int adk_media_io_start(int stream, int generation, long size, int error);
    [DllImport(Dll, EntryPoint = "#25")] internal static extern int adk_media_io_write(int stream, int generation, byte* data, int bytes, int timeoutMs);
    [DllImport(Dll, EntryPoint = "#26")] internal static extern int adk_media_io_end(int stream, int generation, int error);
    [DllImport(Dll, EntryPoint = "#29")] static extern int adk_media_io_token(int stream);
}
