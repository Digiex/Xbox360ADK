// adk360 devkit <package> [--name <name>] [--folder <console folder>] [--seconds <s>] [--out <folder>]
//   [--fetch <folder>]: runs an app's package on a console with XBDM (a devkit, or an RGH console with DashLaunch's
// XBDM) and brings back its log and output.
//
// The package goes as it is: the XEX files elf2xex.py and Adk360.Build nidll write (default.xex, the .ni.dll images,
// adkmedia.dll), unencrypted and unsigned, load on the RGLoader devkit unconverted (docs/getting-started.md, "Run
// it"). Every file but *.log is sent to <console folder>\<name>: HDD:\DEVKIT, where a devkit keeps its titles, unless
// --folder names another (HDD:\Apps on an RGH console, say). The --fetch folder (out) is emptied there. The console is
// rebooted first (a running title holds its files) and again to start the app at once. The run ends when the app's
// default.log holds an "exit: status" line (the host writes it as the app ends) or after --seconds (300). default.log,
// the console's debug output (debug.txt) and the --fetch folder's files are copied to --out (devkit-<name> here).
// The console's address is the Devkit setting.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

sealed class Xbdm : IDisposable
{
    const int Port = 730;
    static readonly string[] Dashboards = { "dash.xex", "xshell.xex" };
    static readonly Encoding Latin1 = Encoding.Latin1;

    readonly TcpClient client;
    readonly NetworkStream stream;
    readonly byte[] buffer = new byte[65536];
    int start, end;

    Xbdm(string host, int timeoutSeconds)
    {
        client = new TcpClient();
        if (!client.ConnectAsync(host, Port).Wait(TimeSpan.FromSeconds(timeoutSeconds)))
        {
            client.Dispose();
            throw new IOException($"XBDM at {host} didn't answer");
        }
        Timeout = timeoutSeconds;
        stream = client.GetStream();
        Expect(Line(), "201");
    }

    public static Xbdm Connect(string host, int timeoutSeconds = 30) => new Xbdm(host, timeoutSeconds);

    public int Timeout
    {
        set => client.ReceiveTimeout = client.SendTimeout = value * 1000;
    }

    public void Dispose() => client.Dispose();

    int Fill()
    {
        if (start == end)
        {
            // Emptied before the read: a read that times out leaves nothing of the last one to be read again.
            start = end = 0;
            end = stream.Read(buffer, 0, buffer.Length);
            if (end == 0)
                throw new IOException("XBDM closed the connection");
        }
        return end - start;
    }

    public string Line()
    {
        var line = new List<byte>();
        while (true)
        {
            Fill();
            int newline = Array.IndexOf(buffer, (byte)'\n', start, end - start);
            if (newline < 0)
            {
                line.AddRange(buffer.AsSpan(start, end - start).ToArray());
                start = end;
                continue;
            }
            line.AddRange(buffer.AsSpan(start, newline - start).ToArray());
            start = newline + 1;
            return Latin1.GetString(line.ToArray()).TrimEnd('\r');
        }
    }

    public byte[] ReadExact(int count)
    {
        var data = new byte[count];
        for (int got = 0; got < count;)
        {
            int n = Math.Min(Fill(), count - got);
            Array.Copy(buffer, start, data, got, n);
            start += n;
            got += n;
        }
        return data;
    }

    static string Expect(string response, params string[] codes)
    {
        if (!codes.Any(response.StartsWith))
            throw new IOException("XBDM: " + response);
        return response;
    }

    void Send(string text) => stream.Write(Latin1.GetBytes(text + "\r\n"));

    public string Command(string text, params string[] codes)
    {
        Send(text);
        return Expect(Line(), codes.Length > 0 ? codes : new[] { "200" });
    }

    public List<string> Multiline(string text)
    {
        Command(text, "202");
        var lines = new List<string>();
        for (string line = Line(); line != "."; line = Line())
            lines.Add(line);
        return lines;
    }

    public void SendFile(string remote, byte[] data)
    {
        Command($"sendfile name=\"{remote}\" length=0x{data.Length:x}", "204");
        stream.Write(data);
        Expect(Line(), "200");
    }

    public byte[] GetFile(string remote)
    {
        Send($"getfile name=\"{remote}\"");
        if (!Line().StartsWith("203"))
            return null;
        int size = BitConverter.ToInt32(ReadExact(4));
        return ReadExact(size);
    }

