// Native images of assemblies an app gets after it was built, such as a downloaded plugin, compiled on the console
// itself (docs/aot.md, "Compiling on the console"), as the PC compiles the app's own (tools/Aot-XboxApp.ps1):
//
//   var missing = plugins.Where(p => !NativeImages.Load(p)).ToList(); // before the assemblies load
//   if (missing.Count > 0)
//       NativeImages.CompileAndRestart(missing);                      // or run them through the JIT this time
//
// CompileAndRestart writes game:\aot\job.txt and starts the title again; the host (dotnet-runtime-xenon
// src/mono/xsdk/tests/host.c) runs Mono's AOT compiler over the assemblies in place of the app, writing
// game:\aot\<name>.s for each, then starts the app again. Load turns that assembly text into game:\aot\<name>.ni.dll
// (NiDll.cs, the PC's nidll), at a base clear of every other image the app has, and registers it with the runtime.
//
// An image fits only the assembly file it was compiled from and the assemblies it was compiled against: Mono leaves the
// image of one whose references changed to the JIT, and says so only in its log. So game:\aot\<name>.hash keeps both, the
// file's SHA-1 and BuiltAgainst's, and Load says no when either has changed.
//
// The files, all in game:\aot: <name>.s, <name>.hash, <name>.ni.dll, and images.txt, "<file> <base> <end> <bytes>" a line.
// Each is written under another name and renamed when it's whole, and an image is in images.txt only once it is: a run
// cut off at any point leaves either the old file or a compile to do again, not a broken image.
//
// The host has to be one built for .ni.dll images (an app built with -Aot, not -NoDll); others have no compiler, and Load and
// CompileAndRestart say so.
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;

namespace Adk360
{
    /// <summary>
    /// Native images of assemblies an app gets after it was built, such as a downloaded plugin, compiled on the console
    /// itself, as the PC compiles the app's own (docs/aot.md, "Compiling on the console").
    /// </summary>
    /// <remarks>
    /// <para>
    /// <see cref="CompileAndRestart(IReadOnlyList{string}, string)"/> starts the title again to compile the assemblies in
    /// place of the app, then starts the app again; <see cref="Load"/> turns the compiler's output into the image
    /// (game:\aot\&lt;name&gt;.ni.dll) and registers it with the runtime. The image fits only the assembly file and the app
    /// and framework it was compiled with: when any of them changes it needs compiling again (Load returns false).
    /// </para>
    /// <para>
    /// Only an app built for native images (with <c>-Aot</c>, not <c>-NoDll</c>) has a host that can compile.
    /// </para>
    /// </remarks>
    /// <example>
    /// <code>
    /// var missing = plugins.Where(p =&gt; !NativeImages.Load(p)).ToList(); // before the assemblies load
    /// if (missing.Count &gt; 0)
    ///     NativeImages.CompileAndRestart(missing, "Compiling plugins"); // or run them through the JIT this time
    /// </code>
    /// </example>
    public static class NativeImages
    {
        const string Game = Host.Game;
        const string Folder = Game + "aot/";
        const string ImageList = Folder + "images.txt";
        const string JobFile = Folder + "job.txt";
        const string ScreenFile = Folder + "compile.raw";
        const string Source = ".s", Hash = ".hash", Image = ".ni.dll";
        // CompilePending's: the app's assemblies the build left to the console, and its note of having asked for one.
        const string PendingFile = Game + "aot-pending.txt";
        const string Asked = ".asked", Placed = ".placed";
        // What a file is called until it's whole, and the host's while it compiles: left by a run cut off.
        const string Unfinished = Folder + "unfinished.tmp";
        static readonly string[] Leftovers = { Unfinished, Folder + "job.s", Folder + "job.run" };
        // Where the images go: above the app's own, as tools/Aot-XboxApp.ps1 places them, and below 0x8C000000, where the
        // devkit maps pages in an ADK app (native/media/Makefile).
        const uint Start = 0x89000000, Limit = 0x8C000000, Page = 0x10000;
        // The options the app's own images are compiled with (Aot-XboxApp.ps1's defaults).
        static readonly string[] CompilerLines =
        {
            "env:MONO_XSDK_AOT_INSTANCES=calls",
            "env:MONO_XSDK_AOT_INSTANCE_DEPTH=3",
        };
        const string CompilerOptions = "static,asmonly,hybrid";
        // The last line the compiler writes (the host's host_whole_assembly).
        const string SourceEnd = "mem_end:";
        const int ScreenWidth = 1280, ScreenHeight = 720;

