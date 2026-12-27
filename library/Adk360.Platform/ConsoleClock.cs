// The console's clock, set from the internet when it's plainly wrong. A console whose clock battery is dead or missing
// starts in the past after every power cut, and then no HTTPS server's certificate is valid yet. As Silverdash360 did
// it (its Services/TimeSync.cs): the time comes from Windows' time server over SNTP (RFC 4330), and the clock is set as
// the Xbox Dashboard sets it, in UTC, the time zone being applied only where it's shown, and the network stack is told.
// Never when Xbox Live sets the clock.
//
// Plainly wrong is older than the app: the build writes when it was made in app.txt (env:ADK360_BUILT, Adk360.Build).
// Only then is anything sent at the start. A clock that's wrong some other way shows as a certificate out of its dates
// (Certificates.cs), and the time is asked for then, once a run. SNTP isn't signed: whoever forges an answer could take
// the clock back to when a certificate long expired was valid. So an answer never takes it to before the app was made,
// and a clock newer than the app is only ever set forward.
using System;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace Adk360.Platform;

/// <summary>
/// The console's clock, which the kit sets from the internet when it's plainly wrong: HTTPS fails with a wrong clock, as
/// every server's certificate looks not valid yet, and a console with no working clock battery starts in the past after each
/// power cut.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="XboxApp.Run{TApp}"/> does it by itself (<see cref="SetsItself"/>), in the background: at the start, when the
/// clock is older than the app, and when a server's certificate is out of its dates, when it's only set forward. The time is <see cref="Server"/>'s.
/// A clock Xbox Live sets is left alone.
/// </para>
/// <para>
/// It takes a moment, longer when the network isn't up yet, and what's asked for before it is done fails. An app that
/// loads over HTTPS as it starts waits for <see cref="EnsureAsync"/> first.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// await ConsoleClock.EnsureAsync();      // at once when the clock is fine
/// string json = await http.GetStringAsync("https://example.com/feed.json");
/// </code>
/// </example>
public static class ConsoleClock
{
    [DllImport("xboxkrnl.exe", EntryPoint = "#249")] static extern unsafe int NtSetSystemTime(long* time, long* previous);
    // The Xbox Live app's message for its logon's state, as the Xbox Dashboard asks before it lets the clock be set.
    [DllImport("xam.xex", EntryPoint = "#500")] static extern uint XMsgInProcessCall(uint app, uint message, uint param1, uint param2);
    [DllImport("xam.xex", EntryPoint = "#123")] static extern void NetDll_XnpNoteSystemTime(uint caller);

    /// <summary>
    /// The time server asked: Windows' own.
    /// </summary>
    public const string Server = "time.windows.com";

    const int Port = 123, ReplyWaitMs = 3000;
    // Tries, and the wait before each after the first, doubling: a little over two minutes in all, as an app can start
    // before the network is up, when even the server's name can't be looked up.
    const int Attempts = 7, FirstRetryWaitMs = 2000;
    // Seconds from 1601, FILETIME's epoch, to 1900, NTP's.
    const long SecondsFrom1601To1900 = 9435484800L;
    // How far behind a clock that's newer than the app has to be to be set: certificates go by days.
    static readonly TimeSpan Tolerance = TimeSpan.FromHours(1);

    // An answer from later than this after the app was made is taken for a wrong one: the clock is only ever set forward, so
    // the kit wouldn't set it back.
    const int MostYears = 25;

    static readonly object runLock = new();
    static Task<bool> running;
    static bool datesChecked;
    // After a failure, how long before a certificate's dates make the kit try again: the network may be up by then.
    const int FailedWaitMs = 60_000;
    static long notBefore;

    /// <summary>
    /// Whether the kit sets a wrong clock by itself; on by default. An app that leaves it to its user turns it off before
    /// <see cref="XboxApp.Run{TApp}"/>, and calls <see cref="EnsureAsync"/> when the user wants it.
    /// </summary>
    public static bool SetsItself { get; set; } = true;

    // When the app was made, in UTC, less a day, as the PC that made it may be a little ahead; for a package from before the build wrote it, a day this code is newer than.
    static readonly DateTime built =
        DateTime.TryParse(Environment.GetEnvironmentVariable("ADK360_BUILT"), CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime made)
            ? made.AddDays(-1) : new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// Whether the clock is older than the app, so can't be right.
    /// </summary>
    public static bool IsWrong => DateTime.UtcNow < built;

    /// <summary>
    /// Sets the clock if it's older than the app, or waits for the kit to have done it. Can be called from any thread.
    /// </summary>
    /// <returns>Whether the clock can be right now: true at once when nothing's wrong with it, false when it couldn't be
    /// set, which takes over two minutes to say when there's no network (<c>WaitAsync</c> gives up sooner), or when it's
    /// Xbox Live's to set.</returns>
    public static Task<bool> EnsureAsync()
    {
        lock (runLock)
        {
            if (running != null)
                return running;
            return IsWrong && !XboxApp.IsDesktop ? Begin(true) : Task.FromResult(true);
        }
    }

    // At the app's start (XboxApp.Run).
    internal static void Start()
    {
        if (SetsItself && IsWrong)
            _ = EnsureAsync();
    }

    // A server's certificate was out of its dates: its fault, or the clock's. On the thread that found it.
    internal static void OnCertificateDates()
    {
        if (!SetsItself)
            return;
        lock (runLock)
        {
            if (running != null || (IsWrong ? Environment.TickCount64 < notBefore : datesChecked))
                return;
            datesChecked = true;
            Begin(IsWrong);
        }
    }

