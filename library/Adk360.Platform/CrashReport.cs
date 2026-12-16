// Tells the user that the app ended by itself, in the console's own message box, rather than leave them looking at the
// dashboard.
//
// - An exception on the UI thread that nothing handled: XboxApp.Run goes on presenting frames, shows the box, and ends
//   once it's answered.
// - An end nothing in the app could show a box for (an exception on another thread, the JIT's pool full, an abort in
//   the runtime) is written to game:\last-exit.txt as it happens, by the host or here, and the box is shown the next
//   time the app starts, once its first frame is up:
//
//       status=<the exit status, decimal>
//       reason=<one line>
//       <anything else worth showing: what was running, addresses>
//
//   A native fault that stops the title in the console's own crash screen, a hang and the power switch write nothing.
//
// The box never keeps the app from ending. It's closed if nobody answers it, and an app that keeps ending soon after it
// starts (a dashboard the console starts again and again, say) shows it three times in a row and then ends without:
// game:\crash-boxes.txt holds the count, and goes once the app has run for a minute or ended as it meant to.
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Adk360.Platform;

/// <summary>
/// The texts of the message box the kit shows when the app ended by itself (<see cref="XboxApp.CrashText"/>), in English
/// by default: an app sets its own language's. Each is a format string (<see cref="string.Format(string, object[])"/>).
/// </summary>
/// <remarks>
/// The console's box takes 42 characters of title and 383 of text: what's longer is cut, the details first.
/// </remarks>
public sealed class CrashText
{
    /// <summary>
    /// The app's name, <c>{0}</c> in <see cref="Title"/>. Null, the default, for the app's assembly's title.
    /// </summary>
    public string AppName { get; set; }
    /// <summary>
    /// The box's title; <c>{0}</c> is the app's name.
    /// </summary>
    public string Title { get; set; } = "{0} has stopped";
    /// <summary>
    /// The text when an exception ended the app: <c>{0}</c> is the exception (its type and message), <c>{1}</c> the
    /// first lines of where it was thrown, <c>{2}</c> the exit code, <c>{3}</c> where the log is.
    /// </summary>
    public string Exception { get; set; } = "{0}\n{1}\nExit code {2}. Log: {3}";
    /// <summary>
    /// The text at the start after the app ended by itself: <c>{0}</c> is the reason, <c>{1}</c> the details,
    /// <c>{2}</c> the exit code, <c>{3}</c> where that run's log is.
    /// </summary>
    public string LastExit { get; set; } = "Last time, the app ended by itself: {0}\n{1}\nExit code {2}. Log: {3}";
    /// <summary>
    /// The box's one button.
    /// </summary>
    public string Button { get; set; } = "OK";
    /// <summary>
    /// Where the app's log is, as the box shows it.
    /// </summary>
    public string Log { get; set; } = @"game:\default.log";
    /// <summary>
    /// Where the log of the run before is, which the host keeps as this one starts its own.
    /// </summary>
    public string LastLog { get; set; } = @"game:\default.log.last";
}

/// <summary>
/// The data of <see cref="XboxApp.Crashed"/>: how the app ended, and whether a box is about to say so.
/// </summary>
public sealed class CrashEventArgs : EventArgs
{
    internal CrashEventArgs(Exception exception, bool wasLastRun, int exitCode, string reason, string details)
    {
        Exception = exception;
        WasLastRun = wasLastRun;
        ExitCode = exitCode;
        Reason = reason;
        Details = details;
    }

    /// <summary>
    /// The exception that's ending the app; null when it was the last run that ended (<see cref="WasLastRun"/>).
    /// </summary>
    public Exception Exception { get; }
    /// <summary>
    /// Whether it was the app's last run that ended, and this one goes on; false when this run is ending.
    /// </summary>
    public bool WasLastRun { get; }
    /// <summary>
    /// The exit code: 1 for an exception, else the console's status, such as 0xC0000005 for a bad memory access.
    /// </summary>
    public int ExitCode { get; }
    /// <summary>
    /// Why, in a line: the exception's type and message, or the host's reason.
    /// </summary>
    public string Reason { get; }
    /// <summary>
    /// What else is known: where the exception was thrown, or the host's details. It may be empty.
    /// </summary>
    public string Details { get; }
    /// <summary>
    /// Whether the kit shows its box after the event; a handler that tells the user itself sets it to false. It starts
    /// as <see cref="XboxApp.ShowsCrashBox"/>, and as false when the app keeps ending soon after it starts.
    /// </summary>
    public bool ShowsBox { get; set; }
}

