// adk360 aot <package> --runtime-profile <profile> [options]: compiles an app's package ahead of time (docs/aot.md),
// with no PowerShell and no WSL, on any OS xenia-edge (or a devkit's XBDM) can be reached from.
//
// For each assembly (--assembly, repeated; by default the app's own, the ADK's libraries, Avalonia's and Skia's that the
// UI runs on with its SimpleTheme, and CoreLib, System.Linq and System.Collections):
// 1. Its image is looked up in the image cache (--image-cache; <Settings.UserFolder>/aot-images/<the profile's
//    AotCompiler id, CacheFolder>, since an image fits only the runtime that compiled it), by the assembly's module version id
//    and those of the package's assemblies it references.
// 2. A missing image is compiled by the runtime itself: the profile's aot/compiler.xex runs over a copy of the package,
//    in xenia-edge (--compile-on Xenia, the default) or on a devkit (--compile-on Devkit), with
//    "--aot=static,asmonly,<options>", and writes PowerPC assembly text. With no Xenia setting, xenia-edge is
//    downloaded (XeniaDownload.cs), unless --no-xenia-download.
// Then the host, the profile's aot/host.xex, is copied in as default.xex with its JIT pool grown to --jit-pool's bytes
// (8 MB by default; HostXex.cs) and the title the package step gave the app, and each image becomes a title DLL beside it, <assembly>.ni.dll (NiDll.cs), laid out
// from the host's end (or --dll-base), the framework's first and the app's last, below 0x8C000000; ni.txt lists them
// for the host.
//
// The images every app has alike (CoreLib's, Avalonia's, the kit's own libraries') come with the profile, compiled
// already, in aot/images: <assembly>.ni.dll, its <assembly>.ni.relocs (what moves it to another base, as XexRebase
// reads them) and images.txt, "<the image's name in the cache> <file>" a line. One that fits the package's assembly
// (the same build of it and of what it references) and the way this build compiles (no profile, the default options)
// is taken as it is, moved to where this package has room for it. --ship-images <folder> writes them, from a run that
// compiles them all (tools/New-Release.ps1).
//
// When a compile fails (no xenia for this PC, say) and the build has no profile, the package is made without the images
// that are missing, and aot-pending.txt names their assemblies: the app compiles them on the console at its first start
// (Adk360.NativeImages' CompilePending, which XboxApp.Run calls). --compile-on Console leaves them all to it.
//
// --profile <app.aotprofile> [--profile-only]: an AOT profile recorded on the console (docs/aot.md, "Compiled from a
// profile"). --compile-only <file>: compile the images, write "<assembly> <image>" a line each to the file, and leave
// the package as it is (tools\Aot-XboxApp.ps1 links them into the host with -NoDll, -Relink or -JitPool, in WSL).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

static class Aot
{
    const string DefaultOptions = "hybrid";
    static readonly string[] DefaultEnv = { "MONO_XSDK_AOT_INSTANCES=calls", "MONO_XSDK_AOT_INSTANCE_DEPTH=3" };
    // From a profile only, the instances come from the profile (docs/aot.md): Silverdash's XEX 29.3 MB instead of 37.4.
    static readonly string[] ProfileOnlyEnv = { "MONO_XSDK_AOT_INSTANCES=calls", "MONO_XSDK_AOT_INSTANCE_DEPTH=0", "MONO_XSDK_AOT_PROFILE_INSTANCES=listed" };
    static readonly Regex Progress = new("Compiled|returned|Assert|exit:");

