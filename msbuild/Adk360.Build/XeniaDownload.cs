// The xenia-edge an AOT build compiles on when the Xenia setting names none (docs/aot.md, "The xenia it compiles on"):
// one pinned release of has207/xenia-edge, so that a change there can't break a build. It's downloaded from GitHub once,
// checked against the SHA-256 below, and unpacked in <Settings.UserFolder>/xenia/<Release>, with its settings and
// caches in a folder of its own there: xenia would otherwise share, and rewrite, those of a xenia the user has.
//
// To move to another release: change Release and the hashes (gh release view <tag> -R has207/xenia-edge --json assets
// gives them), then compile the default images with an empty --image-cache on each OS, and run the app.
using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Threading;

static class XeniaDownload
{
    const string Release = "20261227.2";
    const string WindowsHash = "d70f3d229127444a327cdb25206a69140d2807300522e6d760d85eca9eb04d0f";
    const string LinuxHash = "63ae46622a2819064e95d1a4794303abe6ed4fd2af96d8e2b715049a743919b5";
    const string MacHash = "ec7f808db4490d85f09576ab7f3a33aeec77291b4264309cdbdec8bab1514d58";

    const string OwnXenia = "adk360 configure --xenia <path> names a xenia-edge of your own, and Adk360AotCompileOn=Devkit compiles on a devkit";

    static string Folder => Path.Combine(Settings.UserFolder, "xenia", Release);

    static string Executable => OperatingSystem.IsWindows() ? Path.Combine(Folder, "xenia.exe")
        : OperatingSystem.IsMacOS() ? Path.Combine(Folder, MacApp, "Contents", "MacOS", "Xenia-edge")
        : Path.Combine(Folder, "squashfs-root", "usr", "bin", "xenia_edge");

    const string MacApp = "Xenia-edge.app";

    // This OS's build of the release and its hash. The macOS one has no Intel code, and its Info.plist asks for macOS 15.
    static (string File, string Hash) Asset()
    {
        Architecture cpu = RuntimeInformation.OSArchitecture;
        if (OperatingSystem.IsWindows() && cpu == Architecture.X64)
            return ("windows.zip", WindowsHash);
        if (OperatingSystem.IsLinux() && cpu == Architecture.X64)
            return ("linux.AppImage", LinuxHash);
        if (OperatingSystem.IsMacOSVersionAtLeast(15) && cpu == Architecture.Arm64)
            return ("macos.dmg", MacHash);
        throw new InvalidOperationException($"Xenia isn't set, and one is downloaded only on x64 Windows and Linux and on Apple silicon with macOS 15 or later: {OwnXenia}");
    }

    // What the downloaded xenia is run with: a folder of its own, and nothing drawn, played or read, which the compiler
    // doesn't need, so that a PC with no graphics card (a build server) can run it.
    public static string[] Arguments => new[]
    {
        $"--storage_root={Path.Combine(Folder, "storage")}", "--check_for_updates=false", "--gpu=null", "--apu=nop", "--hid=nop",
    };

