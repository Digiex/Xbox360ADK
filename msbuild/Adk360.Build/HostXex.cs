// A runtime profile's host XEX (package/default.xex and aot/host.xex), as xsdk's elf2xex writes it: its image range,
// where the .ni.dll images go after it, and what's set after the link: the JIT pool's size and the title the console
// takes it for.
//
// The pool is the image's last section (xsdk.ld's .jit, zeros the XEX doesn't store), and the host takes the pool to
// run to the image's end, from the PE headers' SizeOfImage (the runtime's src/mono/xsdk/tests/host.c,
// mono_xsdk_title_jit_pool). So a larger pool is pages of code added to the image's end: their page descriptors, the
// image's size in the security info and the PE headers, the last section's size, and the digests over them. The
// stored data doesn't grow: the loader fills the image past the last block with zeros.
//
// The title is the execution info header's title ID: the Xbox Dashboard's, FFFE07D1, unless the project sets another
// (docs/getting-started.md, "The title ID"). Without that header the title runs as 00000000. A title's name is a small database in the image's first page, after the PE
// headers, which the resource info header names after the title ID. Both as elf2xex's --title-id and --title-name.
using System;
using System.Collections.Generic;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

static class HostXex
{
    const uint PageBytes = 0x10000;
    const int SecurityInfoBytes = 0x184, DescriptorBytes = 0x18;
    const uint HeaderFileFormat = 0x3FF, HeaderImageBase = 0x10201, HeaderImportLibraries = 0x103FF;
    const uint HeaderResourceInfo = 0x2FF, HeaderExecutionInfo = 0x40006;
    const uint HeaderAlignBytes = 0x1000;
    // The Xbox Dashboard's, what an app runs as unless its project says otherwise.
    public const uint DashboardTitleId = 0xFFFE07D1;
    // elf2xex's limit for the name's database, in the image's first page.
    const int TitleNameEnd = 0x800;

