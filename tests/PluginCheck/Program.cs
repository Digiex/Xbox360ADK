// Run on the console (an -Aot build): the first run compiles PluginCheck.Plugin's native image on the console, after a
// file that's no assembly, which mustn't stop it, and the title starts again; the second loads the image and runs the plugin. Logs "plugincheck:" lines, then PASS when the
// image loaded and the plugin gave the right answer. Whether its code came from the image: app.txt's
// env:MONO_LOG_LEVEL=info and env:MONO_LOG_MASK=aot log the image Mono takes for the assembly.
using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using Adk360;

public static class Program
{
    const string Plugin = "PluginCheck.Plugin";
    const string Broken = "PluginCheck.Broken", BrokenFile = "/game:/PluginCheck.Broken.dll";
    const string Tried = "/game:/aot/plugincheck.tried";

    public static int Main()
    {
        Console.WriteLine($"plugincheck: the app's images that didn't load: {string.Join(", ", NativeImages.MissingAppImages)}.");
        var watch = Stopwatch.StartNew();
        bool loaded = NativeImages.Load(Plugin);
        Console.WriteLine($"plugincheck: Load({Plugin}) {loaded} in {watch.ElapsedMilliseconds} ms");
        if (!loaded)
        {
            string log = NativeImages.LastCompileLog;
            if (log.Length > 0)
                Console.WriteLine($"plugincheck: the last compile printed:\n{log}");
            if (!File.Exists(Tried))
            {
                Directory.CreateDirectory("/game:/aot");
                File.WriteAllText(Tried, "");
                File.WriteAllText(BrokenFile, "not an assembly");
                Console.WriteLine("plugincheck: compiling it on the console, after a broken one");
                NativeImages.CompileAndRestart(new[] { Broken, Plugin }, "Compiling a plugin and a broken one");
            }
            Console.WriteLine("plugincheck: compiled once already; through the JIT");
        }
        File.Delete(Tried);
        if (File.Exists(BrokenFile))
        {
            Console.WriteLine($"plugincheck: Load({Broken}) {NativeImages.Load(Broken)} (want False); the compile printed:\n{NativeImages.LastCompileLog}");
            NativeImages.Prune(new[] { Plugin });
            File.Delete(BrokenFile);
        }
        watch.Restart();
        Assembly assembly = Assembly.Load(Plugin);
        var run = (Func<int, long>)Delegate.CreateDelegate(typeof(Func<int, long>),
            assembly.GetType("PluginCheck.Plugin.Work").GetMethod("Run"));
        long first = run(20000);
        long firstMs = watch.ElapsedMilliseconds;
        watch.Restart();
        long second = run(20000);
        Console.WriteLine($"plugincheck: Run gave {first}, first call {firstMs} ms (with loading), second {watch.ElapsedMilliseconds} ms");
        // Run's answer for 20000 (the plugin's own check on the PC gives the same).
        bool ok = loaded && first == second && first == Expected;
        Console.WriteLine(ok ? "PASS" : $"FAIL (image {loaded}, answer {first} want {Expected})");
        return ok ? 0 : 1;
    }

    const long Expected = 8_539_080_160L;
}