static class CrashReport
{
    // XAM's box cuts what's longer.
    internal const int MaxTitle = 42, MaxText = 383;
    const int StackLines = 4, StackLineLength = 60;
    // Boxes shown in a row to an app that keeps ending within SettledMs of its start.
    internal const int MaxInARow = 3;
    const int SettledMs = 60_000;

    static string LastExitPath => Path.Combine(AppContext.BaseDirectory, "last-exit.txt");
    static string CountPath => Path.Combine(AppContext.BaseDirectory, "crash-boxes.txt");

    static int inARow;
    static bool settled;

    internal static string AppName { get; set; } = "";

    /// <summary>
    /// At the start: reads how the last run ended, if it ended by itself, and forgets it. Null when it didn't.
    /// </summary>
    public static CrashEventArgs TakeLastExit()
    {
        settled = false;
        inARow = 0;
        try
        {
            if (File.Exists(CountPath))
                int.TryParse(File.ReadAllText(CountPath), NumberStyles.Integer, CultureInfo.InvariantCulture, out inARow);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.WriteLine($"CrashReport: {e.Message}");
        }
        string text = null;
        try
        {
            if (!File.Exists(LastExitPath))
                return null;
            text = File.ReadAllText(LastExitPath);
            // Deleted before anything is shown: a report that ends the app too mustn't come back at each start.
            File.Delete(LastExitPath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.WriteLine($"CrashReport: last-exit.txt: {e.Message}");
        }
        if (text == null)
            return null;
        CrashEventArgs last = Parse(text);
        Console.WriteLine($"CrashReport: the last run ended by itself: {Code(last.ExitCode)}, {last.Reason}");
        return last;
    }

    internal static CrashEventArgs Parse(string text)
    {
        long status = 0;
        string reason = "";
        var details = new StringBuilder();
        int at = 0;
        foreach (string line in text.Replace("\r", "").Split('\n'))
        {
            if (at < 2 && line.StartsWith("status=", StringComparison.Ordinal))
                long.TryParse(line.AsSpan(7), NumberStyles.Integer, CultureInfo.InvariantCulture, out status);
            else if (at < 2 && line.StartsWith("reason=", StringComparison.Ordinal))
                reason = line.Substring(7).Trim();
            else
                details.Append(line).Append('\n');
            at++;
        }
        return new CrashEventArgs(null, true, unchecked((int)status), reason, details.ToString().Trim());
    }

    /// <summary>
    /// Leaves word of this run's end for the next start.
    /// </summary>
    public static void WriteLastExit(CrashEventArgs crash)
    {
        try
        {
            File.WriteAllText(LastExitPath, $"status={crash.ExitCode.ToString(CultureInfo.InvariantCulture)}\nreason={OneLine(crash.Reason)}\n{crash.Details}\n");
        }
        catch (Exception e)
        {
            Console.WriteLine($"CrashReport: last-exit.txt: {e.Message}");
        }
    }

    /// <summary>
    /// An exception that ends the process at once: on a thread of the app's own, or before there was a window.
    /// </summary>
    public static void OnUnhandled(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.IsTerminating && e.ExceptionObject is Exception exception && XboxApp.ShowsCrashBox && inARow < MaxInARow)
            WriteLastExit(FromException(exception));
    }