        // The images this run has loaded: they stay where they are, whatever becomes of their files.
        static readonly Dictionary<string, (uint Base, uint End)> loaded = new(StringComparer.OrdinalIgnoreCase);
        static List<(uint Base, uint End)> appRanges;
        static string builtAgainst;
        static byte[] compileScreen;
        static IReadOnlyList<string> missingAppImages;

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
        /// The app's own images (game:\ni.txt) that didn't load as it started, by name, such as "Avalonia.Base"; empty
        /// when all did. What they're of runs through the JIT, slowly: a file is missing or broken.
        /// </summary>
        /// <remarks>
        /// An image that loads but was compiled from another build of its assembly isn't seen here: Mono leaves it out
        /// when the assembly loads, and says so in its log alone.
        /// </remarks>
        public static IReadOnlyList<string> MissingAppImages => missingAppImages ??= FindMissingAppImages();

        static IReadOnlyList<string> FindMissingAppImages()
        {
            try
            {
                var buffer = new byte[4096];
                int bytes = Math.Min(Host.Missing(buffer), buffer.Length);
                return bytes <= 1 ? Array.Empty<string>() : Encoding.UTF8.GetString(buffer, 0, bytes - 1)
                    .Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(f => NameOf(f, Image) ?? f).ToArray();
            }
            catch (EntryPointNotFoundException)
            {
                // A host from before it could say.
                return Array.Empty<string>();
            }
        }

        /// <summary>
        /// A picture for the screen while <see cref="CompileAndRestart(IReadOnlyList{string}, string)"/> compiles, in place
        /// of its message: for text in a script the host's own font doesn't have. Null, the default, for none. Set it
        /// before compiling; <see cref="PackCompileScreen"/> makes one from pixels.
        /// </summary>
        /// <remarks>
        /// The bytes are the host's raw picture file, as splash.raw is: the width and the height, 32 bits each, big-endian,
        /// at most 1280 by 720, then each pixel as 0x00RRGGBB, big-endian, row by row. It's shown over the app's splash
        /// screen, centred low on the screen on a darkened box, as it is; one of 1280 by 720 is the whole screen.
        /// </remarks>
        /// <exception cref="ArgumentException">The bytes aren't such a picture.</exception>
        public static byte[] CompileScreen
        {
            get => compileScreen;
            set
            {
                if (value != null)
                {
                    uint width = value.Length < 8 ? 0 : BinaryPrimitives.ReadUInt32BigEndian(value);
                    uint height = value.Length < 8 ? 0 : BinaryPrimitives.ReadUInt32BigEndian(value.AsSpan(4));
                    if (width is 0 or > ScreenWidth || height is 0 or > ScreenHeight || value.Length != 8 + width * height * 4)
                        throw new ArgumentException("Not a picture of at most 1280x720 in the host's raw format.", nameof(value));
                }
                compileScreen = value;
            }
        }

        /// <summary>
        /// A picture for <see cref="CompileScreen"/> from its pixels, 0xAARRGGBB each, row by row, as SkiaSharp's SKColor
        /// has them; what's transparent goes over black.
        /// </summary>
        /// <param name="pixels">width times height pixels, the alpha not premultiplied.</param>
        /// <param name="width">1 to 1280.</param>
        /// <param name="height">1 to 720.</param>
        /// <exception cref="ArgumentException">The size doesn't fit the screen or the pixels.</exception>
        public static byte[] PackCompileScreen(ReadOnlySpan<uint> pixels, int width, int height)
        {
            if (width < 1 || width > ScreenWidth || height < 1 || height > ScreenHeight || pixels.Length != width * height)
                throw new ArgumentException($"{pixels.Length} pixels for {width}x{height}: want at most 1280x720, and as many pixels.");
            var raw = new byte[8 + pixels.Length * 4];
            BinaryPrimitives.WriteInt32BigEndian(raw, width);
            BinaryPrimitives.WriteInt32BigEndian(raw.AsSpan(4), height);
            for (int i = 0, at = 8; i < pixels.Length; i++, at += 4)
            {
                uint pixel = pixels[i], alpha = pixel >> 24;
                raw[at + 1] = (byte)((pixel >> 16 & 0xFF) * alpha / 255);
                raw[at + 2] = (byte)((pixel >> 8 & 0xFF) * alpha / 255);
                raw[at + 3] = (byte)((pixel & 0xFF) * alpha / 255);
            }
            return raw;
        }

