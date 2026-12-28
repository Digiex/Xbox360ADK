// A package in one file (Adk360SingleFile): the package's assemblies and AOT images after the XEX in default.xex,
// where the host reads them (the runtime's src/mono/xsdk/tests/host.c, "A package in one file"). The console's loader
// reads a XEX by the sizes in its headers, so what follows it is nothing to it.
//
//   <the XEX> <files, each at a multiple of 0x800> <index> <footer>
//
// The index is text, a line each, "<offset> <bytes> <name>"; the footer is 32 bytes: "ADK360 BUNDLE 1\n", then the
// index's offset, its bytes, the number of files and the XEX's own bytes, big-endian. A file beside default.xex goes
// before the one of its name in the bundle, so the lists (ni.txt, names.txt, app.txt) and what isn't an assembly or
// an image stay as they are: native DLLs (adkmedia.dll, which a user may replace), the app's content.
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

static class Bundle
{
    const string Magic = "ADK360 BUNDLE 1\n";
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

    // The package's assemblies and images into its default.xex, and gone from beside it. Returns how many.
    public static int Append(string package)
    {
        string xex = Path.Combine(package, "default.xex");
        // The images an app compiles on the console (aot-pending.txt, Adk360.NativeImages) go by the files.
        if (File.Exists(Path.Combine(package, "aot-pending.txt")))
        {
            Console.WriteLine("Adk360.Build: warning: Adk360SingleFile: the package is left in its files, because some of its images are still to be compiled on the console (aot-pending.txt)");
            return 0;
        }
        var files = Directory.GetFiles(package, "*.dll")
            .Where(f => f.EndsWith(".ni.dll", StringComparison.OrdinalIgnoreCase) || Program.IsManaged(f))
            .OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase).ToList();
        if (files.Count == 0)
            return 0;
        long xexBytes = XexBytes(xex);
        // A host that doesn't look for a bundle would find no assembly at all.
        if (File.ReadAllBytes(xex).AsSpan(0, (int)xexBytes).IndexOf(Encoding.ASCII.GetBytes(Magic.TrimEnd('\n'))) < 0)
            throw new InvalidOperationException("Adk360SingleFile: this runtime profile's host doesn't read a package in one file; it takes a profile made after 1.3.1");
        var index = new StringBuilder();
        using (var file = new FileStream(xex, FileMode.Open, FileAccess.ReadWrite))
        {
            file.SetLength(xexBytes);
            file.Seek(0, SeekOrigin.End);
            foreach (string path in files)
            {
                Pad(file);
                byte[] bytes = File.ReadAllBytes(path);
                index.Append($"{file.Position} {bytes.Length} {Path.GetFileName(path)}\n");
                file.Write(bytes);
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
            BinaryPrimitives.WriteUInt32BigEndian(footer.AsSpan(24), (uint)files.Count);
            BinaryPrimitives.WriteUInt32BigEndian(footer.AsSpan(28), (uint)xexBytes);
            file.Write(footer);
        }
        foreach (string path in files)
            File.Delete(path);
        Program.WriteFileList(package);
        Console.WriteLine($"Adk360.Build: {files.Count} assemblies and images in default.xex ({new FileInfo(xex).Length / 1048576.0:0.0} MB)".Replace(',', '.'));
        return files.Count;
    }

    static void Pad(Stream file)
    {
        int pad = (int)((Align - file.Position % Align) % Align);
        file.Write(new byte[pad]);
    }
}