    public void MakeDirectory(string remote) => Command($"mkdir name=\"{remote}\"", "200", "410");

    public void Delete(string remote) => Command($"delete name=\"{remote}\"", "200", "402");

    public List<string> List(string remote)
    {
        try
        {
            return Multiline($"dirlist name=\"{remote}\"").Select(l => Regex.Match(l, "name=\"([^\"]*)\"").Groups[1].Value).ToList();
        }
        catch (IOException)
        {
            return new List<string>();
        }
    }

    public string RunningTitle()
    {
        try
        {
            return Multiline("xbeinfo running").FirstOrDefault(l => l.StartsWith("name=\""))?[6..^1];
        }
        catch (IOException)
        {
            return null;
        }
    }

    // A connection once XBDM answers again, after a reboot.
    static Xbdm WaitFor(string host, int seconds = 120)
    {
        var watch = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                return Connect(host, 5);
            }
            catch (Exception e) when (e is IOException or SocketException or AggregateException)
            {
                if (watch.Elapsed.TotalSeconds > seconds)
                    throw new IOException($"XBDM at {host} didn't answer for {seconds} s");
                Thread.Sleep(2000);
            }
        }
    }

    // The console's debug output (DbgPrint), written to path until stop.
    static void Listen(string host, string path, CancellationToken stop)
    {
        using var output = new StreamWriter(path, false, new UTF8Encoding(false)) { AutoFlush = true };
        while (!stop.IsCancellationRequested)
        {
            try
            {
                using Xbdm x = Connect(host, 5);
                x.Command("notify", "205");
                x.Timeout = 1;
                while (!stop.IsCancellationRequested)
                {
                    string line;
                    try
                    {
                        line = x.Line();
                    }
                    catch (IOException e) when (e.InnerException is SocketException { SocketErrorCode: SocketError.TimedOut })
                    {
                        continue;
                    }
                    if (line.StartsWith("debugstr "))
                    {
                        Match m = Regex.Match(line, "string=(.*)$");
                        if (m.Success)
                            line = m.Groups[1].Value;
                    }
                    output.WriteLine(FormattableString.Invariant($"{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0:F1} {line}"));
                }
            }
            catch (Exception e) when (e is IOException or SocketException or AggregateException)
            {
                Thread.Sleep(1000);
            }
        }
    }

    public static int Run(string[] args)
    {
        string package = null, name = null, folder = @"HDD:\DEVKIT", outDir = null, fetch = "out";
        double seconds = 300;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--name" when i + 1 < args.Length: name = args[++i]; break;
                case "--folder" when i + 1 < args.Length: folder = args[++i]; break;
                case "--seconds" when i + 1 < args.Length: seconds = double.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture); break;
                case "--out" when i + 1 < args.Length: outDir = args[++i]; break;
                case "--fetch" when i + 1 < args.Length: fetch = args[++i]; break;
                default:
                    if (package != null || args[i].StartsWith("--"))
                        throw new ArgumentException($"devkit: unexpected {args[i]}");
                    package = args[i];
                    break;
            }
        }
        if (package == null)
            throw new ArgumentException("usage: devkit <package> [--name <name>] [--folder <console folder>] [--seconds <s>] [--out <folder>] [--fetch <folder>]");
        package = Path.GetFullPath(package);
        // The app's name: app.txt's first line, the app's assembly.
        name ??= File.ReadLines(Path.Combine(package, "app.txt")).First().Trim();
        outDir = Path.GetFullPath(outDir ?? $"devkit-{name}");
        // A drive and its folders, such as HDD:\DEVKIT or Usb0:\Apps; the app goes in a folder of its name there.
        folder = folder.Replace('/', '\\').TrimEnd('\\');
        if (!Regex.IsMatch(folder, @"^[A-Za-z0-9]+:(\\[^\\:*?""<>|]+)*$"))
            throw new ArgumentException($@"devkit: --folder {folder} isn't a console folder such as HDD:\DEVKIT");
        return RunPackage(Settings.Require("Devkit"), package, $@"{folder}\{name}", outDir, seconds, fetch, Console.WriteLine) ? 0 : 1;
    }

    // Runs the package from remote and copies back what it wrote; false when no log came back.
    public static bool RunPackage(string host, string package, string remote, string outDir, double seconds, string fetch, Action<string> say)
    {
        string root = remote.TrimEnd('\\');
        Directory.CreateDirectory(outDir);
        Xbdm x = WaitFor(host);
        string running = x.RunningTitle();
        say($"running: {running}");
        bool atDashboard = running != null && Dashboards.Contains(running.Replace('/', '\\').Split('\\').Last().ToLowerInvariant());
        if (!atDashboard)
        {
            x.Command("reboot");
            x.Dispose();
            Thread.Sleep(5000);
            x = WaitFor(host);
        }
        int sent = 0;
        using (x)
        {
            // XBDM takes longer than WaitFor's 5 s to answer a large file's upload.
            x.Timeout = 600;
            string[] parts = root.Split('\\');
            for (int i = 2; i <= parts.Length; i++)
                x.MakeDirectory(string.Join('\\', parts.Take(i)));
            foreach (string folder in new[] { package }.Concat(Directory.GetDirectories(package, "*", SearchOption.AllDirectories)))
            {
                string relative = Path.GetRelativePath(package, folder);
                string target = relative == "." ? root : root + "\\" + relative.Replace(Path.DirectorySeparatorChar, '\\');
                if (relative != ".")
                    x.MakeDirectory(target);
                if (relative.Split(Path.DirectorySeparatorChar)[0] == fetch)
                {
                    foreach (string file in x.List(target))
                        x.Delete(target + "\\" + file);
                    continue;
                }
                foreach (string file in Directory.GetFiles(folder).OrderBy(f => f, StringComparer.Ordinal))
                {
                    string fileName = Path.GetFileName(file);
                    if (fileName.EndsWith(".log", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (fileName.Length > 42)
                    {
                        // FATX names stop at 42 characters; XBDM answers 412.
                        say($"SKIPPED, name over 42 characters: {fileName}");
                        continue;
                    }
                    x.SendFile(target + "\\" + fileName, File.ReadAllBytes(file));
                    sent++;
                }
            }
            x.MakeDirectory(root + "\\" + fetch);
            try
            {
                x.Delete(root + "\\default.log");
            }
            catch (IOException)
            {
            }
        }
        say($"sent {sent} files to {root}");
        // Started a minute or more after a reboot, a title at 1080p output kept the TV black; started straight after
        // one, it showed. So reboot again and start it at once.
        using (Xbdm r = Connect(host))
            r.Command("reboot");
        Thread.Sleep(5000);
        WaitFor(host).Dispose();

        using var stop = new CancellationTokenSource();
        var listener = new Thread(() => Listen(host, Path.Combine(outDir, "debug.txt"), stop.Token)) { IsBackground = true };
        listener.Start();
        Thread.Sleep(1000);
        using (Xbdm m = Connect(host))
            m.Command($"magicboot title=\"{root}\\default.xex\" directory=\"{root}\"");
        say($"started {DateTime.Now:HH:mm:ss}");

        var watch = Stopwatch.StartNew();
        byte[] log = null;
        while (watch.Elapsed.TotalSeconds < seconds)
        {
            Thread.Sleep(5000);
            try
            {
                using Xbdm g = Connect(host, 10);
                log = g.GetFile(root + "\\default.log") ?? log;
            }
            catch (Exception e) when (e is IOException or SocketException or AggregateException)
            {
                continue;
            }
            if (log != null && Latin1.GetString(log).Contains("exit: status"))
                break;
        }
        stop.Cancel();
        if (log == null)
        {
            say("no log fetched: the app is still running, or never wrote one (debug.txt has the console's output)");
            return false;
        }
        File.WriteAllBytes(Path.Combine(outDir, "default.log"), log);
        say(Latin1.GetString(log).Contains("exit: status") ? "finished" : $"still running after {seconds} s; the log so far");
        using (Xbdm f = Connect(host, 60))
        {
            Directory.CreateDirectory(Path.Combine(outDir, fetch));
            foreach (string file in f.List(root + "\\" + fetch))
            {
                byte[] data = f.GetFile(root + "\\" + fetch + "\\" + file);
                if (data == null)
                    continue;
                File.WriteAllBytes(Path.Combine(outDir, fetch, file), data);
                say($"fetched {file} ({data.Length} bytes)");
            }
        }
        return true;
    }
}