    static uint Be(byte[] b, int at) => BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(at));
    static void PutBe(byte[] b, int at, uint value) => BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(at), value);
    static uint Le(byte[] b, int at) => BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(at));
    static void PutLe(byte[] b, int at, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(at), value);
    static int Align(int value, int to) => (value + to - 1) / to * to;

    // The optional headers: key and value (inline, or an offset into the headers).
    static List<(uint Key, uint Value)> Headers(byte[] xex)
    {
        if (xex.Length < 0x18 || xex[0] != 'X' || xex[1] != 'E' || xex[2] != 'X' || xex[3] != '2')
            throw new InvalidDataException("not an XEX2 file");
        uint count = Be(xex, 0x14);
        return Enumerable.Range(0, (int)count).Select(i => (Be(xex, 0x18 + 8 * i), Be(xex, 0x1C + 8 * i))).ToList();
    }

    static bool Inline(uint key) => (key & 0xFF) <= 1;

    // Where the image is loaded: its base and its end.
    public static (uint Base, uint End) ImageRange(byte[] xex)
    {
        var headers = Headers(xex);
        uint imageBase = headers.First(h => h.Key == HeaderImageBase).Value;
        int security = (int)Be(xex, 0x10);
        return (imageBase, imageBase + Be(xex, security + 4));
    }

    public static (uint Base, uint End) ImageRange(string path) => ImageRange(File.ReadAllBytes(path));

    // A XEX taken apart: what Write puts together again. Nothing changed gives the file back as it is (elf2xex's layout
    // throughout), which is what's checked.
    sealed class Parts
    {
        // The first 0x18 bytes and the security info, whose sizes, counts and digests Write fills in.
        public byte[] Start, Security;
        // The headers that are a value, and those that are a block.
        public readonly SortedDictionary<uint, uint> Values = new();
        public readonly SortedDictionary<uint, byte[]> Blocks = new();
        public byte[] Imports;
        public byte[] Image;
        // The type of each 64 KB page.
        public List<uint> Pages;
        // What the file stores of the image, each run of data and the zeros after it.
        public List<(int Data, int Zeros)> Stored;
    }

    static Parts Read(byte[] xex)
    {
        var headers = Headers(xex);
        int headerSize = (int)Be(xex, 8), security = (int)Be(xex, 0x10);
        uint imageBytes = Be(xex, security + 4);
        int pages = (int)Be(xex, security + 0x180);
        if (Be(xex, security) != SecurityInfoBytes + pages * DescriptorBytes || pages * PageBytes != imageBytes)
            throw new InvalidDataException("the XEX isn't laid out as elf2xex lays out a title: one descriptor a 64 KB page");
        var parts = new Parts
        {
            Start = xex[..0x18],
            Security = xex[security..(security + SecurityInfoBytes)],
            Image = new byte[imageBytes],
            Pages = Enumerable.Range(0, pages).Select(page => Be(xex, security + SecurityInfoBytes + page * DescriptorBytes) & 0xF).ToList(),
            Stored = new List<(int, int)>(),
        };
        foreach (var (key, value) in headers)
        {
            if (Inline(key))
                parts.Values[key] = value;
            else if (key == HeaderImportLibraries)
                parts.Imports = xex[(int)value..headerSize];
            else
                parts.Blocks[key] = xex[(int)value..((int)value + ((key & 0xFF) == 0xFF ? (int)Be(xex, (int)value) : (int)(key & 0xFF) * 4))];
        }

        // The image, from the file format's [data, zeros] blocks (no encryption, basic compression).
        byte[] format = parts.Blocks[HeaderFileFormat];
        if (BinaryPrimitives.ReadUInt16BigEndian(format.AsSpan(4)) != 0 || BinaryPrimitives.ReadUInt16BigEndian(format.AsSpan(6)) != 1)
            throw new InvalidDataException("the XEX's image is encrypted or not in basic compression");
        int from = headerSize, to = 0;
        for (int at = 8; at < format.Length; at += 8)
        {
            int data = (int)Be(format, at), zeros = (int)Be(format, at + 4);
            Buffer.BlockCopy(xex, from, parts.Image, to, data);
            parts.Stored.Add((data, zeros));
            from += data;
            to += data + zeros;
        }
        if (from != xex.Length)
            throw new InvalidDataException("the XEX's blocks don't cover its data");
        return parts;
    }

    static byte[] Write(Parts parts)
    {
        // The page descriptors: each digest covers the next page and its descriptor, the security info's the first's.
        var descriptors = new byte[parts.Pages.Count * DescriptorBytes];
        var next = new byte[20];
        using var sha1 = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        for (int page = parts.Pages.Count - 1; page >= 0; page--)
        {
            int at = page * DescriptorBytes;
            PutBe(descriptors, at, 1 << 4 | parts.Pages[page]);
            next.CopyTo(descriptors, at + 4);
            sha1.AppendData(parts.Image, page * (int)PageBytes, (int)PageBytes);
            sha1.AppendData(descriptors, at, DescriptorBytes);
            next = sha1.GetHashAndReset();
        }

        // The headers, laid out as elf2xex lays them out: the table by key, the security info and the descriptors, the
        // headers' blocks, each aligned to 8, and the import libraries at the end, on 4 KB.
        int imports = parts.Imports?.Length ?? 0;
        int count = parts.Values.Count + parts.Blocks.Count + (parts.Imports == null ? 0 : 1);
        int security = 0x18 + 8 * count, securityBytes = SecurityInfoBytes + descriptors.Length;
        int data = Align(security + securityBytes, 8);
        int headerSize = Align(data + parts.Blocks.Values.Sum(block => Align(block.Length, 8)) + imports, (int)HeaderAlignBytes);
        var header = new byte[headerSize];
        parts.Start.CopyTo(header, 0);
        PutBe(header, 8, (uint)headerSize);
        PutBe(header, 0x10, (uint)security);
        PutBe(header, 0x14, (uint)count);
        var table = new SortedDictionary<uint, uint>(parts.Values);
        foreach (var (key, block) in parts.Blocks)
        {
            table[key] = (uint)data;
            block.CopyTo(header, data);
            data += Align(block.Length, 8);
        }
        if (parts.Imports != null)
        {
            table[HeaderImportLibraries] = (uint)(headerSize - imports);
            parts.Imports.CopyTo(header, headerSize - imports);
        }
        int entry = 0x18;
        foreach (var (key, value) in table)
        {
            PutBe(header, entry, key);
            PutBe(header, entry + 4, value);
            entry += 8;
        }
        parts.Security.CopyTo(header, security);
        PutBe(header, security, (uint)securityBytes);
        PutBe(header, security + 4, (uint)parts.Image.Length);
        next.CopyTo(header, security + 0x114);
        PutBe(header, security + 0x180, (uint)parts.Pages.Count);
        descriptors.CopyTo(header, security + SecurityInfoBytes);
        // The header digest covers everything the signature doesn't.
        sha1.AppendData(header, security + 0x17C, headerSize - (security + 0x17C));
        sha1.AppendData(header, 0, security + 8);
        sha1.GetHashAndReset().CopyTo(header, security + 0x164);

        var result = new byte[headerSize + parts.Stored.Sum(run => run.Data)];
        header.CopyTo(result, 0);
        int from = 0, to = headerSize;
        foreach (var (bytes, zeros) in parts.Stored)
        {
            Buffer.BlockCopy(parts.Image, from, result, to, bytes);
            to += bytes;
            from += bytes + zeros;
        }
        return result;
    }

    // The XEX with bytes more of the image, pages of the last section's kind at its end.
    public static byte[] Grow(byte[] xex, uint bytes)
    {
        if (bytes % PageBytes != 0)
            throw new ArgumentException($"the pool grows by 64 KB pages, not 0x{bytes:X}");
        Parts parts = Read(xex);
        uint imageBytes = (uint)parts.Image.Length;
        Array.Resize(ref parts.Image, (int)(imageBytes + bytes));
        byte[] image = parts.Image;
        // The PE headers at the image's start: SizeOfUninitializedData, SizeOfImage and the last section's sizes.
        var (optional, sections, sectionCount) = PeHeaders(image);
        int last = sections + (sectionCount - 1) * 40;
        if (Le(image, optional + 0x38) != imageBytes || Le(image, last + 12) + Le(image, last + 8) != imageBytes)
            throw new InvalidDataException("the image's last section doesn't end it");
        PutLe(image, optional + 0x0C, Le(image, optional + 0x0C) + bytes);
        PutLe(image, optional + 0x38, imageBytes + bytes);
        PutLe(image, last + 8, Le(image, last + 8) + bytes);
        PutLe(image, last + 16, Le(image, last + 16) + bytes);
        parts.Pages.AddRange(Enumerable.Repeat(parts.Pages[^1], (int)(bytes / PageBytes)));
        return Write(parts);
    }

    // Where the PE optional header and the section headers are, and how many of those there are.
    static (int Optional, int Sections, int Count) PeHeaders(byte[] image)
    {
        int nt = (int)Le(image, 0x3C);
        if (image[0] != 'M' || image[1] != 'Z' || Le(image, nt) != 0x4550)
            throw new InvalidDataException("the image has no PE headers");
        int optional = nt + 0x18;
        return (optional, optional + BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(nt + 0x14)),
            BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(nt + 6)));
    }

    // A title ID as a project gives it, eight hex digits.
    public static uint ParseTitleId(string text) =>
        text.Length == 8 && text.All(char.IsAsciiHexDigit) && Convert.ToUInt32(text, 16) is var id and not 0 ? id
            : throw new ArgumentException($"the title ID (Adk360TitleId) is eight hex digits, such as 41444B01, not \"{text}\"");

    // The title ID the XEX declares, or null where it has none, and the name it gives the title, or null.
    public static (uint? Id, string Name) Title(byte[] xex)
    {
        Parts parts = Read(xex);
        uint? id = parts.Blocks.TryGetValue(HeaderExecutionInfo, out byte[] info) ? Be(info, 12) : null;
        if (!parts.Blocks.TryGetValue(HeaderResourceInfo, out byte[] resources))
            return (id, null);
        // elf2xex's database: the XSTR block holds one string, the title's name.
        int at = (int)(Be(resources, 12) - parts.Values[HeaderImageBase]), end = at + (int)Be(resources, 16);
        int strings = parts.Image.AsSpan(at, end - at).IndexOf("XSTR"u8);
        if (strings < 0)
            return (id, null);
        strings += at + 14;
        return (id, Encoding.UTF8.GetString(parts.Image, strings + 4, BinaryPrimitives.ReadUInt16BigEndian(parts.Image.AsSpan(strings + 2))));
    }

    // The XEX as the title id, or as none (null), named name (null: no name of its own).
    public static byte[] WithTitle(byte[] xex, uint? id, string name)
    {
        if (name != null && id == null)
            throw new ArgumentException("a title's name (Adk360TitleName) needs a title ID of the app's own (Adk360TitleId): the Xbox Dashboard's has its own name");
        Parts parts = Read(xex);
        uint imageBase = parts.Values[HeaderImageBase];
        if (id == null)
            parts.Blocks.Remove(HeaderExecutionInfo);
        else
        {
            // Media ID, version, base version, title ID, platform, executable type, disc 1 of 1, save game ID.
            if (!parts.Blocks.TryGetValue(HeaderExecutionInfo, out byte[] info))
                parts.Blocks[HeaderExecutionInfo] = info = new byte[24] { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 0, 0, 0, 0 };
            PutBe(info, 12, id.Value);
        }
        if (parts.Blocks.Remove(HeaderResourceInfo, out byte[] old))
            parts.Image.AsSpan((int)(Be(old, 12) - imageBase), (int)Be(old, 16)).Clear();
        if (name != null)
        {
            byte[] database = TitleDatabase(name);
            var (_, sections, count) = PeHeaders(parts.Image);
            int at = Align(sections + count * 40, 16);
            if (at + database.Length > TitleNameEnd)
                throw new ArgumentException($"the title's name (Adk360TitleName) is too long by {at + database.Length - TitleNameEnd} bytes");
            if (parts.Image.AsSpan(at, database.Length).ContainsAnyExcept((byte)0))
                throw new InvalidDataException("the image has no room for a title's name after its PE headers");
            database.CopyTo(parts.Image, at);
            var resource = new byte[20];
            PutBe(resource, 0, 20);
            Encoding.ASCII.GetBytes($"{id:X8}").CopyTo(resource, 4);
            PutBe(resource, 12, imageBase + (uint)at);
            PutBe(resource, 16, (uint)database.Length);
            parts.Blocks[HeaderResourceInfo] = resource;
        }
        return Write(parts);
    }

    // The database the console reads a title's name from, as elf2xex writes it: English as the default language, and one
    // string, the name.
    static byte[] TitleDatabase(string name)
    {
        byte[] text = Encoding.UTF8.GetBytes(name);
        using var stream = new MemoryStream();
        void U16(int value) { stream.WriteByte((byte)(value >> 8)); stream.WriteByte((byte)value); }
        void U32(uint value) { U16((int)(value >> 16)); U16((int)(value & 0xFFFF)); }
        const uint ContentBytes = 16;
        uint stringBytes = 14 + 4 + (uint)text.Length;
        stream.Write("XDBF"u8);
        foreach (uint value in new uint[] { 0x10000, 2, 2, 1, 1 })
            U32(value);
        // Its two entries: the kind, the 64-bit ID, where it is and its size; and the free space after them.
        U16(1); U32(0); U32(0x58535443); U32(0); U32(ContentBytes);
        U16(3); U32(0); U32(1); U32(ContentBytes); U32(stringBytes);
        U32(ContentBytes + stringBytes); U32(0xFFFFFFFF - (ContentBytes + stringBytes));
        stream.Write("XSTC"u8);
        U32(1); U32(4); U32(1);
        stream.Write("XSTR"u8);
        U32(1); U32(2 + 4 + (uint)text.Length); U16(1); U16(0x8000); U16(text.Length);
        stream.Write(text);
        return stream.ToArray();
    }

    // Sets the title of the host at path.
    public static void SetTitle(string path, uint? id, string name)
    {
        byte[] xex = File.ReadAllBytes(path);
        if (Title(xex) != (id, name))
            File.WriteAllBytes(path, WithTitle(xex, id, name));
    }

    public static string Describe((uint? Id, string Name) title) =>
        title.Id == null ? "no title ID (it runs as 00000000)" :
            $"title ID {title.Id:X8}" + (title.Name != null ? $", {title.Name}" : "");

    // Sets the pool of the host at path, linked with linkedPool bytes, to poolBytes; prints what it did.
    public static void SetJitPool(string path, uint linkedPool, uint poolBytes)
    {
        if (poolBytes % PageBytes != 0 || poolBytes < linkedPool)
            throw new ArgumentException($"Adk360AotJitPool 0x{poolBytes:X} must be a multiple of 64 KB (0x10000), at least the host's linked pool, 0x{linkedPool:X}");
        if (poolBytes == linkedPool)
            return;
        byte[] grown = Grow(File.ReadAllBytes(path), poolBytes - linkedPool);
        File.WriteAllBytes(path, grown);
        var (imageBase, end) = ImageRange(grown);
        Console.WriteLine($"the host's JIT pool: {poolBytes >> 10} KB (linked with {linkedPool >> 10} KB), the image {imageBase:X8}-{end:X8}");
        // xenia-edge doesn't run JIT code in the 64 KB from 0x84000000 (docs/media.md); a console does.
        uint poolStart = end - poolBytes;
        if (poolStart < XeniaHole.End && end > XeniaHole.Base)
            Console.WriteLine($"warning: the JIT pool ({poolStart:X8}-{end:X8}) holds 0x84000000, where xenia-edge can't run JIT code: " +
                "an app whose JIT reaches it crashes there in xenia, not on a console");
    }

    public static readonly (uint Base, uint End) XeniaHole = (0x84000000, 0x84010000);
}
