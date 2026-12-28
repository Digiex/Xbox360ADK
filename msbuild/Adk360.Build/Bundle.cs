// A package in one file (Adk360SingleFile): the package's assemblies and AOT images after the XEX in default.xex,
// where the host reads them (the runtime's src/mono/xsdk/tests/host.c, "A package in one file"). The console's loader
// reads a XEX by the sizes in its headers, so what follows it is nothing to it.
//
//   <the XEX> <files, each at a multiple of 0x800> <index> <footer>
//
// The index is text, a line each, "<offset> <bytes there> <the file's bytes> <name>"; the footer is 32 bytes:
// "ADK360 BUNDLE 2\n", then the index's offset, its bytes, the number of files and the XEX's own bytes, big-endian.
// A file that takes fewer bytes there than it has is one LZ4 block (Lz4.cs), which the host unpacks as it reads it:
// a third of the images' bytes to read, and the console still gets plain images to load, where a compressed XEX
// (Adk360AotCompress) has it unpack them one at a time. `store` leaves them as they are. A file beside default.xex goes
// before the one of its name in the bundle, so the lists (ni.txt, names.txt, app.txt) and what isn't an assembly or
// an image stay as they are: native DLLs (adkmedia.dll, which a user may replace), the app's content.
//
// The host itself goes in too, where the AOT step left one linked as a module (Aot.cs, --packed-host): the console's
// loader reads the whole of a title's XEX before any of it runs, 20 MB of it the host, which packs to half. Then
// the XEX in front is the profile's aot/stub.xex (the runtime's src/mono/xsdk/tests/stub.c), 20 KB with the app's
// title, which unpacks the entry host.xex and has the kernel load it from memory, as the host has it load the images.
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

static class Bundle
{
    const string Magic = "ADK360 BUNDLE 2\n";
    const int FooterBytes = 32, Align = 0x800;

    // The XEX's bytes in a default.xex: all of it, or what comes before its bundle.
    public static long XexBytes(string xex)
    {
        using var file = File.OpenRead(xex);
        var footer = new byte[FooterBytes];
        if (file.Length < FooterBytes)
            return file.Length;
        file.Seek(-FooterBytes, SeekOrigin.End);
        file.ReadExactly(footer);
        return Encoding.ASCII.GetString(footer, 0, 16) == Magic ? BinaryPrimitives.ReadUInt32BigEndian(footer.AsSpan(28)) : file.Length;
    }

    const string HostName = "host.xex";
    const uint ModuleFlagDll = 8;