        /// <summary>
        /// Ends this run: the title starts again, compiles game:\&lt;assemblyName&gt;.dll, and starts the app again.
        /// It returns only by throwing, when it can't.
        /// </summary>
        /// <param name="assemblyName">The assembly's name, without .dll.</param>
        /// <exception cref="FileNotFoundException">There's no game:\&lt;assemblyName&gt;.dll.</exception>
        /// <exception cref="NotSupportedException">The app's host can't compile on the console.</exception>
        /// <exception cref="IOException">The title couldn't start again.</exception>
        public static void CompileAndRestart(string assemblyName) => CompileAndRestart(new[] { assemblyName });

        /// <summary>
        /// Ends this run: the title starts again, compiles each game:\&lt;name&gt;.dll, all in that one start, and starts the
        /// app again. It returns only by throwing, when it can't.
        /// </summary>
        /// <remarks>
        /// An assembly that can't be compiled doesn't stop the others; after the restart <see cref="Load"/> returns false for
        /// it, and <see cref="LastCompileLog"/> says why. One whose compile ends the title costs one more start, which goes
        /// on with those after it. An app should keep its own note of what it has asked for, so as not to ask for ever.
        /// </remarks>
        /// <param name="assemblyNames">The assemblies' names, without .dll. One with no file is left out. The host compiles
        /// the first 64.</param>
        /// <param name="message">What the screen says meanwhile: one line of at most 58 characters of ASCII, the host's font
        /// having no others. Null, or a message with other characters, shows "Compiling, please wait" in English;
        /// <see cref="CompileScreen"/> is for text in any script.</param>
        /// <exception cref="ArgumentException">There are no names.</exception>
        /// <exception cref="FileNotFoundException">None of the assemblies has a file.</exception>
        /// <exception cref="NotSupportedException">The app's host can't compile on the console.</exception>
        /// <exception cref="IOException">The title couldn't start again.</exception>
        public static void CompileAndRestart(IReadOnlyList<string> assemblyNames, string message = null)
        {
            if (assemblyNames == null || assemblyNames.Count == 0)
                throw new ArgumentException("No assemblies to compile.", nameof(assemblyNames));
            if (!CanCompile())
                throw new NotSupportedException("The title's host can't compile on the console (an app built with -Aot, not -NoDll, can).");
            List<string> names = assemblyNames.Distinct(StringComparer.OrdinalIgnoreCase).Where(n => File.Exists(AssemblyPath(n))).ToList();
            if (names.Count == 0)
                throw new FileNotFoundException("No " + AssemblyPath(assemblyNames[0]) + " to compile.", AssemblyPath(assemblyNames[0]));
            Directory.CreateDirectory(Folder);
            foreach (string stale in new[] { "job.log", "job.err" })
                File.Delete(Folder + stale);
            foreach (string name in names)
            {
                Remove(name);
                // The assembly and the app as they are now, which the image will fit.
                File.WriteAllText(Folder + name + Hash, Fit(name));
            }
            WriteScreen();
            // The host names each output itself, as there's no outfile= (host.c, take_job).
            var job = new List<string> { $"--aot={CompilerOptions}" };
            job.AddRange(names);
            job.AddRange(CompilerLines);
            if (!string.IsNullOrWhiteSpace(message))
                job.Add("message:" + message.ReplaceLineEndings(" ").Trim());
            WriteWhole(JobFile, Encoding.UTF8.GetBytes(string.Join("\n", job) + "\n"));
            int result = Host.Restart();
            File.Delete(JobFile);
            throw new IOException($"The title couldn't start again ({result}).");
        }

        // Asked before anything is written: a host that can say which images are missing takes a job of several too, and
        // says whether its runtime has the compiler.
        static bool CanCompile()
        {
            try
            {
                return Host.Missing(new byte[1]) >= 0;
            }
            catch (EntryPointNotFoundException)
            {
                return false;
            }
        }