    // The pinned xenia's executable, downloaded unless it's there already.
    public static string Get()
    {
        if (File.Exists(Executable))
            return Executable;
        var (name, expected) = Asset();
        string asset = $"xenia_edge_{Release}_{name}";
        string url = $"https://github.com/has207/xenia-edge/releases/download/{Release}/{asset}";
        Console.WriteLine($"Xenia isn't set: downloading xenia-edge {Release} to compile on, {url}");
        // In a folder of this build's own, moved into place once whole: another build may be doing the same.
        string parent = Path.GetDirectoryName(Folder);
        string unpacking = Path.Combine(parent, $"{Release}-{Guid.NewGuid():n}");
        Directory.CreateDirectory(unpacking);
        try
        {
            string file = Path.Combine(unpacking, asset);
            Download(url, file);
            string hash;
            using (FileStream stream = File.OpenRead(file))
                hash = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
            if (hash != expected)
                throw new InvalidOperationException($"{url} isn't the file this version of the kit knows (its SHA-256 is {hash}), so it wasn't run: {OwnXenia}");
            if (OperatingSystem.IsWindows())
                ZipFile.ExtractToDirectory(file, unpacking);
            else if (OperatingSystem.IsLinux())
                ExtractAppImage(file, unpacking);
            else
                ExtractDiskImage(file, unpacking);
            File.Delete(file);
            try
            {
                Directory.Move(unpacking, Folder);
            }
            catch (IOException) when (File.Exists(Executable))
            {
                // Another build was first.
            }
        }
        finally
        {
            if (Directory.Exists(unpacking))
                Directory.Delete(unpacking, true);
        }
        if (!File.Exists(Executable))
            throw new InvalidOperationException($"{asset} has no {Path.GetRelativePath(Folder, Executable)}: {OwnXenia}");
        Console.WriteLine($"  in {Folder}");
        return Executable;
    }

    static void Download(string url, string file)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Adk360");
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                using HttpResponseMessage response = http.Send(new HttpRequestMessage(HttpMethod.Get, url), HttpCompletionOption.ResponseHeadersRead);
                response.EnsureSuccessStatusCode();
                using Stream from = response.Content.ReadAsStream();
                using FileStream to = File.Create(file);
                from.CopyTo(to);
                return;
            }
            catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException)
            {
                if (attempt == 3)
                    throw new InvalidOperationException($"xenia-edge couldn't be downloaded from {url} ({e.Message}): {OwnXenia}", e);
                Thread.Sleep(TimeSpan.FromSeconds(2 * attempt));
            }
        }
    }

    // An AppImage unpacks itself, into squashfs-root in the current folder. Run as it is it would need FUSE.
    [SupportedOSPlatform("linux")]
    static void ExtractAppImage(string file, string folder)
    {
        File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        Unpack(file, folder, file, "--appimage-extract");
    }

    // The app copied out of the disk image, mounted for that in a temporary folder, unseen by the Finder. What HttpClient
    // downloads isn't quarantined, so macOS runs the app, which is signed ad hoc and not notarized.
    static void ExtractDiskImage(string file, string folder)
    {
        string mounted = Directory.CreateTempSubdirectory("adk360-xenia-").FullName;
        Unpack(file, folder, "/usr/bin/hdiutil", "attach", "-readonly", "-nobrowse", "-mountpoint", mounted, file);
        try
        {
            Unpack(file, folder, "/usr/bin/ditto", Path.Combine(mounted, MacApp), Path.Combine(folder, MacApp));
        }
        finally
        {
            Unpack(file, folder, "/usr/bin/hdiutil", "detach", mounted, "-force");
            // Empty once detached. Not recursive: what's mounted there isn't this build's to delete.
            Directory.Delete(mounted);
        }
    }

    // Runs one step of unpacking the file, which has to succeed.
    static void Unpack(string file, string folder, string program, params string[] arguments)
    {
        var start = new ProcessStartInfo(program, arguments)
        {
            WorkingDirectory = folder, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        using Process process = Process.Start(start);
        process.OutputDataReceived += (_, _) => { };
        process.BeginOutputReadLine();
        string errors = process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"{Path.GetFileName(file)} didn't unpack (status {process.ExitCode}): {errors.Trim()}");
    }

    // The X server for a Linux with no display (a build server), which xenia needs even without its window; null if
    // there's a display, or another OS.
    public static string VirtualDisplay()
    {
        if (!OperatingSystem.IsLinux() || new[] { "DISPLAY", "WAYLAND_DISPLAY" }.Any(v => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(v))))
            return null;
        return (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':').Where(p => p.Length > 0)
            .Select(p => Path.Combine(p, "xvfb-run")).FirstOrDefault(File.Exists)
            ?? throw new InvalidOperationException("xenia needs a display, and there's none here: install Xvfb (sudo apt-get install xvfb), which is then used by itself");
    }
}
