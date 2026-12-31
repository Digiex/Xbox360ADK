// The ADK's tool: the build's helper (msbuild/Adk360.targets runs it), and the commands to run and compile an app,
// as the adk360 command (the Adk360.Tool .NET tool, docs/nuget.md) or dotnet Adk360.Build.dll. It's .NET with no
// native code, so it runs as it is on Windows, Linux and macOS.
//
//   configure [--user] [--xenia <path>] [--devkit <address>] [--runtime <path>] [--xsdk <path>] [--wsl-distro <name>]
//       Saves the kit's settings and lists them (Settings.cs).
//
//   run <package> [--seconds <s>] [--headless]
//       Runs an app's package in xenia-edge, printing its log as it's written (Xenia.cs).
//
//   devkit <package> [--name <name>] [--folder <console folder>] [--seconds <s>] [--out <folder>]
//       Runs an app's package on a devkit or an XBDM console and brings back its log (Xbdm.cs).
//
//   aot-cache <profile>
//       Prints the folder a profile's compiled images are kept in (Aot.cs, CacheFolder).
//
//   aot <package> --runtime-profile <profile> [option...]
//       Compiles an app's package ahead of time into .ni.dll images (Aot.cs).
//
//   publicize <assembly> <out> <type>...
//       Writes a copy of an assembly with the named internal types made public, to compile against; the app runs
//       against the real one and says [assembly: IgnoresAccessChecksTo(...)], which Mono honours. Only the TypeDef
//       rows' visibility bits change, in place. Nested types aren't handled.
//
//   mvid <assembly>...
//       Prints each assembly's name and module version id, a line each: an AOT image fits only the build of an
//       assembly it was compiled from (tools/Aot-XboxApp.ps1 keys its cache by it).
//
//   nativecalls <library> <assembly>...
//       Prints the native library's entry points (libSkiaSharp's) the assemblies can call, a line each: the P/Invoke
//       table a title links keeps only those (NativeCalls.cs says how they're found).
//
//   nidll <base> <limit> <out folder> <file>=<image.s>...
//       Writes Mono AOT images (the AOT compiler's assembly text) as title DLLs the host loads, one an image, laid out
//       one after another from base (hex) and ending by limit (NiDll.cs says how); prints each file, base and end.
//
//   splash <png> <out>
//       Writes a splash screen image as splash.raw, as package --splash does.
//
//   store <package> <out folder> --manifest <silverdash-app.json> [--version <version>]
//       Writes an app's release for the Silverdash360 store: the package as a zip, the manifest and its pictures
//       (Store.cs).
//
//   package <runtime profile> <app output> <package> <app name> [--splash <image>] [--certificates <pem>] [--default-certificates <pem>]
//           [--title-id <8 hex digits>] [--title-name <name>] [argument...]
//       Lays out an app's package: the runtime profile's package folder (the host default.xex and CoreLib), the app's
//       output (its assemblies, the libraries it uses and its files, without the PC's native libraries under
//       runtimes\), then every framework assembly those reference, and what that references, from the profile's
//       libraries folder. app.txt names the app's assembly for the host, then when it was made (env:ADK360_BUILT) and
//       Main's arguments, a line each.
//       --splash: the app's splash screen image (a PNG, Png.cs), shown as the app starts, until its first frame:
//       splash.raw, its pixels as the host reads them (8 bytes, the width and height, big-endian; then each pixel,
//       0x00RRGGBB, big-endian, row by row), scaled down to fit 1280x720 if it's larger.
//       --certificates: the certificate authorities HTTPS trusts, written as ssl\cert.pem, where the host's OpenSSL
//       looks, over one in the app's output; --default-certificates: only when the app's output has none.
//       --title-id and --title-name: the title the console takes the app for (HostXex.cs); by default the Xbox Dashboard's.
//       aot keeps what package set.
//       mvids.txt lists the package's assemblies, "<name> <module version id>" a line, after the compiler's id
//       ("aot-runtime <id>"): what an image compiled on the console was compiled against (Adk360.NativeImages).
//
//   title <xex> [--title-id <8 hex digits> [--title-name <name>] | --like <xex>]
//       Prints the title a host's XEX declares, or sets it, or sets it as another XEX has it.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