        static void WriteScreen()
        {
            try
            {
                if (compileScreen == null)
                    File.Delete(ScreenFile);
                else
                    WriteWhole(ScreenFile, compileScreen);
            }
            catch (IOException)
            {
                // A full drive: the message shows instead.
            }
        }

        /// <summary>
        /// Registers the assembly's native image, if it has one compiled from the assembly as it is now and against the app
        /// as it is now, writing it from the compiler's output first if need be. Call it before the assembly loads.
        /// </summary>
        /// <remarks>It doesn't throw. An image that's broken is written again from the compiler's output, and where that's
        /// broken too, all of the image's files are deleted.</remarks>
        /// <param name="assemblyName">The assembly's name, without .dll.</param>
        /// <returns>Whether the image was registered; false leaves the assembly to the JIT, and
        /// <see cref="CompileAndRestart(IReadOnlyList{string}, string)"/> makes the image.</returns>
        public static bool Load(string assemblyName)
        {
            try
            {
                string hash = Folder + assemblyName + Hash;
                if (!File.Exists(AssemblyPath(assemblyName)) || !File.Exists(hash) || File.ReadAllText(hash) != Fit(assemblyName))
                    return false;
                if (loaded.ContainsKey(assemblyName))
                    return true;
                if (!CanCompile())
                    return false;
                if (RecordedImage(assemblyName) is { } recorded && Register(assemblyName, recorded))
                    return true;
            }
            catch (Exception)
            {
                return false;
            }
            // No image yet, or one lost or broken since it was recorded: from the compiler's output.
            try
            {
                string source = Folder + assemblyName + Source;
                if (File.Exists(source) && IsWhole(source))
                {
                    if (WriteImage(assemblyName, source) is not { } written)
                        return false; // no room for it now
                    if (Register(assemblyName, written))
                        return true;
                }
            }
            catch (Exception)
            {
                // Text the assembler can't read, or a drive that can't be written.
            }
            Remove(assemblyName);
            return false;
        }

        /// <summary>
        /// Compiles the app's own images that its build left to the console (game:\aot-pending.txt, which a build whose
        /// compile on the PC failed writes, or one with <c>Adk360AotCompileOn=Console</c>): <c>XboxApp.Run</c> calls it as
        /// the app starts, so an app needs no call of its own.
        /// </summary>
        /// <remarks>
        /// <para>
        /// The first start ends here: the title starts again, compiles the assemblies under "Compiling, please wait", and
        /// starts the app again. That start writes each image beside default.xex and adds it to game:\ni.txt, where the
        /// host finds it from the next start on, as it finds those the build made; the assemblies run through the JIT
        /// until then. Each assembly is asked for once: one that doesn't compile is left to the JIT, until the app's
        /// files change.
        /// </para>
        /// <para>
        /// It doesn't throw, and does nothing for an app with no aot-pending.txt, on a PC, or where the app's folder
        /// can't be written.
        /// </para>
        /// </remarks>
        /// <param name="message">What the screen says while it compiles, as
        /// <see cref="CompileAndRestart(IReadOnlyList{string}, string)"/> takes it.</param>
        public static void CompilePending(string message = null)
        {
            try
            {
                if (!File.Exists(PendingFile))
                    return;
                var listed = new HashSet<string>(ReadImageLines(Game + "ni.txt").Select(l => l.Name), StringComparer.OrdinalIgnoreCase);
                // The console's file names are 42 characters at most, less an updater's .new or .old, as the build has it.
                List<string> todo = File.ReadAllLines(PendingFile).Select(l => l.Trim()).Distinct(StringComparer.OrdinalIgnoreCase)
                    .Where(n => n.Length > 0 && (n + Image).Length <= 38 && !listed.Contains(n) && File.Exists(AssemblyPath(n))).ToList();
                if (todo.Count == 0 || !CanCompile())
                    return;
                var compile = new List<string>();
                foreach (string name in todo)
                {
                    string fit = Fit(name), hash = Folder + name + Hash, source = Folder + name + Source;
                    if (ListAgain(name, fit))
                        continue;
                    if (File.Exists(hash) && File.ReadAllText(hash) == fit && File.Exists(source) && IsWhole(source))
                        TakeAppImage(name, source, fit);
                    else if (!File.Exists(Folder + name + Asked) || File.ReadAllText(Folder + name + Asked) != fit)
                        compile.Add(name);
                }
                if (compile.Count == 0)
                    return;
                // Noted first: a compile that ends the title, or leaves nothing, isn't asked for at every start.
                Directory.CreateDirectory(Folder);
                foreach (string name in compile)
                    File.WriteAllText(Folder + name + Asked, Fit(name));
                Console.WriteLine($"NativeImages: compiling {string.Join(", ", compile)} on the console, which the build left to it (aot-pending.txt); the title starts again");
                CompileAndRestart(compile, message);
            }
            catch (Exception e)
            {
                // A drive that can't be written, a title that can't start again: the JIT runs what has no image.
                Console.WriteLine($"NativeImages: the images the build left to the console aren't compiled: {e.Message}");
            }
        }