    // In runLock.
    static Task<bool> Begin(bool older)
    {
        Console.WriteLine(older
            ? $"ConsoleClock: {DateTime.UtcNow:u} is older than the app ({built:u}); asking {Server}"
            : $"ConsoleClock: a certificate wasn't valid, by its dates or by the app's own check, at {DateTime.UtcNow:u}; asking {Server}");
        // On the pool: whoever asked goes on. It can't end before running is set, as its end takes the lock.
        return running = Task.Run(() => Sync(older));
    }

    static async Task<bool> Sync(bool older)
    {
        try
        {
            if (SetByLive())
            {
                Console.WriteLine("ConsoleClock: not set: Xbox Live sets it");
                return false;
            }
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    IPAddress[] found = await Dns.GetHostAddressesAsync(Server, AddressFamily.InterNetwork).ConfigureAwait(false);
                    if (found.Length == 0)
                        throw new InvalidOperationException($"{Server} has no address");
                    DateTime now = Ask(new IPEndPoint(found[0], Port));
                    if (now < built)
                        throw new InvalidOperationException($"the server's time, {now:u}, is older than the app");
                    if (now > built.AddYears(MostYears))
                        throw new InvalidOperationException($"the server's time, {now:u}, is over {MostYears} years after the app was made");
                    if (!older && now - DateTime.UtcNow < Tolerance)
                    {
                        Console.WriteLine(DateTime.UtcNow - now < Tolerance ? "ConsoleClock: the clock is right: it's the server's certificate"
                            : $"ConsoleClock: the clock is ahead of {Server}'s {now:u}; it's only set forward, so set it in the console's settings");
                        return true;
                    }
                    Set(now);
                    Console.WriteLine($"ConsoleClock: set to {now:u} from {Server}");
                    return true;
                }
                catch (Exception e) when (attempt + 1 < Attempts && e is not EntryPointNotFoundException)
                {
                    if (attempt == 0)
                        Console.WriteLine($"ConsoleClock: {e.Message}; trying again");
                }
                await Task.Delay(FirstRetryWaitMs << attempt).ConfigureAwait(false);
                if (older && !IsWrong)
                {
                    Console.WriteLine("ConsoleClock: something else set the clock meanwhile");
                    return true;
                }
            }
        }
        catch (EntryPointNotFoundException)
        {
            // xenia.
            Console.WriteLine("ConsoleClock: not set: there's no call for it here (an emulator)");
            return false;
        }
        catch (Exception e)
        {
            Console.WriteLine($"ConsoleClock: not set: {e.Message}");
            return false;
        }
        finally
        {
            lock (runLock)
            {
                running = null;
                notBefore = Environment.TickCount64 + FailedWaitMs;
            }
        }
    }

    // A server's time, in UTC.
    internal static DateTime Ask(IPEndPoint server)
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        socket.Bind(new IPEndPoint(IPAddress.Any, 0));
        // A client's request: no leap warning, version 3, mode 3 (client), the rest zero but its transmit time. That's any
        // number: the server sends it back as the answer's originate time, which tells its answer to this request from
        // anything else sent to the port.
        byte[] request = new byte[48], reply = new byte[48];
        request[0] = 0x1B;
        Random.Shared.NextBytes(request.AsSpan(40, 8));
        long sent = Environment.TickCount64;
        socket.SendTo(request, server);
        do
        {
            long left = sent + ReplyWaitMs - Environment.TickCount64;
            if (left <= 0 || !socket.Poll((int)left * 1000, SelectMode.SelectRead))
                throw new TimeoutException($"no answer from the time server in {ReplyWaitMs} ms");
            EndPoint from = new IPEndPoint(IPAddress.Any, 0);
            Array.Clear(reply);
            socket.ReceiveFrom(reply, ref from);
            // Someone else's datagram, or an answer to an earlier try: the wait goes on.
        }
        while (!reply.AsSpan(24, 8).SequenceEqual(request.AsSpan(40, 8)));
        // The answer is half the round trip old by the time it's in.
        return Read(reply).AddMilliseconds((Environment.TickCount64 - sent) / 2);
    }

    // The transmit time of a server's answer.
    internal static DateTime Read(ReadOnlySpan<byte> reply)
    {
        int mode = reply[0] & 7, stratum = reply[1];
        // Seconds from 1900, then a 32-bit fraction.
        long seconds = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(reply[40..]);
        ulong fraction = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(reply[44..]);
        if (mode != 4 || stratum is 0 or > 15 || seconds == 0)
            throw new InvalidOperationException($"not a time server's answer (mode {mode}, stratum {stratum})");
        // The seconds wrap in 2036. This code is from after 1968, so a count in the lower half is from after the wrap.
        if (seconds < 0x80000000L)
            seconds += 1L << 32;
        return DateTime.FromFileTimeUtc((SecondsFrom1601To1900 + seconds) * TimeSpan.TicksPerSecond +
            (long)(fraction * TimeSpan.TicksPerSecond >> 32));
    }

    // The Xbox Dashboard's test, which takes a failure or 0x001510F1, not logged on, for no.
    static bool SetByLive()
    {
        uint result = XMsgInProcessCall(0xFC, 0x00058003, 0, 0);
        return (result & 0x80000000) == 0 && result != 0x001510F1;
    }

    static unsafe void Set(DateTime utc)
    {
        long time = utc.ToFileTimeUtc();
        int status = NtSetSystemTime(&time, null);
        if (status < 0)
            throw new InvalidOperationException($"the console refused the time (0x{status:X8})");
        NetDll_XnpNoteSystemTime(1);
        if ((DateTime.UtcNow - utc).Duration() > TimeSpan.FromMinutes(1))
            throw new InvalidOperationException("the console took the time, but its clock didn't change");
    }
}
