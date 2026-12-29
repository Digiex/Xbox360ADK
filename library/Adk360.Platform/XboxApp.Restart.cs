// Starting the app again, on the console and on a PC.
using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace Adk360.Platform;

public static partial class XboxApp
{
    // The host's (dotnet-runtime-xenon src/mono/xsdk/tests/host.c): starts game:\default.xex, and returns only when it can't.
    [DllImport("__Internal")] static extern int xsdk_host_restart();

    static bool restarting;

    /// <summary>
    /// Ends the app as <see cref="Exit"/> does and starts it again, for an app that has updated its own files, say.
    /// </summary>
    /// <remarks>
    /// The app starts again as <see cref="Run{TApp}"/> ends, before it returns: what the app does after Run in Main isn't
    /// run, so it saves what it has to before it calls this. Only when the console refuses does Run return. On a PC
    /// a new process starts, with the same arguments, and <see cref="RunDesktop{TApp}"/> returns. An app that ends with an exception
    /// meanwhile isn't started again.
    /// </remarks>
    public static void Restart()
    {
        restarting = true;
        Exit();
    }

    [DllImport("__Internal")] static extern unsafe int adk_launch(byte* path, byte* data, int sizeBytes);
    [DllImport("__Internal")] static extern unsafe int adk_launch_data(byte* buffer, int sizeBytes);

    /// <summary>
    /// The most launch data <see cref="Launch"/> hands over, in bytes.
    /// </summary>
    public const int MaxLaunchData = 1020;

    static string launchPath;
    static byte[] launchData;

    /// <summary>
    /// Ends the app as <see cref="Exit"/> does and starts another title in its place: a game's or another app's
    /// <c>default.xex</c>, for a launcher or an app that hands over to another.
    /// </summary>
    /// <remarks>
    /// The other title starts as <see cref="Run{TApp}"/> ends, before it returns, as with <see cref="Restart"/>: the app
    /// saves what it has to before it calls this. Run returns only when the console refuses. To go back to the
    /// dashboard, call <see cref="Exit"/>. On a PC nothing is started and <see cref="RunDesktop{TApp}"/> returns.
    /// </remarks>
    /// <param name="path">The title's executable, as the app's file calls name it (<c>/hdd:/Apps/Other/default.xex</c>,
    /// <c>/game:/tools/setup.xex</c>).</param>
    /// <param name="data">Bytes the other title can read as its launch data (<see cref="LaunchData"/> in an app made
    /// with the kit), up to <see cref="MaxLaunchData"/>; null for none.</param>
    /// <exception cref="FileNotFoundException">There is no file at <paramref name="path"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="data"/> is longer than <see cref="MaxLaunchData"/>.</exception>
    public static void Launch(string path, byte[] data = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (data is { Length: > MaxLaunchData })
            throw new ArgumentException($"launch data takes up to {MaxLaunchData} bytes", nameof(data));
        if (!File.Exists(path))
            throw new FileNotFoundException("no title to launch at " + path, path);
        launchPath = path;
        launchData = data;
        restarting = false;
        Exit();
    }

    /// <summary>
    /// The launch data the app was started with (<see cref="Launch"/>'s <c>data</c> in the title that started it):
    /// empty when it was started without any, and on a PC.
    /// </summary>
    public static unsafe byte[] LaunchData
    {
        get
        {
            if (IsDesktop)
                return Array.Empty<byte>();
            try
            {
                byte* buffer = stackalloc byte[MaxLaunchData];
                int size = Math.Min(adk_launch_data(buffer, MaxLaunchData), MaxLaunchData);
                return size <= 0 ? Array.Empty<byte>() : new ReadOnlySpan<byte>(buffer, size).ToArray();
            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
            {
                return Array.Empty<byte>();
            }
        }
    }

    // A file call's name as the console's own: /hdd:/Apps/X/default.xex is hdd:\Apps\X\default.xex.
    internal static string ConsolePath(string path) => path.TrimStart('/').Replace('/', '\\');

    static unsafe void StartOther()
    {
        string path = launchPath;
        byte[] data = launchData;
        launchPath = null;
        launchData = null;
        Console.WriteLine($"XboxApp: starting {path}");
        Console.Out.Flush();
        if (IsDesktop)
            return;
        try
        {
            byte[] name = System.Text.Encoding.UTF8.GetBytes(ConsolePath(path) + "\0");
            fixed (byte* namePointer = name)
            fixed (byte* dataPointer = data)
                Console.WriteLine($"XboxApp: the console didn't start it (error {adk_launch(namePointer, dataPointer, data?.Length ?? 0)})");
        }
        catch (Exception e)
        {
            Console.WriteLine($"XboxApp: it wasn't started: {e.Message}");
        }
    }

    static void StartAgain()
    {
        restarting = false;
        Console.WriteLine("XboxApp: starting the app again");
        Console.Out.Flush();
        try
        {
            if (IsDesktop)
            {
                string[] arguments = Environment.GetCommandLineArgs();
                var start = new ProcessStartInfo(Environment.ProcessPath);
                // dotnet App.dll: the assembly is dotnet's first argument. App.exe has its own name there.
                bool byDotnet = Path.GetFileNameWithoutExtension(Environment.ProcessPath).Equals("dotnet", StringComparison.OrdinalIgnoreCase);
                foreach (string argument in arguments.AsSpan(byDotnet ? 0 : 1))
                    start.ArgumentList.Add(argument);
                Process.Start(start)?.Dispose();
                return;
            }
            Console.WriteLine($"XboxApp: the console didn't start the app again ({xsdk_host_restart()})");
        }
        catch (Exception e)
        {
            Console.WriteLine($"XboxApp: the app wasn't started again: {e.Message}");
        }
    }
}