        // An image of the app's own from the compiler's output: beside default.xex and in ni.txt, as the build's are, for
        // the host to load before the runtime starts. (Its assembly may be loaded by now, the app's own always is, and
        // an image registered after that isn't used.) What it was made from goes.
        static void TakeAppImage(string name, string source, string fit)
        {
            try
            {
                if (WriteImage(name, source) is { } range)
                {
                    MoveBeside(Folder + name + Image, Game + name + Image);
                    // What the image fits and where it is, should ni.txt be replaced with the build's (ListAgain).
                    WriteWhole(Folder + name + Placed, Encoding.ASCII.GetBytes(
                        $"{fit}{range.Base:X8} {range.End:X8} {new FileInfo(Game + name + Image).Length}\n"));
                    List(name, range);
                    Console.WriteLine($"NativeImages: {name}{Image} written at {range.Base:X8}; it loads from the next start on");
                }
            }
            catch (Exception e)
            {
                Console.WriteLine($"NativeImages: {name}'s image isn't written: {e.Message}");
            }
            // Whole or not: its range is ni.txt's now, and one that couldn't be written isn't tried at every start.
            foreach (string suffix in new[] { Hash, Source, Image })
                TryDelete(Folder + name + suffix);
            KeepLines(other => !Same(other, name));
        }

        // From game:\aot to beside default.xex: copied, as a USB drive refuses a rename into another folder.
        static void MoveBeside(string from, string to)
        {
            WriteWhole(to, File.ReadAllBytes(from));
            TryDelete(from);
        }

        static void List(string name, (uint Base, uint End) range)
        {
            string list = File.Exists(Game + "ni.txt") ? File.ReadAllText(Game + "ni.txt") : "";
            if (list.Length > 0 && !list.EndsWith('\n'))
                list += "\r\n";
            WriteWhole(Game + "ni.txt", Encoding.ASCII.GetBytes($"{list}{name}{Image} {range.Base:X8} {range.End:X8}\r\n"));
            appRanges = null;
        }

        // The app's files copied over again, the same build or another with this assembly as it was: ni.txt is the
        // build's again, and the image written here is still beside default.xex. It's listed again where its range is
        // still free; where it isn't, it goes, and the assembly compiles again.
        static bool ListAgain(string name, string fit)
        {
            string placed = Folder + name + Placed, image = Game + name + Image;
            if (!File.Exists(placed))
                return false;
            string text = File.ReadAllText(placed);
            string[] fields = text.StartsWith(fit, StringComparison.Ordinal) ? text.Substring(fit.Length).Trim().Split(' ') : Array.Empty<string>();
            if (fields.Length == 3 && File.Exists(image) &&
                uint.TryParse(fields[0], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint at) &&
                uint.TryParse(fields[1], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint end) &&
                long.TryParse(fields[2], NumberStyles.None, CultureInfo.InvariantCulture, out long bytes) &&
                new FileInfo(image).Length == bytes && end > at && !Overlaps((at, end), Taken(name)))
            {
                List(name, (at, end));
                Console.WriteLine($"NativeImages: {name}{Image} listed again at {at:X8}; it loads from the next start on");
                return true;
            }
            foreach (string stale in new[] { placed, Folder + name + Asked, image })
                TryDelete(stale);
            return false;
        }

        /// <summary>
        /// Deletes what the console keeps for the assembly's image: the compiler's output, the image and its address range.
        /// Not the assembly. One with no image is left as it is.
        /// </summary>
        /// <param name="assemblyName">The assembly's name, without .dll.</param>
        public static void Remove(string assemblyName)
        {
            foreach (string suffix in new[] { Hash, Source, Image })
                TryDelete(Folder + assemblyName + suffix);
            KeepLines(name => !Same(name, assemblyName));
        }