    public static int Run(string[] args)
    {
        string package = null, runtimeProfile = null, options = DefaultOptions, compileOn = "Xenia", profile = null, imageCache = null, compileOnly = null;
        string dllBase = null, shipImages = null;
        uint? jitPool = null;
        bool profileOnly = false, download = true, packedHost = false, packImages = false, shippedOnly = false;
        int compressShare = 0;
        double compileSeconds = 7200;
        var assemblies = new List<string>();
        var references = new List<string>();
        List<string> env = null;
        for (int i = 0; i < args.Length; i++)
        {
            string Value() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"aot: {args[i]} needs a value");
            switch (args[i])
            {
                case "--runtime-profile": runtimeProfile = Value(); break;
                case "--assembly": assemblies.Add(Value()); break;
                case "--app-assembly": references.Add(Value()); break;
                case "--assemblies-file":
                    assemblies.AddRange(File.ReadAllLines(Value()).Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('#')));
                    break;
                case "--options": options = Value(); break;
                case var o when o.StartsWith("--options="): options = o["--options=".Length..]; break;
                case "--env": (env ??= new List<string>()).Add(Value()); break;
                case "--compile-on": compileOn = Value(); break;
                case "--profile": profile = Value(); break;
                case "--profile-only": profileOnly = true; break;
                case "--compile-seconds": compileSeconds = double.Parse(Value(), System.Globalization.CultureInfo.InvariantCulture); break;
                case "--dll-base": dllBase = Value(); break;
                case "--jit-pool": jitPool = ParseBytes(Value()); break;
                case "--image-cache": imageCache = Value(); break;
                case "--compile-only": compileOnly = Value(); break;
                case "--packed-host": packedHost = true; break;
                case "--pack-images": packImages = true; break;
                // The images that come with the kit and no other (Adk360Aot=runtime, a Debug build's): nothing is
                // compiled, and the app's own assemblies run through the JIT.
                case "--shipped-only": shippedOnly = true; break;
                case "--no-xenia-download": download = false; break;
                case "--ship-images": shipImages = Path.GetFullPath(Value()); break;
                case "--compress-images":
                    compressShare = int.Parse(Value(), System.Globalization.CultureInfo.InvariantCulture);
                    if (compressShare < 0 || compressShare > 100)
                        throw new ArgumentException("--compress-images takes a share of the images' bytes, 0 to 100");
                    break;
                default:
                    if (package != null || args[i].StartsWith("--"))
                        throw new ArgumentException($"aot: unexpected {args[i]}");
                    package = args[i];
                    break;
            }
        }
        if (package == null || runtimeProfile == null)
            throw new ArgumentException("usage: aot <package> --runtime-profile <profile> [--assembly <name>]... [--compile-on Xenia|Devkit|Console] [--no-xenia-download] [--profile <file> [--profile-only]] [--compile-only <list>]");
        if (compileOn != "Xenia" && compileOn != "Devkit" && compileOn != "Console")
            throw new ArgumentException($"aot: --compile-on is Xenia, Devkit or Console, not {compileOn}");
        if (profile != null && !File.Exists(profile))
            profile = null;
        env ??= (profileOnly && profile != null ? ProfileOnlyEnv : DefaultEnv).ToList();

        package = Path.GetFullPath(package);
        runtimeProfile = Path.GetFullPath(runtimeProfile);
        string compiler = Path.Combine(runtimeProfile, "aot", "compiler.xex");
        if (!File.Exists(compiler))
            throw new InvalidOperationException($"the runtime profile {runtimeProfile} isn't ready for AOT: it has no aot/compiler.xex " +
                "(tools/New-RuntimeProfile.ps1 -Aot makes one; a release from 0.2.0 on and Adk360.Runtime.Xenon have it)");
        imageCache ??= CacheFolder(runtimeProfile);
        Directory.CreateDirectory(imageCache);

        // The app's package as the host sees it: app.txt names the app; names.txt maps renamed files.
        string app = File.ReadLines(Path.Combine(package, "app.txt")).First().Trim();
        var renamed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string names = Path.Combine(package, "names.txt");
        if (File.Exists(names))
            foreach (string line in File.ReadAllLines(names))
            {
                string[] pair = line.Split(' ', 2);
                renamed[pair[1]] = pair[0];
            }
        string PackageFile(string name)
        {
            string file = name + ".dll";
            string path = Path.Combine(package, renamed.TryGetValue(file, out string shortName) ? shortName : file);
            return File.Exists(path) ? path : null;
        }
        bool listed = assemblies.Count > 0;
        if (!listed)
            assemblies.AddRange(new[] { app, "Adk360.Platform", "Adk360.Controls", "Avalonia.Base", "Avalonia.Controls", "Avalonia.Skia",
                "SkiaSharp", "System.Private.CoreLib", "System.Linq", "System.Collections", "Avalonia.Themes.Simple", "Adk360.NativeImages" });
        // The app's other assemblies, with the default list alone: a native DLL among them, or one that isn't in the
        // package, is passed over. One of them that doesn't compile is left to the JIT, with a warning (below).
        var own = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (listed)
            references.Clear();
        foreach (string name in references)
            if (!assemblies.Contains(name, StringComparer.OrdinalIgnoreCase) && PackageFile(name) is string file && Program.IsManaged(file))
            {
                assemblies.Add(name);
                own.Add(name);
            }

        // Images compiled other than by default (the options, the environment, a profile) are cached by a hash of how,
        // as tools\Aot-XboxApp.ps1 named them.
        string how = $"{options}|{string.Join(";", env)}";
        if (profile != null)
            how += $"|{Convert.ToHexString(SHA1.HashData(File.ReadAllBytes(profile)))}|{(profileOnly ? "True" : "False")}";
        string variant = how == $"{DefaultOptions}|{string.Join(";", DefaultEnv)}" ? "" :
            "-" + Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(how)).AsSpan(0, 4)).ToLowerInvariant();
        // An image also names the build of every assembly its code reaches, and Mono leaves the whole image unused, its
        // assembly to the JIT, once one of them is another build: Adk360.Controls' image compiled before a change to
        // Adk360.Platform that left Adk360.Controls.dll as it was. So an image is cached by its assembly's references
        // as well: a hash of the module version ids of the package's assemblies it references, and of theirs. CoreLib
        // isn't among them; the cache's folder is one CoreLib's.
        var referenced = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        var mvids = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
        string References(string name, string path)
        {
            var reached = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            var pending = new Queue<(string Name, string Path)>();
            pending.Enqueue((name, path));
            while (pending.Count > 0)
            {
                var from = pending.Dequeue();
                if (!referenced.TryGetValue(from.Name, out string[] names))
                    referenced[from.Name] = names = Program.References(from.Path).ToArray();
                foreach (string reference in names)
                {
                    if (reference.Equals("System.Private.CoreLib", StringComparison.OrdinalIgnoreCase) ||
                        reference.Equals(name, StringComparison.OrdinalIgnoreCase) || reached.Contains(reference))
                        continue;
                    string file = PackageFile(reference);
                    if (file == null)
                        continue;
                    reached.Add(reference);
                    if (!mvids.ContainsKey(reference))
                        mvids[reference] = Program.Mvid(file);
                    pending.Enqueue((reference, file));
                }
            }
            if (reached.Count == 0)
                return "";
            string all = string.Join(";", reached.Select(r => $"{r.ToLowerInvariant()}={mvids[r]}"));
            return "-" + Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(all)).AsSpan(0, 6)).ToLowerInvariant();
        }

        // The profile's own images, by their names in the cache: only for a build that compiles as they were.
        var shipped = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string shippedFolder = Path.Combine(runtimeProfile, "aot", "images");
        if (variant == "" && compileOnly == null && shipImages == null && File.Exists(Path.Combine(shippedFolder, "images.txt")))
            foreach (string line in File.ReadAllLines(Path.Combine(shippedFolder, "images.txt")))
                if (line.Split(' ', 2) is [var key, var file] && File.Exists(Path.Combine(shippedFolder, file)) &&
                    File.Exists(Path.Combine(shippedFolder, Path.ChangeExtension(file, ".relocs"))))
                    shipped[key] = Path.Combine(shippedFolder, file);
        string Shipped(string image) => shipped.GetValueOrDefault(Path.GetFileNameWithoutExtension(image));

        var images = new List<(string Name, string Image)>();
        foreach (string name in assemblies.Distinct())
        {
            string path = PackageFile(name);
            if (path == null)
            {
                Console.WriteLine($"not in the package, left to the JIT: {name}");
                continue;
            }
            images.Add((name, Path.Combine(imageCache, $"{name}-{Program.Mvid(path)}{References(name, path)}{variant}.s")));
        }

        if (shippedOnly)
        {
            images = images.Where(i => Shipped(i.Image) != null).ToList();
            // All of them or none: with some of the framework left to the JIT the app would want the JIT host's larger
            // pool, so the package stays as the package step made it, with that host (an app that pins another
            // Avalonia, a profile with no images or no AOT host).
            if (images.Count == 0 || images.Count < shipped.Count || !File.Exists(Path.Combine(runtimeProfile, "aot", "host.xex")))
            {
                Console.WriteLine(shipped.Count == 0
                    ? "this runtime profile has no images of its own: the package is left to the JIT"
                    : $"the kit's images don't all fit the package's assemblies ({images.Count} of {shipped.Count} do): the package is left to the JIT");
                foreach (string old in Directory.GetFiles(package, "*.ni.dll").Concat(new[] { "aot.txt", "ni.txt", "aot-pending.txt" }.Select(f => Path.Combine(package, f))))
                    File.Delete(old);
                return 0;
            }
            Console.WriteLine($"the kit's images: {string.Join(", ", images.Select(i => i.Name))}; the rest runs through the JIT");
        }
        // The app's other assemblies are compiled after the rest, each by itself (below).
        var missing = images.Where(i => !File.Exists(i.Image) && Shipped(i.Image) == null && !own.Contains(i.Name)).ToList();
        var missingOwn = images.Where(i => !File.Exists(i.Image) && Shipped(i.Image) == null && own.Contains(i.Name)).ToList();
        bool compiled = true;
        // Images compiled as the console compiles them itself can be left to it; a build with a profile or its own
        // options would get others there, so it stops instead.
        bool consoleCan = variant == "" && compileOnly == null && shipImages == null;
        if (missing.Count > 0 && compileOn == "Console")
        {
            if (!consoleCan)
                throw new InvalidOperationException("--compile-on Console (Adk360AotCompileOn=Console) is for a build with no AOT profile and the default options: the console compiles whole assemblies");
        }
        else if (missing.Count > 0)
        {
            try
            {
                Compile(package, compiler, missing, options, env, profile, profileOnly, compileOn, download, compileSeconds);
            }
            catch (Exception e) when (consoleCan && e is not ArgumentException)
            {
                compiled = false;
                // As MSBuild reads a warning from a tool's output.
                Console.WriteLine($"adk360 aot : warning ADK1002: the images couldn't be compiled on {compileOn}: {e.Message.ReplaceLineEndings(" ").TrimEnd('.')}. " +
                    "The app is packaged without them and compiles them on the console at its first start, which takes a while there. " +
                    "(Adk360Aot=false builds without ahead-of-time images; https://digiex.github.io/Xbox360ADK/aot/)");
            }
        }
        // A library the app references may hold code the compiler can't take: it runs through the JIT, as it did
        // before these were compiled, and the rest of the app is compiled as it is. When nothing could be compiled
        // here, they're the console's to try with the rest.
        var left = new List<string>();
        if (compiled && compileOn != "Console")
            foreach (var image in missingOwn)
            {
                try
                {
                    Compile(package, compiler, new List<(string Name, string Image)> { image }, options, env, profile, profileOnly, compileOn, download, compileSeconds);
                }
                catch (Exception e) when (e is not ArgumentException)
                {
                    left.Add(image.Name);
                    Console.WriteLine($"adk360 aot : warning ADK1003: {image.Name} couldn't be compiled ahead of time and runs through the JIT: {e.Message.ReplaceLineEndings(" ").TrimEnd('.')}. " +
                        "(Adk360AotReferences=false compiles none of the app's references; aot-assemblies.txt lists the assemblies to compile; https://digiex.github.io/Xbox360ADK/aot/)");
                }
            }
        images = images.Where(i => !left.Contains(i.Name)).ToList();
        var pending = images.Where(i => !File.Exists(i.Image) && Shipped(i.Image) == null).Select(i => i.Name).ToList();
        images = images.Where(i => !pending.Contains(i.Name)).ToList();
        // From a profile, an assembly the recorded run called nothing of has an image with no code in it, which would
        // still be a file to load at every start, on 64 KB pages of its own: it gets none, and runs through the JIT
        // should something of it be called after all. It isn't the console's to compile either: aot-pending.txt is
        // only written by a build with no profile.
        if (profile != null && profileOnly && shipImages == null)
        {
            var empty = images.Where(i => NoMethods(i.Image)).Select(i => i.Name).ToList();
            if (empty.Count > 0)
            {
                Console.WriteLine($"no image, the profile has no method of theirs: {string.Join(", ", empty)}");
                images = images.Where(i => !empty.Contains(i.Name)).ToList();
            }
        }

        if (compileOnly != null)
        {
            File.WriteAllLines(compileOnly, images.Select(i => $"{i.Name} {i.Image}"));
            return 0;
        }

        string host = Path.Combine(runtimeProfile, "aot", "host.xex");
        if (!File.Exists(host))
            throw new InvalidOperationException($"the runtime profile {runtimeProfile} has no aot/host.xex: make it again with tools/New-RuntimeProfile.ps1 -Aot, or link the host in a clone (tools/Aot-XboxApp.ps1 -Relink)");
        string defaultXex = Path.Combine(package, "default.xex");
        // The title the package step gave the app (HostXex.cs), which the host it replaces has.
        var title = File.Exists(defaultXex) ? HostXex.Title(File.ReadAllBytes(defaultXex)) : new HostXex.TitleInfo(null);
        // For a package in one file (Bundle.cs), the host linked as a module, which the bundle step packs and puts a stub
        // in front of: this file is the host for now, at its own base, so that its pool, the native DLLs and the images
        // are laid out around it as around any host.
        string moduleHost = Path.Combine(runtimeProfile, "aot", "host-module.xex");
        if (packedHost && !(File.Exists(moduleHost) && File.Exists(Path.Combine(runtimeProfile, "aot", "stub.xex"))))
        {
            Console.WriteLine("the host stays unpacked in default.xex: this runtime profile has no aot/host-module.xex and aot/stub.xex (a profile made after 1.3.1 has)");
            packedHost = false;
        }
        File.Copy(packedHost ? moduleHost : host, defaultXex, true);
        Console.WriteLine($"the host: the profile's aot/{(packedHost ? "host-module.xex, to be packed behind aot/stub.xex" : "host.xex")}, every native entry point in it; {images.Count} images into .ni.dll files");
        // Its pool, from the least it was linked with to what the app wants. A profile made before profile.json said how
        // much that is has a host that takes the linked pool alone (2 MB).
        uint? linkedPool = ProfileValue(runtimeProfile, "AotHostJitPool") is string linked ? ParseBytes(linked) : null;
        if (linkedPool != null)
            HostXex.SetJitPool(defaultXex, linkedPool.Value, jitPool ?? DefaultJitPool);
        else if (jitPool != null)
            throw new InvalidOperationException($"the runtime profile {runtimeProfile} has a host whose JIT pool can't be set: make it again " +
                "with tools/New-RuntimeProfile.ps1 -Aot (a release from 0.2.1 on has one), or build without Adk360AotJitPool");
        HostXex.SetTitle(defaultXex, title);
        Console.WriteLine($"the host's title: {HostXex.Describe(title)}");
        // Native DLLs clear of this host, which isn't the package's JIT host (NativeDlls.cs); then the images from the
        // host's end, around them and past what xenia-edge keeps for itself (NiDll.cs).
        NativeDlls.Place(package);
        // A DLL an image, as Silverlight's .ni.dll: the framework's first from the base, the app's own last, so a rebuilt
        // app moves no other (unless its host's pool grows). They end below 0x8C000000, where the devkit maps pages in an
        // ADK app (native/media/Makefile), each on its own 64 KB pages, none over a kept range or a native DLL.
        var order = images.Where(i => i.Name != app).Concat(images.Where(i => i.Name == app)).ToList();
        var kept = NiDll.KeptIn(package);
        const uint limit = 0x8C000000;
        uint next = NiDll.After(dllBase is null or "after" ? NiDll.XexRange(defaultXex).Value.End : Convert.ToUInt32(dllBase, 16), kept);
        var lines = new List<string>();
        var shipList = new List<string>();
        if (shipImages != null)
            Directory.CreateDirectory(shipImages);
        for (int index = 0; index < order.Count; index++)
        {
            var image = order[index];
            // A file name the console takes: at most 42 characters, less the .new or .old an updater adds (Program.ShortenNames).
            string file = image.Name + ".ni.dll";
            if (file.Length > 38)
                file = $"ni{index}.ni.dll";
            string target = Path.Combine(package, file);
            uint end;
            (uint Base, uint End) Clash() => kept.FirstOrDefault(k => next < k.End && end > k.Base);
            if (Shipped(image.Image) is string ready)
            {
                var relocs = XexRebase.ReadRelocations(Path.ChangeExtension(ready, ".relocs"));
                end = next + relocs.ImageBytes;
                for (var clash = Clash(); clash != default; clash = Clash())
                {
                    next = NiDll.After(clash.End, kept);
                    end = next + relocs.ImageBytes;
                }
                if (end > limit)
                    throw new InvalidOperationException($"{file} at {next:X8} ends at {end:X8}, past {limit:X8}");
                // Where it was made for, it's the file as it is: not copied again over one a build before this copied.
                var from = new FileInfo(ready);
                var to = new FileInfo(target);
                if (next != relocs.Base)
                    File.WriteAllBytes(target, XexRebase.Rebase(File.ReadAllBytes(ready), relocs, next));
                else if (!to.Exists || to.Length != from.Length || to.LastWriteTimeUtc != from.LastWriteTimeUtc)
                {
                    File.Copy(ready, target, true);
                    File.SetLastWriteTimeUtc(target, from.LastWriteTimeUtc);
                }
            }
            else
            {
                var relocations = shipImages != null ? new List<uint>() : null;
                byte[] xex = NiDll.Build(image.Image, next, out end, relocations);
                for (var clash = Clash(); clash != default; clash = Clash())
                {
                    next = NiDll.After(clash.End, kept);
                    relocations?.Clear();
                    xex = NiDll.Build(image.Image, next, out end, relocations);
                }
                if (end > limit)
                    throw new InvalidOperationException($"{file} at {next:X8} ends at {end:X8}, past {limit:X8}");
                File.WriteAllBytes(target, xex);
                if (shipImages != null && image.Name != app)
                {
                    File.WriteAllBytes(Path.Combine(shipImages, file), xex);
                    XexRebase.WriteRelocations(Path.Combine(shipImages, Path.ChangeExtension(file, ".relocs")), (next, end - next, relocations.ToArray()));
                    shipList.Add($"{Path.GetFileNameWithoutExtension(image.Image)} {file}");
                }
            }
            lines.Add($"{file} {next:X8} {end:X8}");
            Console.WriteLine($"  {lines[^1]}{(Shipped(image.Image) != null ? " (the profile's)" : "")}");
            next = end;
        }
        if (shipImages != null)
            File.WriteAllLines(Path.Combine(shipImages, "images.txt"), shipList);
        // A previous build's image DLLs go.
        foreach (string old in Directory.GetFiles(package, "*.ni.dll"))
            if (!lines.Any(l => l.StartsWith(Path.GetFileName(old) + " ", StringComparison.OrdinalIgnoreCase)))
                File.Delete(old);
        foreach (string old in new[] { "aot.dll", "ahead.txt", "aot-pending.txt" })
            File.Delete(Path.Combine(package, old));
        // The package's copies compressed (Adk360AotCompress, XexCompress.cs), last of all (the list of files, which has
        // their sizes, is written after this): the ones kept and shipped
        // stay as they were made, which is how they're moved to another base. An image the console compiles on its
        // first start isn't. With a share under 100, the largest images until that much of the images' bytes is
        // compressed: reading a file and loading the one before go on side by side on the console, so a drive that
        // reads the plain files faster than the console decodes them is best served by some of each.
        // Packed with LZ4 instead (Adk360AotCompress=lz4), which the host unpacks on its reader's thread before the
        // loader is asked, at 400 MB a second: a third of the bytes to read and a plain image for the kernel. The
        // images alone: a native DLL is the kernel's to read. The file is "ADK360Z1", the image's bytes big-endian
        // and one block (the runtime's src/mono/xsdk/tests/host.c, NI_PACKED_MAGIC).
        if (packImages && File.ReadAllBytes(host).AsSpan().IndexOf("ADK360 HOST READS ADK360Z1"u8) < 0)
            Console.WriteLine("the images' files stay as they are: this runtime profile's host reads none packed with LZ4 (a profile made after 1.3.1 does)");
        else if (packImages)
        {
            var files = lines.Select(l => Path.Combine(package, l.Split(' ')[0])).ToList();
            long before = 0, after = 0;
            Parallel.ForEach(files, file =>
            {
                byte[] image = File.ReadAllBytes(file);
                byte[] block = Lz4.CompressCached(image);
                if (!Lz4.Decompress(block, image.Length).AsSpan().SequenceEqual(image))
                    throw new InvalidOperationException($"{Path.GetFileName(file)} doesn't unpack to itself");
                System.Threading.Interlocked.Add(ref before, image.Length);
                if (block.Length + 12 >= image.Length)
                {
                    System.Threading.Interlocked.Add(ref after, image.Length);
                    return;
                }
                var packed = new byte[12 + block.Length];
                Encoding.ASCII.GetBytes("ADK360Z1", packed);
                System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(packed.AsSpan(8), (uint)image.Length);
                block.CopyTo(packed, 12);
                File.WriteAllBytes(file, packed);
                System.Threading.Interlocked.Add(ref after, packed.Length);
            });
            Console.WriteLine(FormattableString.Invariant($"{files.Count} images packed (LZ4): {before / 1048576.0:0.0} MB of files in {after / 1048576.0:0.0} MB"));
        }
        else if (compressShare > 0)
        {
            // The package's native DLLs with them (adkmedia.dll, an app's own), placed by now: they load the same way,
            // if later, at the app's first use of them.
            var files = lines.Select(l => l.Split(' ')[0]).Concat(NiDll.NativeDllRanges(package).Select(d => d.File))
                .Select(f => new FileInfo(Path.Combine(package, f))).Where(f => XexCompress.IsBasic(File.ReadAllBytes(f.FullName)))
                .OrderByDescending(f => f.Length).ToList();
            long before = files.Sum(f => f.Length), wanted = before * compressShare / 100, taken = 0;
            var chosen = files.TakeWhile(f => taken < wanted && (taken += f.Length) > 0).Select(f => f.FullName).ToList();
            Parallel.ForEach(chosen, file => File.WriteAllBytes(file, XexCompress.Compress(File.ReadAllBytes(file))));
            long after = files.Sum(f => new FileInfo(f.FullName).Length);
            Console.WriteLine(FormattableString.Invariant($"{chosen.Count} of {files.Count} images and native DLLs compressed: {before / 1048576.0:0.0} MB of files in {after / 1048576.0:0.0} MB"));
        }
        if (pending.Count > 0)
        {
            File.WriteAllText(Path.Combine(package, "aot-pending.txt"), string.Join("\r\n", pending) + "\r\n", Encoding.ASCII);
            Console.WriteLine($"left to the console's first start: {string.Join(", ", pending)} (aot-pending.txt)");
        }
        // "<file> <base> <end>": the host reads the file, Adk360.NativeImages the range, to place a plugin's image above.
        File.WriteAllText(Path.Combine(package, "ni.txt"), string.Concat(lines.Select(l => l + "\r\n")), Encoding.ASCII);
        File.WriteAllText(Path.Combine(package, "aot.txt"), string.Join("\r\n", images.Select(i => i.Name)) + "\r\n", Encoding.ASCII);
        // Images made from a profile hold the methods the app runs, so the host resolves what they reach (classes,
        // vtables, strings) ahead of their first calls, on a core of its own while the app starts: ahead.txt names the
        // assemblies in the order to go through them. The app's own first and CoreLib last: the thread and the app's
        // wait on each other's locks, and the app has been through most of CoreLib by the time the thread would
        // (docs/aot.md, "Resolved ahead"). Whole assemblies' images get none: all their methods would bring in classes
        // the app never uses.
        if (profile != null && profileOnly)
        {
            const string coreLib = "System.Private.CoreLib";
            var ahead = images.Where(i => i.Name == app).Concat(images.Where(i => i.Name != app && i.Name != coreLib))
                .Concat(images.Where(i => i.Name == coreLib)).Select(i => i.Name);
            File.WriteAllText(Path.Combine(package, "ahead.txt"), string.Join("\r\n", ahead) + "\r\n", Encoding.ASCII);
        }
        Program.WriteFileList(package);
        Console.WriteLine($"{app} compiled ahead of time: {string.Join(", ", images.Select(i => i.Name))} (aot.txt)");
        return 0;
    }

    // Whether an image's assembly text has no compiled code: nothing with a label between jit_code_start and
    // jit_code_end, where the compiler puts each method and wrapper. One without those marks is taken to have some.
    static bool NoMethods(string image)
    {
        bool inside = false;
        foreach (string line in File.ReadLines(image))
        {
            if (line.StartsWith("jit_code_start:", StringComparison.Ordinal))
                inside = true;
            else if (line.StartsWith("jit_code_end:", StringComparison.Ordinal))
                return inside;
            else if (inside && line.TrimEnd().EndsWith(':'))
                return false;
        }
        return false;
    }

    // Where a profile's images are kept: <the user's folder for the kit>/aot-images/<id>, the id what the images depend
    // on, profile.json's AotCompiler (tools/New-RuntimeProfile.ps1: Mono's AOT runtime and CoreLib), so a profile
    // made again with only the host's own code changed (host.c, xsdk) keeps its images. A profile made before it had
    // one goes by aot/compiler.xex's hash, as before. (adk360 aot-cache <profile> prints it.)
    public static string CacheFolder(string runtimeProfile)
    {
        string id = ProfileValue(runtimeProfile, "AotCompiler") is string text && Regex.IsMatch(text, "^[0-9a-f]+$") ? text : null;
        id ??= Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(runtimeProfile, "aot", "compiler.xex"))))[..16].ToLowerInvariant();
        return Path.Combine(Settings.UserFolder, "aot-images", id);
    }

    // The AOT host's JIT pool unless the app sets one (Adk360AotJitPool): 8 MB, which leaves the image below 0x84000000
    // (HostXex.XeniaHole) and launched about 0.15 s later than 2 MB on the devkit (docs/aot.md, "The JIT pool").
    const uint DefaultJitPool = 0x800000;

    // A size in bytes: 0x hex or decimal.
    static uint ParseBytes(string text) => text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
        ? Convert.ToUInt32(text[2..], 16) : uint.Parse(text, System.Globalization.CultureInfo.InvariantCulture);

    // A string of the profile's profile.json, or null.
    internal static string ProfileValue(string runtimeProfile, string name)
    {
        string json = Path.Combine(runtimeProfile, "profile.json");
        return File.Exists(json) &&
            System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(json).TrimStart('\ufeff'))?[name] is System.Text.Json.Nodes.JsonValue value &&
            value.ToString() is { Length: > 0 } text ? text : null;
    }

    static void Compile(string package, string compiler, List<(string Name, string Image)> missing, string options, List<string> env,
        string profile, bool profileOnly, string compileOn, bool download, double seconds)
    {
        // The user's xenia, else the one the kit downloads.
        string xenia = null;
        string[] xeniaArguments = null;
        if (compileOn == "Xenia" && download && Settings.Get("Xenia") == null)
        {
            xenia = XeniaDownload.Get();
            xeniaArguments = XeniaDownload.Arguments;
        }
        // The compiler runs over a copy of the package, so that each assembly finds its references as the app does.
        string work = Path.Combine(Path.GetTempPath(), $"adk360-aot-{Guid.NewGuid():n}");
        Directory.CreateDirectory(work);
        try
        {
            foreach (string file in Directory.GetFiles(package))
            {
                string name = Path.GetFileName(file);
                if (name is "default.xex" or "app.txt" || name.EndsWith(".log", StringComparison.OrdinalIgnoreCase))
                    continue;
                File.Copy(file, Path.Combine(work, name));
            }
            foreach (string folder in Directory.GetDirectories(package))
                if (Path.GetFileName(folder) != "out")
                    CopyFolder(folder, Path.Combine(work, Path.GetFileName(folder)));
            File.Copy(compiler, Path.Combine(work, "default.xex"));
            Directory.CreateDirectory(Path.Combine(work, "out"));
            string extra = options.Length > 0 ? "," + options : "";
            if (profile != null)
            {
                File.Copy(profile, Path.Combine(work, "app.aotprofile"));
                extra += ",profile=/game:/app.aotprofile";
                if (profileOnly)
                    extra += ",profile-only";
            }
            string host = compileOn == "Devkit" ? Settings.Require("Devkit") : null;
            if (compileOn == "Xenia" && xenia == null)
                Settings.Require("Xenia");
            foreach (var (name, image) in missing)
            {
                string file = name.Replace('.', '_') + ".s";
                var lines = new[] { $"--aot=static,asmonly{extra},outfile=/game:/out/{file}", name }.Concat(env.Select(e => "env:" + e));
                File.WriteAllText(Path.Combine(work, "app.txt"), string.Join("\n", lines), Encoding.ASCII);
                var watch = Stopwatch.StartNew();
                Console.WriteLine($"compiling {name} on {compileOn}");
                string produced;
                if (compileOn == "Xenia")
                {
                    string log = Xenia.Start(work, seconds, true, line =>
                    {
                        if (Progress.IsMatch(line))
                            Console.WriteLine($"  {line}");
                    }, xenia, xeniaArguments);
                    if (log.StartsWith("no default.log"))
                        Console.Write(log[(log.IndexOf('\n') + 1)..]);
                    produced = Path.Combine(work, "out", file);
                }
                else
                {
                    string fetched = Path.Combine(work, "devkit");
                    Xbdm.RunPackage(host, work, @"HDD:\DEVKIT\AdkAot", fetched, seconds, "out", _ => { });
                    string log = Path.Combine(fetched, "default.log");
                    if (File.Exists(log))
                        foreach (string line in File.ReadLines(log).Where(l => Progress.IsMatch(l)))
                            Console.WriteLine($"  {line}");
                    produced = Path.Combine(fetched, "out", file);
                }
                if (!File.Exists(produced))
                    throw new InvalidOperationException($"compiling {name} made no image (the log above says why)");
                File.Move(produced, image, true);
                Console.WriteLine(FormattableString.Invariant($"  {new FileInfo(image).Length / 1048576.0:F1} MB of assembly text in {watch.Elapsed.TotalSeconds:F0} s"));
            }
        }
        finally
        {
            try
            {
                Directory.Delete(work, true);
            }
            catch (IOException)
            {
            }
        }
    }

    static void CopyFolder(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (string file in Directory.GetFiles(from))
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        foreach (string folder in Directory.GetDirectories(from))
            CopyFolder(folder, Path.Combine(to, Path.GetFileName(folder)));
    }
}