static class Program
{
    static int Main(string[] args)
    {
        try
        {
            switch (args.Length > 0 ? args[0] : "")
            {
                case "publicize" when args.Length >= 4:
                    Publicize(args[1], args[2], args.Skip(3).ToArray());
                    return 0;
                case "mvid" when args.Length >= 2:
                    foreach (string path in args.Skip(1))
                        Console.WriteLine($"{Path.GetFileNameWithoutExtension(path)} {Mvid(path)}");
                    return 0;
                case "nativecalls" when args.Length >= 3:
                    foreach (string name in NativeCalls.Find(args[1], args.Skip(2)))
                        Console.WriteLine(name);
                    return 0;
                case "configure":
                    return Settings.Configure(args.Skip(1).ToArray());
                case "run":
                    return Xenia.Run(args.Skip(1).ToArray());
                case "devkit":
                    return Xbdm.Run(args.Skip(1).ToArray());
                case "aot":
                    return Aot.Run(args.Skip(1).ToArray());
                case "store":
                    return Store.Run(args.Skip(1).ToArray());
                case "aot-cache" when args.Length == 2:
                    Console.WriteLine(Aot.CacheFolder(Path.GetFullPath(args[1])));
                    return 0;
                case "splash" when args.Length == 3:
                    WriteSplash(args[1], args[2]);
                    return 0;
                // xex-grow <in.xex> <bytes, hex> <out.xex>: the XEX with its image grown at the end (HostXex.cs), to check
                // the layout against a host linked with a larger pool; 0 gives the file back as it is.
                case "xex-grow" when args.Length == 4:
                    File.WriteAllBytes(args[3], HostXex.Grow(File.ReadAllBytes(args[1]), Convert.ToUInt32(args[2], 16)));
                    return 0;
                // rebase <dll> <dll.relocs> <base, hex> <out>: the title DLL moved to another base (XexRebase.cs).
                case "rebase" when args.Length == 5:
                    File.WriteAllBytes(args[4], XexRebase.Rebase(File.ReadAllBytes(args[1]), XexRebase.ReadRelocations(args[2]),
                        Convert.ToUInt32(args[3], 16)));
                    return 0;
                // compress <dll> <out>: the title DLL with its image in LZX (XexCompress.cs).
                case "compress" when args.Length == 3:
                    File.WriteAllBytes(args[2], XexCompress.Compress(File.ReadAllBytes(args[1])));
                    return 0;
                // bundle <package> [--store] [--runtime-profile <folder>]: the package's assemblies and images into its
                // default.xex, packed unless --store; its host too, behind the profile's stub, if it is one to pack (Bundle.cs).
                case "bundle" when args.Length >= 2:
                {
                    var rest = args.Skip(2).ToList();
                    bool store = rest.Remove("--store");
                    // --runtime: what every app has alike goes in, the runtime profile's libraries and the kit's
                    // assemblies (--kit <name>, each), and the app's own stay in their files with their images.
                    bool runtimeOnly = rest.Remove("--runtime");
                    string runtimeProfile = null;
                    var kit = new List<string>();
                    for (int i = 0; i < rest.Count; i += 2)
                    {
                        if (i + 1 < rest.Count && rest[i] == "--runtime-profile")
                            runtimeProfile = Path.GetFullPath(rest[i + 1]);
                        else if (i + 1 < rest.Count && rest[i] == "--kit")
                            kit.Add(rest[i + 1]);
                        else
                            throw new ArgumentException("bundle <package> [--store] [--runtime (--kit <assembly>)...] [--runtime-profile <folder>]");
                    }
                    Bundle.Append(Path.GetFullPath(args[1]), store, runtimeProfile, runtimeOnly ? kit : null);
                    return 0;
                }
                // place <package>: the package's native DLLs clear of its host and each other (NativeDlls.cs).
                case "place" when args.Length == 2:
                    NativeDlls.Place(Path.GetFullPath(args[1]));
                    return 0;
                // planner <planner.dll> <runtime profile>: warns of each assembly an update's planner references that
                // isn't .NET's or the kit's (docs/updater.md).
                case "planner" when args.Length == 3:
                    return CheckPlanner(Path.GetFullPath(args[1]), Path.GetFullPath(args[2]));
                case "nidll" when args.Length >= 5:
                    return NiDll.Run(args.Skip(1).ToArray());
                case "package" when args.Length >= 5:
                {
                    string[] rest = args.Skip(5).ToArray();
                    string splash = null, titleId = null, titleName = null, titleIcon = null, certificates = null, defaultCertificates = null;
                    // Up to the first that isn't one of these: Main's arguments can be anything.
                    for (; rest.Length >= 2 && rest[0] is "--splash" or "--certificates" or "--default-certificates" or "--title-id" or "--title-name" or "--title-icon"; rest = rest.Skip(2).ToArray())
                    {
                        if (rest[0] == "--splash")
                            splash = rest[1];
                        else if (rest[0] == "--certificates")
                            certificates = rest[1];
                        else if (rest[0] == "--default-certificates")
                            defaultCertificates = rest[1];
                        else if (rest[0] == "--title-id")
                            titleId = rest[1];
                        else if (rest[0] == "--title-icon")
                            titleIcon = rest[1];
                        else
                            titleName = rest[1];
                    }
                    return Package(args[1], args[2], args[3], args[4], splash, certificates, defaultCertificates, titleId, titleName, titleIcon, rest);
                }
                case "title" when args.Length >= 2:
                    return Title(args[1], args.Skip(2).ToArray());
                default:
                    Console.Error.WriteLine("usage: adk360 configure | run <package> | devkit <package> | aot <package> --runtime-profile <profile> " +
                        "| store <package> <out folder> --manifest <silverdash-app.json> [--version <version>] " +
                        "| package <profile> <app output> <package> <app name> [--splash <png>] [--certificates <pem>] [--default-certificates <pem>] [--title-id <id>] [--title-name <name>] [--title-icon <png>] [argument...] | title <xex> [--title-id <id> [--title-name <name>] [--title-icon <png>] | --like <xex>] | splash <png> <out> " +
                        "| place <package> | rebase <dll> <relocs> <base> <out> | compress <dll> <out> | bundle <package> | nidll ... | nativecalls ... | publicize ... | mvid <assembly>... (Program.cs says what each does)");
                    return 2;
            }
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"adk360: error: {e.Message}");
            if (Environment.GetEnvironmentVariable("ADK360_STACK") == "1")
                Console.Error.WriteLine(e);
            return 1;
        }
    }

    static int Title(string xex, string[] options)
    {
        // A package in one file: the title is its first XEX's (the host's, or the stub's in front of a packed host).
        if (Bundle.XexBytes(xex) is long front && front != new FileInfo(xex).Length)
        {
            if (options.Length > 0)
                throw new ArgumentException("title: this default.xex holds its package (Adk360SingleFile): set the title in the project, which sets it before the package goes in");
            Console.WriteLine($"{xex}: {HostXex.Describe(HostXex.Title(File.ReadAllBytes(xex).AsSpan(0, (int)front).ToArray()))}");
            return 0;
        }
        string id = null, name = null, icon = null, like = null;
        for (int i = 0; i < options.Length; i += 2)
        {
            string value = i + 1 < options.Length ? options[i + 1] : throw new ArgumentException($"title: {options[i]} needs a value");
            switch (options[i])
            {
                case "--title-id": id = value; break;
                case "--title-name": name = value; break;
                case "--title-icon": icon = value; break;
                case "--like": like = value; break;
                default: throw new ArgumentException($"title: unexpected {options[i]}");
            }
        }
        if (like != null)
            HostXex.SetTitle(xex, HostXex.Title(File.ReadAllBytes(like)));
        else if (id != null || name != null || icon != null)
            HostXex.SetTitle(xex, new HostXex.TitleInfo(id == null ? null : HostXex.ParseTitleId(id), name, icon == null ? null : HostXex.ReadIcon(icon)));
        Console.WriteLine($"{xex}: {HostXex.Describe(HostXex.Title(File.ReadAllBytes(xex)))}");
        return 0;
    }

    static void Publicize(string assembly, string output, string[] types)
    {
        byte[] bytes = File.ReadAllBytes(assembly);
        var found = new List<string>();
        using (var pe = new PEReader(new MemoryStream(bytes)))
        {
            MetadataReader metadata = pe.GetMetadataReader();
            int table = pe.PEHeaders.MetadataStartOffset + metadata.GetTableMetadataOffset(TableIndex.TypeDef);
            int rowSize = metadata.GetTableRowSize(TableIndex.TypeDef);
            foreach (TypeDefinitionHandle handle in metadata.TypeDefinitions)
            {
                TypeDefinition type = metadata.GetTypeDefinition(handle);
                string name = metadata.GetString(type.Namespace) + "." + metadata.GetString(type.Name);
                if (!types.Contains(name))
                    continue;
                int at = table + (MetadataTokens.GetRowNumber(handle) - 1) * rowSize;
                // The visibility mask is 7; 1 is Public.
                uint flags = (BitConverter.ToUInt32(bytes, at) & ~7u) | 1;
                BitConverter.GetBytes(flags).CopyTo(bytes, at);
                found.Add(name);
            }
        }
        string[] missing = types.Except(found).ToArray();
        if (missing.Length > 0)
            throw new InvalidOperationException($"not in {assembly}: {string.Join(", ", missing)}");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output)));
        File.WriteAllBytes(output, bytes);
    }

    // Lines ending CRLF on every OS, as File.WriteAllLines writes them on Windows: a package made on Linux or macOS is
    // the one made on Windows.
    internal static void WriteLines(string path, IEnumerable<string> lines) =>
        File.WriteAllText(path, string.Concat(lines.Select(l => l + "\r\n")));

    internal static Guid Mvid(string path)
    {
        using var stream = File.OpenRead(path);
        using var pe = new PEReader(stream);
        MetadataReader metadata = pe.GetMetadataReader();
        return metadata.GetGuid(metadata.GetModuleDefinition().Mvid);
    }

    internal static IEnumerable<string> References(string path)
    {
        using var stream = File.OpenRead(path);
        using var pe = new PEReader(stream);
        if (!pe.HasMetadata)
            yield break;
        MetadataReader metadata = pe.GetMetadataReader();
        foreach (AssemblyReferenceHandle handle in metadata.AssemblyReferences)
            yield return metadata.GetString(metadata.GetAssemblyReference(handle).Name);
    }

    // An update's planner (updater\planner.dll) is loaded and run by the version before the one it comes with, which
    // has .NET as its runtime profile had it and the kit's own assemblies, and nothing else for certain: an assembly
    // of the app's or a package's may not be there, or not that version of it. A warning for each such reference.
    static int CheckPlanner(string planner, string runtimeProfile)
    {
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "netstandard", "mscorlib", "System.Private.CoreLib" };
        foreach (string folder in new[] { "libraries", "package" })
        {
            string path = Path.Combine(runtimeProfile, folder);
            if (Directory.Exists(path))
                known.UnionWith(Directory.GetFiles(path, "*.dll").Select(Path.GetFileNameWithoutExtension));
        }
        using var stream = File.OpenRead(planner);
        using var pe = new PEReader(stream);
        if (!pe.HasMetadata)
        {
            Console.WriteLine($"adk360 planner : warning ADK1004: {planner} isn't a .NET assembly: the version it updates can't load it, and plans the update by itself");
            return 0;
        }
        MetadataReader metadata = pe.GetMetadataReader();
        foreach (AssemblyReferenceHandle handle in metadata.AssemblyReferences)
        {
            string name = metadata.GetString(metadata.GetAssemblyReference(handle).Name);
            if (known.Contains(name))
                continue;
            bool kit = name.StartsWith("Adk360.", StringComparison.OrdinalIgnoreCase);
            if (kit)
                continue;
            Console.WriteLine($"adk360 planner : warning ADK1004: the update's planner ({Path.GetFileName(planner)}) references {name}, which is neither .NET's nor the kit's: " +
                "the version that loads the planner may not have it, and then plans the update by itself (docs/updater.md)");
        }
        return 0;
    }

    internal static bool IsManaged(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            using var pe = new PEReader(stream);
            return pe.HasMetadata;
        }
        catch (BadImageFormatException)
        {
            return false;
        }
    }

    static int Package(string profile, string appOutput, string package, string appName, string splash, string certificates, string defaultCertificates, string titleId, string titleName, string titleIcon, string[] arguments)
    {
        // An empty property is none. Checked before the old package goes.
        uint title = string.IsNullOrEmpty(titleId) ? HostXex.DashboardTitleId : HostXex.ParseTitleId(titleId);
        titleName = string.IsNullOrEmpty(titleName) ? null : titleName;
        byte[] icon = string.IsNullOrEmpty(titleIcon) ? null : HostXex.ReadIcon(titleIcon);
        // What reads an icon from an XEX reads the name beside it, so an app with an icon always has one.
        if (icon != null)
            titleName ??= appName;
        string profilePackage = Path.Combine(profile, "package"), libraries = Path.Combine(profile, "libraries");
        if (!File.Exists(Path.Combine(profilePackage, "default.xex")))
            throw new InvalidOperationException($"no runtime profile at {profile}: run tools\\New-RuntimeProfile.ps1 first (docs\\getting-started.md)");
        if (Directory.Exists(package))
            Directory.Delete(package, true);
        CopyTree(profilePackage, package, _ => true);
        // The title before anything else reads the host: aot takes it from here (Aot.cs).
        HostXex.SetTitle(Path.Combine(package, "default.xex"), new HostXex.TitleInfo(title, titleName, icon));
        // The app's output, without what's only for the PC that built it, nor other builds of the app inside it: its
        // publish folder (bin\<Configuration>\<framework>\publish, a package itself), or a build for a runtime
        // identifier (linux-x64\), each a folder with the app's assembly in it.
        var otherBuilds = new HashSet<string>(Directory.GetDirectories(appOutput)
            .Where(folder => File.Exists(Path.Combine(folder, appName + ".dll")))
            .Select(Path.GetFileName), StringComparer.OrdinalIgnoreCase);
        CopyTree(appOutput, package, relative =>
        {
            string first = relative.Split(Path.DirectorySeparatorChar)[0];
            string extension = Path.GetExtension(relative);
            return first != "runtimes" && first != "ref" && !otherBuilds.Contains(first) && extension != ".pdb" && !relative.EndsWith(".deps.json") &&
                !relative.EndsWith(".runtimeconfig.json") && extension != ".exe" &&
                // An assembly's documentation (<name>.xml beside <name>.dll) is for an IDE, not the console.
                !(extension.Equals(".xml", StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(appOutput, Path.ChangeExtension(relative, ".dll"))));
        });
        if (!File.Exists(Path.Combine(package, appName + ".dll")))
            throw new InvalidOperationException($"no {appName}.dll in {appOutput}");

        // The framework assemblies everything references, from the profile.
        var pending = new Queue<string>(Directory.GetFiles(package, "*.dll").Where(IsManaged));
        var missing = new SortedSet<string>();
        while (pending.Count > 0)
            foreach (string name in References(pending.Dequeue()))
            {
                string have = Path.Combine(package, name + ".dll");
                if (File.Exists(have))
                    continue;
                string library = Path.Combine(libraries, name + ".dll");
                if (File.Exists(library))
                {
                    File.Copy(library, have);
                    pending.Enqueue(have);
                }
                else
                    missing.Add(name);
            }
        foreach (string name in missing)
            Console.WriteLine($"Adk360.Build: warning: {name} isn't in the runtime profile; code that uses it will fail on the console");

        if (splash != null)
            WriteSplash(splash, Path.Combine(package, "splash.raw"));
        WriteCertificates(package, certificates, defaultCertificates);
        // Before a long name is shortened.
        string built = BuiltLine(Path.Combine(package, appName + ".dll"));
        ShortenNames(package);
        WriteLines(Path.Combine(package, "app.txt"), new[] { appName, built }.Concat(arguments));
        // Native DLLs clear of the host and of each other, adkmedia.dll moved if its range is taken (NativeDlls.cs).
        NativeDlls.Place(package);
        int assemblies = Directory.GetFiles(package, "*.dll").Length;
        WriteMvids(package, Aot.ProfileValue(profile, "AotCompiler"));
        WriteFileList(package);
        Console.WriteLine($"Adk360.Build: {appName} packaged in {package} ({assemblies} assemblies)");
        return 0;
    }

    // app.txt's line that says when the app was made, in UTC: a console whose clock is older has a wrong one
    // (library\Adk360.Platform\ConsoleClock.cs). The app's assembly's time, so a build that changes nothing writes the same.
    static string BuiltLine(string app)
    {
        DateTime made = File.Exists(app) ? File.GetLastWriteTimeUtc(app) : DateTime.UtcNow;
        if (made > DateTime.UtcNow)
            made = DateTime.UtcNow;
        return $"env:ADK360_BUILT={made.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture)}";
    }

    // ssl\cert.pem: the certificate authorities HTTPS trusts. The app's own (--certificates, or one its output has
    // there already) before the kit's.
    static void WriteCertificates(string package, string certificates, string defaultCertificates)
    {
        string file = Path.Combine(package, "ssl", "cert.pem");
        string source = certificates ?? (File.Exists(file) ? null : defaultCertificates);
        if (source != null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.Copy(source, file, true);
        }
        // OpenSSL reads PEM only, and passes over anything else without a word.
        if (File.Exists(file) && !File.ReadAllText(file).Contains("CERTIFICATE-----"))
            Console.WriteLine($"Adk360.Build: warning: {source ?? @"ssl\cert.pem"} has no certificates in PEM form (-----BEGIN CERTIFICATE-----): HTTPS will trust no server");
    }

    // mvids.txt: what the package's assemblies are, for Adk360.NativeImages on the console, whose images fit only what
    // they were compiled against: the AOT compiler's id, then each assembly's name and module version id, by name.
    static void WriteMvids(string package, string aotCompiler)
    {
        var lines = Directory.GetFiles(package, "*.dll").Where(IsManaged).Select(file =>
        {
            using var stream = File.OpenRead(file);
            using var pe = new PEReader(stream);
            MetadataReader metadata = pe.GetMetadataReader();
            string name = metadata.IsAssembly ? metadata.GetString(metadata.GetAssemblyDefinition().Name) : Path.GetFileNameWithoutExtension(file);
            return $"{name} {metadata.GetGuid(metadata.GetModuleDefinition().Mvid)}";
        }).OrderBy(l => l, StringComparer.Ordinal);
        WriteLines(Path.Combine(package, "mvids.txt"), (aotCompiler != null ? new[] { $"aot-runtime {aotCompiler}" } : Array.Empty<string>()).Concat(lines));
    }

    // files.txt: every file of the package, a path from it a line (/ between folders), itself left out. An app that
    // updates itself tells from it which files of an older version it no longer has: the host loads every DLL beside
    // it (host.c), so one left behind is still loaded. Written again by aot, which adds the images.
    public const string FileList = "files.txt";

    public static void WriteFileList(string package)
    {
        string root = Path.GetFullPath(package).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var paths = Directory.GetFiles(root, "*", SearchOption.AllDirectories)
            .Select(f => f.Substring(root.Length).Replace(Path.DirectorySeparatorChar, '/'))
            .Where(p => !string.Equals(p, FileList, StringComparison.OrdinalIgnoreCase))
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase);
        File.WriteAllText(Path.Combine(package, FileList), string.Join("\r\n", paths) + "\r\n", System.Text.Encoding.ASCII);
    }

    // The console's drive (FATX) holds names of up to 42 characters. An assembly beside default.xex with a name over 38
    // is renamed to its name cut short with ~<n> (System.Runtime.Serialization.F~1.dll), and names.txt, a line each,
    // "<short name> <long name>", tells the host, which hands the runtime both. 38, not 42, leaves room for the four
    // characters an updater adds while it swaps a file in (.new, .old): Silverdash's does, and couldn't write
    // System.ComponentModel.EventBasedAsync.dll.new. Other files that are too long can't be renamed behind the app's
    // back: a warning names them.
    const int MaxName = 42;
    const int MaxAssemblyName = MaxName - 4;

    static void ShortenNames(string package)
    {
        var lines = new List<string>();
        foreach (string file in Directory.GetFiles(package, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal))
        {
            string name = Path.GetFileName(file);
            bool beside = string.Equals(Path.GetDirectoryName(file), Path.GetFullPath(package).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase);
            bool assembly = beside && name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);
            if (name.Length <= (assembly ? MaxAssemblyName : MaxName))
                continue;
            if (!assembly)
            {
                Console.WriteLine($"Adk360.Build: warning: {Path.GetRelativePath(package, file)}'s name is over {MaxName} characters: the console's drive can't hold it; give it a shorter one");
                continue;
            }
            string shortName = null;
            for (int n = 1; shortName == null; n++)
            {
                string suffix = $"~{n}.dll";
                string candidate = name.Substring(0, MaxAssemblyName - suffix.Length) + suffix;
                if (!File.Exists(Path.Combine(package, candidate)))
                    shortName = candidate;
            }
            File.Move(file, Path.Combine(package, shortName));
            lines.Add($"{shortName} {name}");
        }
        if (lines.Count > 0)
            WriteLines(Path.Combine(package, "names.txt"), lines);
    }

    const int ScreenWidth = 1280, ScreenHeight = 720;

    static void WriteSplash(string image, string output)
    {
        if (!Png.IsPng(image))
            throw new InvalidOperationException($"{image} isn't a PNG image: the splash screen is a PNG (SplashScreenImage.png)");
        Png.Image decoded = Png.Decode(image), bitmap = decoded;
        double scale = Math.Min(1, Math.Min((double)ScreenWidth / decoded.Width, (double)ScreenHeight / decoded.Height));
        if (scale < 1)
        {
            bitmap = Png.ScaleDown(decoded, Math.Max(1, (int)(decoded.Width * scale)), Math.Max(1, (int)(decoded.Height * scale)));
            Console.WriteLine($"Adk360.Build: {Path.GetFileName(image)} is {decoded.Width}x{decoded.Height}; scaled to {bitmap.Width}x{bitmap.Height} to fit the screen");
        }
        var bytes = new byte[8 + bitmap.Width * bitmap.Height * 4];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(bytes, (uint)bitmap.Width);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(4), (uint)bitmap.Height);
        int at = 8;
        for (int i = 0; i < bitmap.Rgba.Length; i += 4)
        {
            // Over black, as the screen around it is.
            int alpha = bitmap.Rgba[i + 3];
            bytes[at++] = 0;
            bytes[at++] = (byte)(bitmap.Rgba[i] * alpha / 255);
            bytes[at++] = (byte)(bitmap.Rgba[i + 1] * alpha / 255);
            bytes[at++] = (byte)(bitmap.Rgba[i + 2] * alpha / 255);
        }
        File.WriteAllBytes(output, bytes);
    }

    static void CopyTree(string from, string to, Func<string, bool> include)
    {
        foreach (string file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(from, file);
            if (!include(relative))
                continue;
            string target = Path.Combine(to, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            File.Copy(file, target, true);
        }
    }
}