        /// <summary>
        /// Deletes the images, and what was kept to make them, of every assembly that isn't among keep, and forgets those
        /// whose image is gone, so that their addresses are free for others. Call it once at the start.
        /// </summary>
        /// <param name="keep">The names, without .dll, of the assemblies whose images the app still wants.</param>
        public static void Prune(IEnumerable<string> keep)
        {
            var wanted = new HashSet<string>(keep, StringComparer.OrdinalIgnoreCase);
            if (!Directory.Exists(Folder))
                return;
            foreach (string leftover in Leftovers)
                TryDelete(leftover);
            TryDelete(ScreenFile);
            foreach (string path in Directory.GetFiles(Folder))
            {
                string file = Path.GetFileName(path);
                string name = NameOf(file, Image) ?? NameOf(file, Hash) ?? NameOf(file, Source);
                if (name != null && !wanted.Contains(name))
                    TryDelete(path);
            }
            KeepLines(name => wanted.Contains(name) && File.Exists(Folder + name + Image));
        }

        // game:\<name>.dll, as the host finds an app's assemblies.
        static string AssemblyPath(string assemblyName) => Game + assemblyName + ".dll";

        static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        static string NameOf(string file, string suffix) =>
            file.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) ? file.Substring(0, file.Length - suffix.Length) : null;

        // What <name>.hash holds: the assembly file's SHA-1, and that of what it's compiled against.
        static string Fit(string assemblyName) =>
            Convert.ToHexString(Sha1.Hash(File.ReadAllBytes(AssemblyPath(assemblyName)))) + "\n" + (builtAgainst ??= BuiltAgainst()) + "\n";

        // The app's and the framework's assemblies and the AOT compiler, from the package's list of them (game:\mvids.txt,
        // msbuild/Adk360.Build/Program.cs), which takes no opening of 80 files; and the module version ids of CoreLib and the
        // app as they run, for a folder whose files were replaced without the list.
        static string BuiltAgainst()
        {
            var text = new StringBuilder();
            if (File.Exists(Game + "mvids.txt"))
                text.Append(File.ReadAllText(Game + "mvids.txt"));
            text.Append(typeof(object).Module.ModuleVersionId).Append('\n');
            text.Append(Assembly.GetEntryAssembly()?.ManifestModule.ModuleVersionId).Append('\n').Append(CompilerOptions);
            foreach (string line in CompilerLines)
                text.Append('\n').Append(line);
            return Convert.ToHexString(Sha1.Hash(Encoding.UTF8.GetBytes(text.ToString())));
        }

        // Whether the compiler's output runs to its end: a full drive or a power cut leaves it short.
        static bool IsWhole(string source)
        {
            using var file = new FileStream(source, FileMode.Open, FileAccess.Read);
            var end = new byte[(int)Math.Min(32, file.Length)];
            file.Seek(-end.Length, SeekOrigin.End);
            file.ReadExactly(end, 0, end.Length);
            return Encoding.ASCII.GetString(end).TrimEnd().EndsWith(SourceEnd, StringComparison.Ordinal);
        }

        // The range images.txt gives the assembly's image, if the image is there, as long as it was written and clear of the
        // others; else null.
        static (uint Base, uint End)? RecordedImage(string assemblyName)
        {
            var image = new FileInfo(Folder + assemblyName + Image);
            foreach (ImageLine line in ReadImageLines(ImageList))
                if (Same(line.Name, assemblyName))
                    return image.Exists && image.Length == line.Bytes && !Overlaps((line.Base, line.End), Taken(assemblyName)) ?
                        (line.Base, line.End) : null;
            return null;
        }