    public static CrashEventArgs FromException(Exception e)
    {
        // What was thrown first, not the exceptions wrapped around it on the way.
        Exception first = e is AggregateException or System.Reflection.TargetInvocationException or TypeInitializationException ? e.GetBaseException() : e;
        var stack = (first.StackTrace ?? "").Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0)
            .Take(StackLines).Select(line =>
            {
                // Without its file: the method is what fits.
                int file = line.IndexOf(") in ", StringComparison.Ordinal);
                return Cut(file >= 0 ? line.Substring(0, file + 1) : line, StackLineLength);
            });
        return new CrashEventArgs(e, false, 1, OneLine($"{first.GetType().Name}: {first.Message}"), string.Join("\n", stack));
    }

    static string OneLine(string text) => (text ?? "").Replace("\r", "").Replace('\n', ' ').Trim();

    static string Code(int code) => code is >= 0 and <= 0xFFFF ? code.ToString(CultureInfo.InvariantCulture) : $"0x{code:X8}";

    /// <summary>
    /// Raises the app's event and says whether to show the box, which it counts.
    /// </summary>
    public static bool Announce(CrashEventArgs crash, EventHandler<CrashEventArgs> handlers)
    {
        crash.ShowsBox = XboxApp.ShowsCrashBox && inARow < MaxInARow;
        if (XboxApp.ShowsCrashBox && inARow >= MaxInARow)
            Console.WriteLine($"CrashReport: no box: the app has ended soon after its start {inARow} times in a row");
        try
        {
            handlers?.Invoke(null, crash);
        }
        catch (Exception e)
        {
            Console.WriteLine($"CrashReport: XboxApp.Crashed's handler: {e}");
        }
        if (!crash.ShowsBox || !Guide.IsAvailable)
            return false;
        Count();
        return true;
    }

    internal static void Count()
    {
        inARow++;
        try
        {
            File.WriteAllText(CountPath, inARow.ToString(CultureInfo.InvariantCulture));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.WriteLine($"CrashReport: crash-boxes.txt: {e.Message}");
        }
    }

    /// <summary>
    /// Once a frame, and as the app ends as it meant to (<paramref name="ending"/>): forgets the boxes shown in a row
    /// once the app has run for a minute.
    /// </summary>
    public static void Settle(double ranMs, bool ending = false)
    {
        if (!ending && (settled || ranMs < SettledMs))
            return;
        settled = true;
        if (inARow == 0)
            return;
        inARow = 0;
        if (ending)
            DeleteCount();
        else
            System.Threading.ThreadPool.QueueUserWorkItem(_ => DeleteCount());
    }

    static void DeleteCount()
    {
        try
        {
            File.Delete(CountPath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.WriteLine($"CrashReport: crash-boxes.txt: {e.Message}");
        }
    }

    /// <summary>
    /// The box's title and text, cut to what XAM shows: the details first, then the reason, so the exit code and the
    /// log's place stay.
    /// </summary>
    public static (string Title, string Text) Texts(CrashEventArgs crash)
    {
        CrashText texts = XboxApp.CrashText;
        string format = crash.WasLastRun ? texts.LastExit : texts.Exception;
        string Text(string reason, string details) => Format(format, reason, details, Code(crash.ExitCode), crash.WasLastRun ? texts.LastLog : texts.Log);
        string details = crash.Details, reason = crash.Reason;
        string text = Text(reason, details);
        if (text.Length > MaxText)
        {
            details = Cut(details, details.Length - (text.Length - MaxText));
            text = Text(reason, details);
        }
        if (text.Length > MaxText)
            text = Text(Cut(reason, reason.Length - (text.Length - MaxText)), details);
        return (Cut(Format(texts.Title, texts.AppName ?? AppName), MaxTitle), Cut(text, MaxText));
    }

    static string Format(string format, params object[] values)
    {
        try
        {
            return string.Format(CultureInfo.InvariantCulture, format, values);
        }
        catch (FormatException)
        {
            // A translation's mistake mustn't lose the report.
            return string.Join("\n", values);
        }
    }

    internal static string Cut(string text, int length) =>
        text.Length <= length ? text : length <= 3 ? "" : text.Substring(0, length - 3) + "...";
}
