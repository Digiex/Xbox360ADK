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
