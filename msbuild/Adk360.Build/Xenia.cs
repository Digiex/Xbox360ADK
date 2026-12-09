// adk360 run <package> [--seconds <s>] [--headless]: runs an app's package in xenia-edge and prints the app's log
// (default.log, which the host writes beside default.xex) as it's written. xenia runs --unattended, with its window unless --headless,
// and with writable code segments, which the runtime's JIT needs. It's stopped after --seconds (default: when it's
// closed), or when the app has ended (the host logs "exit: status"). Xenia is an emulator: an app that runs there may
// still fail on the console, and its timings aren't the console's. Xenia's path is the Xenia setting.
using System;
using System.Diagnostics;
using System.IO;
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

    // Runs the package and gives its log; each new line of it goes to onLine as it's written.
    public static string Start(string package, double seconds, bool headless, Action<string> onLine)
    {
        string xenia = Settings.Require("Xenia");
        package = Path.GetFullPath(package);
        string xex = Path.Combine(package, "default.xex");
        if (!File.Exists(xex))
            throw new FileNotFoundException($"no default.xex in {package}");
        string logFile = Path.Combine(package, "default.log"), xeniaLog = Path.Combine(package, "xenia.log");
        File.Delete(logFile);
        File.Delete(xeniaLog);
        // xenia's own console output (its log, warnings) is xenia.log's: dropped here, so the app's log is what shows.
        var start = new ProcessStartInfo(xenia) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string argument in new[]
        {
            "--unattended=true", $"--disable_ui={(headless ? "true" : "false")}", $"--log_file={xeniaLog}", "--log_level=2",
            "--flush_log=true", "--allow_game_relative_writes=true", "--writable_code_segments=true", xex,
        })
            start.ArgumentList.Add(argument);
        using Process process = Process.Start(start);
        process.OutputDataReceived += (_, _) => { };
        process.ErrorDataReceived += (_, _) => { };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        // Ctrl+C ends xenia too, so it isn't left running.
        ConsoleCancelEventHandler cancel = (_, _) => { try { process.Kill(true); } catch (InvalidOperationException) { } };
        Console.CancelKeyPress += cancel;
        try
        {
            var watch = Stopwatch.StartNew();
            int shown = 0;
            while (!process.HasExited && watch.Elapsed.TotalSeconds < seconds)
            {
                Thread.Sleep(1000);
                string text = ReadShared(logFile);
                if (text == null)
                    continue;
                int end = text.LastIndexOf('\n') + 1;
                if (end > shown)
                {
                    foreach (string line in text.Substring(shown, end - shown).Split('\n', StringSplitOptions.RemoveEmptyEntries))
                        onLine(line.TrimEnd('\r'));
                    shown = end;
                }
                if (text.Contains("exit: status"))
                    break;
            }
            if (!process.HasExited)
                process.Kill(true);
        }
        finally
        {
            Console.CancelKeyPress -= cancel;
        }
        return ReadShared(logFile) ?? $"no default.log: see {xeniaLog}\n";
    }

    // A file the host may still be writing.
    static string ReadShared(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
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
