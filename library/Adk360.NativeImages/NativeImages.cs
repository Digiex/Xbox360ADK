// Native images of assemblies an app gets after it was built, such as a downloaded plugin, compiled on the console
// itself (docs/aot.md, "Compiling on the console"), as the PC compiles the app's own (tools/Aot-XboxApp.ps1):
//
//   if (!NativeImages.Load("Plugin"))          // before the assembly loads
//       NativeImages.CompileAndRestart("Plugin"); // or run it through the JIT this time
//   Assembly plugin = Assembly.Load("Plugin");
//
// CompileAndRestart writes game:\aot\job.txt and starts the title again; the host (dotnet-runtime-xenon
// src/mono/xsdk/tests/host.c) runs Mono's AOT compiler over the assembly in place of the app, writing game:\aot\<name>.s,
// then starts the app again. Load turns that assembly text into game:\aot\<name>.ni.dll (NiDll.cs, the PC's nidll), at a
// base above every other image the app has, and registers it with the runtime. The image fits only the assembly file
// and the framework it was compiled with: a changed plugin needs compiling again (Load says no), and Mono itself leaves
// out an image whose framework changed (to the JIT).
//
// The host has to be one built for .ni.dll images (an app built with -Aot, not -NoDll); others have no compiler, and Load and
// CompileAndRestart say so.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Adk360
{
    /// <summary>
    /// Native images of assemblies an app gets after it was built, such as a downloaded plugin, compiled on the console
    /// itself, as the PC compiles the app's own (docs/aot.md, "Compiling on the console").
    /// </summary>
    /// <remarks>
    /// <para>
    /// <see cref="CompileAndRestart"/> starts the title again to compile the assembly in place of the app, then starts
    /// the app again; <see cref="Load"/> turns the compiler's output into the image (game:\aot\&lt;name&gt;.ni.dll) and
    /// registers it with the runtime. The image fits only the assembly file and the framework it was compiled with: a
    /// changed assembly needs compiling again (Load returns false).
    /// </para>
    /// <para>
    /// Only an app built for native images (with <c>-Aot</c>, not <c>-NoDll</c>) has a host that can compile.
    /// </para>
    /// </remarks>
    /// <example>
    /// <code>
    /// if (!NativeImages.Load("Plugin"))               // before the assembly loads
    ///     NativeImages.CompileAndRestart("Plugin");   // or run it through the JIT this time
    /// Assembly plugin = Assembly.Load("Plugin");
    /// </code>
    /// </example>
    public static class NativeImages
    {
        const string Game = "/game:/";
        const string Folder = Game + "aot/";
        // Where the images end: as tools/Aot-XboxApp.ps1 places the app's own, below 0x8C000000, where the devkit maps
        // pages in an ADK app (native/media/Makefile).
        const uint Limit = 0x8C000000;
        const uint Page = 0x10000;
        // The options the app's own images are compiled with (Aot-XboxApp.ps1's defaults).
        static readonly string[] CompilerLines =
        {
            "env:MONO_XSDK_AOT_INSTANCES=calls",
            "env:MONO_XSDK_AOT_INSTANCE_DEPTH=3",
        };
        const string CompilerOptions = "static,asmonly,hybrid";

        [DllImport("__Internal")] static extern int xsdk_host_restart();
        [DllImport("__Internal")] static extern int xsdk_host_ni_load(string path);

        /// <summary>
        /// What the last compile printed (game:\aot\job.log, then job.err), for an app to show why
        /// <see cref="Load"/> returns false. Empty when there's no log.
        /// </summary>
        public static string LastCompileLog
        {
            get
            {
                var text = new StringBuilder();
                foreach (string file in new[] { "job.log", "job.err" })
                    if (File.Exists(Folder + file))
                        text.Append(File.ReadAllText(Folder + file));
                return text.ToString();
            }
        }

        /// <summary>
        /// Ends this run: the title starts again, compiles game:\&lt;assemblyName&gt;.dll, and starts the app again.
        /// It returns only by throwing, when it can't.
        /// </summary>
        /// <param name="assemblyName">The assembly's name, without .dll.</param>
        /// <exception cref="FileNotFoundException">There's no game:\&lt;assemblyName&gt;.dll.</exception>
        /// <exception cref="NotSupportedException">The app's host can't compile on the console.</exception>
        /// <exception cref="IOException">The title couldn't start again.</exception>
        public static void CompileAndRestart(string assemblyName)
        {
            string assembly = AssemblyPath(assemblyName);
            if (!File.Exists(assembly))
                throw new FileNotFoundException("No " + assembly + " to compile.", assembly);
            Directory.CreateDirectory(Folder);
            foreach (string stale in new[] { assemblyName + ".s", assemblyName + ".ni.dll", "job.log", "job.err" })
                File.Delete(Folder + stale);
            // The assembly as it is now, which the image will fit.
            File.WriteAllText(Folder + assemblyName + ".hash", HashOf(assembly));
            var job = new List<string> { $"--aot={CompilerOptions},outfile={Folder}{assemblyName}.s", assemblyName };
            job.AddRange(CompilerLines);
            File.WriteAllText(Folder + "job.txt", string.Join("\n", job) + "\n");
            int result;
            try
            {
                result = xsdk_host_restart();
            }
            catch (EntryPointNotFoundException)
            {
                File.Delete(Folder + "job.txt");
                throw new NotSupportedException("The title's host can't compile on the console (an app built with -Aot, not -NoDll, can).");
            }
            File.Delete(Folder + "job.txt");
            throw new IOException($"The title couldn't start again ({result}).");
        }

        /// <summary>
        /// Registers the assembly's native image, if it has one compiled from the assembly as it is now, writing it from
        /// the compiler's output first if need be. Call it before the assembly loads.
        /// </summary>
        /// <param name="assemblyName">The assembly's name, without .dll.</param>
        /// <returns>Whether the image was registered; false leaves the assembly to the JIT, and
        /// <see cref="CompileAndRestart"/> makes the image.</returns>
        public static bool Load(string assemblyName)
        {
            string assembly = AssemblyPath(assemblyName);
            string hashFile = Folder + assemblyName + ".hash", source = Folder + assemblyName + ".s";
            string file = assemblyName + ".ni.dll", image = Folder + file;
            if (!File.Exists(assembly) || !File.Exists(hashFile) || File.ReadAllText(hashFile) != HashOf(assembly))
                return false;
            var taken = TakenRanges(file, out (uint Base, uint End)? own);
            if (!File.Exists(image) || own == null || Overlaps(own.Value, taken))
            {
                if (!File.Exists(source))
                    return false;
                // Above every other image, the app's (ni.txt) and the other plugins' (images.txt).
                uint at = Page * 0x8900;
                foreach (var range in taken)
                    at = Math.Max(at, range.End);
                byte[] xex = NiDll.Build(source, at, out uint end);
                if (end > Limit)
                    return false;
                File.WriteAllBytes(image, xex);
                Record(file, at, end);
            }
            try
            {
                return xsdk_host_ni_load(@"game:\aot\" + file) == 0;
            }
            catch (EntryPointNotFoundException)
            {
                return false;
            }
        }

        // game:\<name>.dll, as the host finds an app's assemblies.
        static string AssemblyPath(string assemblyName) => Game + assemblyName + ".dll";

        static string HashOf(string path) => Convert.ToHexString(Sha1.Hash(File.ReadAllBytes(path)));

        // The ranges of the app's images (game:\ni.txt, from its build), of the other plugins' (game:\aot\images.txt),
        // each "<file> <base> <end>", and of the native DLLs beside default.xex (adkmedia.dll, which the build may have
        // moved); own, the range images.txt gives this file, if any.
        static List<(uint Base, uint End)> TakenRanges(string file, out (uint Base, uint End)? own)
        {
            var ranges = new List<(uint, uint)>();
            own = null;
            foreach (string list in new[] { Game + "ni.txt", Folder + "images.txt" })
            {
                if (!File.Exists(list))
                    continue;
                foreach (string line in File.ReadAllLines(list))
                {
                    string[] fields = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (fields.Length < 3)
                        continue;
                    var range = (Convert.ToUInt32(fields[1], 16), Convert.ToUInt32(fields[2], 16));
                    if (list.EndsWith("images.txt") && string.Equals(fields[0], file, StringComparison.OrdinalIgnoreCase))
                        own = range;
                    else
                        ranges.Add(range);
                }
            }
            try
            {
                foreach (var dll in NiDll.NativeDllRanges(Game))
                    ranges.Add((dll.Base, dll.End));
            }
            catch (Exception)
            {
                // A folder that can't be listed, or a DLL that can't be read, leaves the images' ranges, as before the
                // native DLLs were counted.
            }
            return ranges;
        }

        static bool Overlaps((uint Base, uint End) range, List<(uint Base, uint End)> others)
        {
            foreach (var other in others)
                if (range.Base < other.End && other.Base < range.End)
                    return true;
            return false;
        }

        static void Record(string file, uint at, uint end)
        {
            string list = Folder + "images.txt";
            var lines = new List<string>();
            if (File.Exists(list))
                foreach (string line in File.ReadAllLines(list))
                    if (!line.StartsWith(file + " ", StringComparison.OrdinalIgnoreCase))
                        lines.Add(line);
            lines.Add($"{file} {at:X8} {end:X8}");
            File.WriteAllLines(list, lines);
        }
    }
}