        static bool Register(string assemblyName, (uint Base, uint End) range)
        {
            if (Host.Load(@"game:\aot\" + assemblyName + Image) != 0)
                return false;
            loaded[assemblyName] = range;
            return true;
        }

        // Writes the image from the compiler's output, at the first place it fits, and records it. Null when there's no such
        // place.
        static (uint Base, uint End)? WriteImage(string assemblyName, string source)
        {
            var taken = Taken(assemblyName);
            // Its size isn't known before it's assembled, so it's first assembled for the first free address, which it fits
            // unless an image taken off since has left a smaller gap there.
            uint at = FirstFree(taken, Page);
            if (at == 0)
                return null;
            byte[] xex = NiDll.Build(source, at, out uint end);
            if (end > Limit || Overlaps((at, end), taken))
            {
                at = FirstFree(taken, end - at);
                if (at == 0)
                    return null;
                xex = NiDll.Build(source, at, out end);
            }
            WriteWhole(Folder + assemblyName + Image, xex);
            KeepLines(name => !Same(name, assemblyName), $"{assemblyName}{Image} {at:X8} {end:X8} {xex.Length}");
            return (at, end);
        }

        // The first address from Start that has bytes free, below Limit; 0 when there's none.
        static uint FirstFree(List<(uint Base, uint End)> taken, uint bytes)
        {
            uint at = Start;
            foreach (var range in taken.OrderBy(r => r.Base))
            {
                if (range.Base >= at && range.Base - at >= bytes)
                    break;
                at = Math.Max(at, (range.End + Page - 1) & ~(Page - 1));
            }
            return at < Limit && Limit - at >= bytes ? at : 0;
        }

        // The ranges of the app's images and native DLLs, and of every other image here, on the drive or already loaded.
        static List<(uint Base, uint End)> Taken(string except)
        {
            var ranges = new List<(uint Base, uint End)>(appRanges ??= AppRanges());
            foreach (ImageLine line in ReadImageLines(ImageList))
                if (!Same(line.Name, except))
                    ranges.Add((line.Base, line.End));
            ranges.AddRange(loaded.Values);
            return ranges;
        }

        // The ranges of the app's images (game:\ni.txt, from its build, "<file> <base> <end>" a line) and of the native DLLs
        // beside default.xex (adkmedia.dll, which the build may have moved).
        static List<(uint Base, uint End)> AppRanges()
        {
            List<(uint Base, uint End)> ranges = ReadImageLines(Game + "ni.txt").Select(l => (l.Base, l.End)).ToList();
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

        sealed class ImageLine
        {
            public string Name, Text;
            public uint Base, End;
            public long Bytes;
        }

        // images.txt's or ni.txt's lines; none where there's no file. A line cut short or unreadable is left out.
        static List<ImageLine> ReadImageLines(string list)
        {
            var lines = new List<ImageLine>();
            if (!File.Exists(list))
                return lines;
            foreach (string text in File.ReadAllLines(list))
            {
                string[] fields = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (fields.Length < 3 || NameOf(fields[0], Image) is not string name ||
                    !uint.TryParse(fields[1], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint at) ||
                    !uint.TryParse(fields[2], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint end) || end <= at)
                    continue;
                long bytes = -1;
                if (fields.Length > 3 && !long.TryParse(fields[3], NumberStyles.None, CultureInfo.InvariantCulture, out bytes))
                    bytes = -1;
                lines.Add(new ImageLine { Name = name, Text = text, Base = at, End = end, Bytes = bytes });
            }
            return lines;
        }

        // images.txt with the lines whose image's name keep takes, and one more.
        static void KeepLines(Func<string, bool> keep, string added = null)
        {
            try
            {
                List<ImageLine> lines = ReadImageLines(ImageList);
                List<string> kept = lines.Where(l => keep(l.Name)).Select(l => l.Text).ToList();
                if (added != null)
                    kept.Add(added);
                else if (kept.Count == lines.Count)
                    return;
                WriteWhole(ImageList, Encoding.ASCII.GetBytes(string.Concat(kept.Select(l => l + "\n"))));
            }
            catch (IOException) when (added == null)
            {
            }
        }

        // Writes a file under another name, through to the drive, then gives it its own.
        static void WriteWhole(string path, byte[] bytes)
        {
            // Under another name in the file's own folder until it's whole: a USB drive refuses a rename into another
            // folder (0xC0000022, on the devkit 2026-12-29), which is what ni.txt's and an app's image's would be.
            string unfinished = path.StartsWith(Folder, StringComparison.OrdinalIgnoreCase) ? Unfinished : path + ".new";
            using (var file = new FileStream(unfinished, FileMode.Create, FileAccess.Write))
            {
                file.Write(bytes, 0, bytes.Length);
                file.Flush(true);
            }
            File.Move(unfinished, path, true);
        }

        static void TryDelete(string path)
        {
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
    }
}