    // What a default.xex's bundle holds: each file's name, its own bytes and its bytes there.
    static List<(string Name, long Raw, byte[] Data)> Entries(byte[] file)
    {
        var entries = new List<(string, long, byte[])>();
        if (file.Length < FooterBytes || Encoding.ASCII.GetString(file, file.Length - FooterBytes, 16) != Magic)
            return entries;
        int at = (int)BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(file.Length - 16));
        int bytes = (int)BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(file.Length - 12));
        foreach (string line in Encoding.ASCII.GetString(file, at, bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] parts = line.Split(' ', 4);
            entries.Add((parts[3], long.Parse(parts[2]), file.AsSpan(int.Parse(parts[0]), int.Parse(parts[1])).ToArray()));
        }
        return entries;
    }

    static byte[] Pack(string name, byte[] bytes, bool store)
    {
        byte[] block = store || bytes.Length < 64 ? bytes : Lz4.CompressCached(bytes);
        if (block != bytes && !Lz4.Decompress(block, bytes.Length).AsSpan().SequenceEqual(bytes))
            throw new InvalidOperationException($"Adk360SingleFile: {name} doesn't unpack to itself");
        // One that doesn't shrink (a compressed image) goes as it is.
        return block.Length < bytes.Length ? block : bytes;
    }

    // The package's assemblies and images into its default.xex, and gone from beside it; its host too, behind the
    // runtime profile's stub, if the AOT step left a host that is a module. Returns how many files went in.
    //
    // kitAssemblies, where it isn't null, names the kit's and Avalonia's assemblies (Adk360SingleFile=runtime): they,
    // the runtime profile's own libraries and the images of both go in, what every app has alike, and any other
    // assembly stays in its file with its image, where the app's code and an update find it.
    // An assembly whose image the console is to compile (aot-pending.txt, Adk360.NativeImages) stays in its file
    // either way: the console reads it there to tell which build of it the image fits.
    public static int Append(string package, bool store = false, string runtimeProfile = null, IReadOnlyCollection<string> kitAssemblies = null)
    {
        string xex = Path.Combine(package, "default.xex");
        var stay = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        HashSet<string> runtime = null;
        if (kitAssemblies != null)
        {
            runtime = new HashSet<string>(kitAssemblies, StringComparer.OrdinalIgnoreCase);
            // The profile's libraries, and CoreLib beside its host.
            foreach (string folder in runtimeProfile == null ? Array.Empty<string>() : new[] { "libraries", "package" })
                if (Directory.Exists(Path.Combine(runtimeProfile, folder)))
                    runtime.UnionWith(Directory.GetFiles(Path.Combine(runtimeProfile, folder), "*.dll").Select(f => Path.GetFileNameWithoutExtension(f)));
        }
        string pendingList = Path.Combine(package, "aot-pending.txt");
        if (File.Exists(pendingList))
            stay.UnionWith(File.ReadAllLines(pendingList).Select(l => l.Trim()).Where(l => l.Length > 0));
        // By the names the files have here: a long one's was cut short (names.txt, "<short> <long>" a line).
        var longNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string namesList = Path.Combine(package, "names.txt");
        if (File.Exists(namesList))
            foreach (string[] parts in File.ReadAllLines(namesList).Select(l => l.Split(' ', 2)).Where(p => p.Length == 2))
                longNames[parts[0]] = parts[1].Trim();
        bool Stays(string path)
        {
            string name = Path.GetFileName(path);
            if (name.EndsWith(".ni.dll", StringComparison.OrdinalIgnoreCase))
            {
                string of = name.Substring(0, name.Length - ".ni.dll".Length);
                // An image named by its place in the list (ni12.ni.dll, Aot.cs) is of a long-named assembly, which
                // none of the runtime's with an image is.
                return stay.Contains(of) || (runtime != null && !runtime.Contains(of));
            }
            string assembly = Path.GetFileNameWithoutExtension(longNames.GetValueOrDefault(name, name));
            return stay.Contains(assembly) || (runtime != null && !runtime.Contains(assembly));
        }
        // A package the AOT step left to the JIT (a Debug build none of the kit's images fit) stays in its files.
        if (kitAssemblies != null && !File.Exists(Path.Combine(package, "aot.txt")))
            return 0;
        var files = Directory.GetFiles(package, "*.dll")
            .Where(f => f.EndsWith(".ni.dll", StringComparison.OrdinalIgnoreCase) || Program.IsManaged(f))
            .Where(f => !Stays(f))
            .OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase).ToList();
        byte[] whole = File.ReadAllBytes(xex);
        long xexBytes = XexBytes(xex);
        byte[] front = whole.AsSpan(0, (int)xexBytes).ToArray();
        bool module = (BinaryPrimitives.ReadUInt32BigEndian(front.AsSpan(4)) & ModuleFlagDll) != 0;
        // A host that doesn't look for a bundle would find no assembly in one: the package stays in its files.
        if (kitAssemblies != null && front.AsSpan().IndexOf(Encoding.ASCII.GetBytes(Magic.TrimEnd('\n'))) < 0)
        {
            Console.WriteLine("Adk360.Build: the package stays in its files: this runtime profile's host reads none from default.xex (a profile made after 1.3.1 does)");
            return 0;
        }
        // What a bundle from a build before this one holds stays, but for the files that are beside it again; its
        // host stays unless this build brought another.
        var carried = Entries(whole).Where(e => !(module && e.Name == HostName) &&
            !files.Any(f => string.Equals(Path.GetFileName(f), e.Name, StringComparison.OrdinalIgnoreCase))).ToList();
        if (files.Count == 0 && !module)
            return 0;
        // A host that doesn't look for a bundle would find no assembly at all.
        if (front.AsSpan().IndexOf(Encoding.ASCII.GetBytes(Magic.TrimEnd('\n'))) < 0)
            throw new InvalidOperationException("Adk360SingleFile: this runtime profile's host doesn't read a package in one file; it takes a profile made after 1.3.1");
        (string Name, long Raw, byte[] Data)? packedHost = null;
        if (module)
        {
            // The stub takes the host's place and its title; the host keeps the title's ID alone.
            string stubPath = runtimeProfile == null ? null : Path.Combine(runtimeProfile, "aot", "stub.xex");
            if (stubPath == null || !File.Exists(stubPath))
                throw new InvalidOperationException("Adk360SingleFile: default.xex is a host to pack, and there is no aot/stub.xex to put in front of it: the bundle step takes --runtime-profile, a profile made after 1.3.1");
            var title = HostXex.Title(front);
            byte[] stub = HostXex.WithTitle(File.ReadAllBytes(stubPath), title);
            byte[] host = title.Name == null && title.Icon == null ? front : HostXex.WithTitle(front, new HostXex.TitleInfo(title.Id));
            var (stubRange, hostRange) = (HostXex.ImageRange(stub), HostXex.ImageRange(host));
            if (stubRange.End > hostRange.Base)
                throw new InvalidOperationException($"Adk360SingleFile: the stub's image ends at {stubRange.End:X8}, past the host's base {hostRange.Base:X8}: the profile's aot/stub.xex and aot/host-module.xex aren't of one build");
            packedHost = (HostName, host.Length, Pack(HostName, host, false));
            front = stub;
        }
        var index = new StringBuilder();
        // Packed ahead, on every processor: FormApp's 67 MB take a few seconds.
        var packed = new byte[files.Count][];
        var rawBytes = new long[files.Count];
        long raw = 0;
        System.Threading.Tasks.Parallel.For(0, files.Count, i =>
        {
            byte[] bytes = File.ReadAllBytes(files[i]);
            // An image the AOT step packed for its file (Adk360AotCompress=lz4, Aot.cs: "ADK360Z1", its bytes, one
            // block) goes in as that block, or as itself with store.
            if (bytes.Length > 12 && bytes.AsSpan(0, 8).SequenceEqual("ADK360Z1"u8))
            {
                rawBytes[i] = BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(8));
                packed[i] = bytes.AsSpan(12).ToArray();
                if (store)
                    packed[i] = Lz4.Decompress(packed[i], (int)rawBytes[i]);
            }
            else
            {
                rawBytes[i] = bytes.Length;
                packed[i] = Pack(Path.GetFileName(files[i]), bytes, store);
            }
            System.Threading.Interlocked.Add(ref raw, rawBytes[i]);
        });
        // The host first, then what was there, then the files, by name.
        var entries = new List<(string Name, long Raw, byte[] Data)>();
        if (packedHost != null)
            entries.Add(packedHost.Value);
        entries.AddRange(carried.Where(e => e.Name == HostName));
        entries.AddRange(carried.Where(e => e.Name != HostName)
            .Concat(files.Select((f, i) => (Name: Path.GetFileName(f), Raw: rawBytes[i], Data: packed[i])))
            .OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase));
        using (var file = new FileStream(xex, FileMode.Create, FileAccess.ReadWrite))
        {
            file.Write(front);
            xexBytes = front.Length;
            foreach (var entry in entries)
            {
                Pad(file);
                index.Append($"{file.Position} {entry.Data.Length} {entry.Raw} {entry.Name}\n");
                file.Write(entry.Data);
            }
            Pad(file);
            byte[] text = Encoding.ASCII.GetBytes(index.ToString());
            long indexAt = file.Position;
            file.Write(text);
            if (file.Position + FooterBytes > uint.MaxValue)
                throw new InvalidOperationException("Adk360SingleFile: the package is over 4 GB");
            var footer = new byte[FooterBytes];
            Encoding.ASCII.GetBytes(Magic, footer);
            BinaryPrimitives.WriteUInt32BigEndian(footer.AsSpan(16), (uint)indexAt);
            BinaryPrimitives.WriteUInt32BigEndian(footer.AsSpan(20), (uint)text.Length);
            BinaryPrimitives.WriteUInt32BigEndian(footer.AsSpan(24), (uint)entries.Count);
            BinaryPrimitives.WriteUInt32BigEndian(footer.AsSpan(28), (uint)xexBytes);
            file.Write(footer);
        }
        foreach (string path in files)
            File.Delete(path);
        Program.WriteFileList(package);
        string hostToo = packedHost is { } h ? FormattableString.Invariant($", and the host, {h.Raw / 1048576.0:0.0} MB in {h.Data.Length / 1048576.0:0.0} MB, behind a stub") : "";
        Console.WriteLine(FormattableString.Invariant($"Adk360.Build: {files.Count} {(kitAssemblies != null ? "of the runtime's " : "")}assemblies and images, {raw / 1048576.0:0.0} MB{hostToo}, in default.xex ({new FileInfo(xex).Length / 1048576.0:0.0} MB)"));
        return files.Count;
    }

    static void Pad(Stream file)
    {
        int pad = (int)((Align - file.Position % Align) % Align);
        file.Write(new byte[pad]);
    }
}
