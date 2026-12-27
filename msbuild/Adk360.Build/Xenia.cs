// adk360 run <package> [--seconds <s>] [--headless]: runs an app's package in xenia-edge and prints the app's log
// (default.log, which the host writes beside default.xex) as it's written. xenia runs --unattended, with its window unless --headless,
// and with writable code segments, which the runtime's JIT needs. It's stopped after --seconds (default: when it's
// closed), or when the app has ended (the host logs "exit: status"). Xenia is an emulator: an app that runs there may
// still fail on the console, and its timings aren't the console's. Xenia's path is the Xenia setting.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

static class Xenia
{
    public static int Run(string[] args)
    {
        string package = null;
        double seconds = double.PositiveInfinity;
        bool headless = false;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--seconds" when i + 1 < args.Length:
                    seconds = double.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture);
                    break;
                case "--headless":
                    headless = true;
                    break;
                default:
                    if (package != null || args[i].StartsWith("--"))
                        throw new ArgumentException($"run: unexpected {args[i]}");
                    package = args[i];
                    break;
            }
        }
        if (package == null)
            throw new ArgumentException("usage: run <package> [--seconds <s>] [--headless]");
        string log = Start(package, seconds, headless, Console.WriteLine);
        if (log.StartsWith("no default.log"))
            Console.Write(log);
        return 0;
    }

    // Runs the package and gives its log; each new line of it goes to onLine as it's written. xenia and more: another
    // xenia than the setting's, and its own arguments (XeniaDownload.cs).
    public static string Start(string package, double seconds, bool headless, Action<string> onLine, string xenia = null, string[] more = null)
    {
        xenia ??= Settings.Require("Xenia");
        if (!File.Exists(xenia))
            throw new FileNotFoundException($"no xenia at {xenia}, which the Xenia setting names: adk360 configure --xenia <path>");
        package = Path.GetFullPath(package);
        string xex = Path.Combine(package, "default.xex");
        if (!File.Exists(xex))
            throw new FileNotFoundException($"no default.xex in {package}");
        string logFile = Path.Combine(package, "default.log"), xeniaLog = Path.Combine(package, "xenia.log");
        File.Delete(logFile);
        File.Delete(xeniaLog);
        // xenia's own console output (its log, warnings) is xenia.log's: not shown, so the app's log is what shows. Its
        // last lines are kept for when there's no log, as when xenia itself didn't start.
        string display = headless ? XeniaDownload.VirtualDisplay() : null;
        var start = new ProcessStartInfo(display ?? xenia) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        if (display != null)
        {
            start.ArgumentList.Add("-a");
            start.ArgumentList.Add(xenia);
        }
        foreach (string argument in more ?? Array.Empty<string>())
            start.ArgumentList.Add(argument);
        foreach (string argument in new[]
        {
            "--unattended=true", $"--disable_ui={(headless ? "true" : "false")}", $"--log_file={xeniaLog}", "--log_level=2",
            "--flush_log=true", "--allow_game_relative_writes=true", "--writable_code_segments=true", xex,
        })
            start.ArgumentList.Add(argument);
        using Process process = Process.Start(start);
        var last = new Queue<string>();
        void Keep(string line)
        {
            if (string.IsNullOrWhiteSpace(line))
                return;
            lock (last)
            {
                last.Enqueue(line);
                if (last.Count > 10)
                    last.Dequeue();
            }
        }
        process.OutputDataReceived += (_, e) => Keep(e.Data);
        process.ErrorDataReceived += (_, e) => Keep(e.Data);
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        // Ctrl+C ends xenia too, so it isn't left running.
        ConsoleCancelEventHandler cancel = (_, _) => { try { process.Kill(true); } catch (InvalidOperationException) { } };
        Console.CancelKeyPress += cancel;
        try
        {
            var watch = Stopwatch.StartNew();
            var follower = new LogFollower();
            while (!process.HasExited && watch.Elapsed.TotalSeconds < seconds)
            {
                Thread.Sleep(1000);
                byte[] log = ReadSharedBytes(logFile);
                if (log == null)
                    continue;
                bool ended = false;
                foreach (string line in follower.NewLines(log))
                {
                    onLine(line);
                    ended |= line.Contains("exit: status");
                }
                if (ended)
                    break;
            }
            if (!process.HasExited)
                process.Kill(true);
        }
        finally
        {
            Console.CancelKeyPress -= cancel;
        }
        if (ReadShared(logFile) is string written)
            return written;
        process.WaitForExit(2000);
        lock (last)
            return $"no default.log: see {xeniaLog}\n" + string.Concat(last.Select(l => $"  xenia: {l}\n"));
    }

    // A file the host may still be writing.
    static string ReadShared(string path) => ReadSharedBytes(path) is byte[] bytes ? Encoding.UTF8.GetString(bytes) : null;

    static byte[] ReadSharedBytes(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var bytes = new MemoryStream();
            stream.CopyTo(bytes);
            return bytes.ToArray();
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }
}

// The lines a log has got since it was last read. xsdk's log stops growing at 1 MB: from there the newest lines go over
// the oldest, after the first 256 KB, and a mark after the newest says so (xsdk src/log_round.h). Lines written between
// two reads that the log has gone all the way round in are missed.
sealed class LogFollower
{
    static readonly byte[] Mark = Encoding.ASCII.GetBytes("\n==== log: the newest line is above, the oldest kept below ====\n");
    static readonly byte[] Full = Encoding.ASCII.GetBytes("\n==== log: full at 1 MB, so it goes on further up, over the oldest lines ====\n");
    byte[] last = Array.Empty<byte>();
    int shown;

    public List<string> NewLines(byte[] log)
    {
        var lines = new List<string>();
        int mark = log.AsSpan().IndexOf(Mark);
        int end = mark >= 0 ? mark : log.AsSpan().LastIndexOf((byte)'\n') + 1;
        if (mark >= 0 && mark < shown || mark >= 0 && last.AsSpan().IndexOf(Mark) < 0)
        {
            // It has gone round: the rest up to the file's end, then from the first line that isn't what was there.
            int full = log.AsSpan().LastIndexOf(Full);
            Add(lines, log, shown, full >= 0 ? full : log.Length);
            int same = log.AsSpan().CommonPrefixLength(last);
            shown = Math.Min(end, log.AsSpan(0, Math.Min(same, end)).LastIndexOf((byte)'\n') + 1);
        }
        if (end > shown)
        {
            Add(lines, log, shown, end);
            shown = end;
        }
        last = log;
        return lines;
    }

    static void Add(List<string> lines, byte[] log, int from, int to)
    {
        if (to > from)
            foreach (string line in Encoding.UTF8.GetString(log, from, to - from).Split('\n', StringSplitOptions.RemoveEmptyEntries))
                if (line.TrimEnd().Length > 0)
                    lines.Add(line.TrimEnd('\r'));
    }
}
