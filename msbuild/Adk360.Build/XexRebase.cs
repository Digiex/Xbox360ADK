// Moves a title DLL (a XEX as xsdk's elf2xex --title-dll writes it) to another base, with the relocations its link
// kept (<dll>.relocs, written by tools/xex-relocs.py): the console's loader maps a XEX only at its own base.
//
// The move is of whole 64 KB pages, so in the image only the words xex-relocs.py lists change: an address (+ the move) or
// an address's high half (+ the move's). Then what elf2xex wrote with the base in it: the PE headers' ImageBase, the
// export table's base, the entry point, the image base and the export table's address in the XEX's headers, and the
// import records' addresses in the import libraries, with the digests over all of them. A DLL linked at the new base
// gives the same file, byte for byte (docs/media.md, "The DLL").
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;

static class XexRebase
{
    const uint HeaderEntryPoint = 0x10100, HeaderImageBase = 0x10201, HeaderFileFormat = 0x3FF, HeaderImportLibraries = 0x103FF;
    const int SecurityInfoBytes = 0x184, DescriptorBytes = 0x18;
    const uint ImagePageSize4Kb = 0x10000000;
    const int ZeroRunBytes = 0x1000;
    const uint Move = 0x10000;
    const int R_PPC_ADDR32 = 1, R_PPC_ADDR16_HI = 5, R_PPC_ADDR16_HA = 6, R_PPC_UADDR32 = 24;

    static uint Be(byte[] b, int at) => BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(at));
    static void PutBe(byte[] b, int at, uint value) => BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(at), value);
    static ushort Be16(byte[] b, int at) => BinaryPrimitives.ReadUInt16BigEndian(b.AsSpan(at));
    static void PutBe16(byte[] b, int at, ushort value) => BinaryPrimitives.WriteUInt16BigEndian(b.AsSpan(at), value);

    // The relocations file: the base the DLL was linked at, its image's size, and each relocation, here offset << 5 | type
    // (the types are below 32). The file's version 1, xex-relocs.py's, has offset << 8 | type, which holds an image of
    // 16 MB; version 2, written here and for the AOT images the profile brings (Aot.cs), has them as they are here, for
    // one of 128 MB: CoreLib's image is 17 MB.
    public static (uint Base, uint ImageBytes, uint[] Relocations) ReadRelocations(string path)
    {
        byte[] file = File.ReadAllBytes(path);
        if (file.Length < 8 || System.Text.Encoding.ASCII.GetString(file, 0, 8) != "ADKRELOC")
            throw new InvalidDataException($"{path} isn't a relocations file (tools/xex-relocs.py)");
        using var inflate = new ZLibStream(new MemoryStream(file, 8, file.Length - 8), CompressionMode.Decompress);
        var body = new MemoryStream();
        inflate.CopyTo(body);
        byte[] b = body.ToArray();
        uint version = Be(b, 0);
        if (version != 1 && version != 2)
            throw new InvalidDataException($"{path}: version {version}, not 1 or 2");
        uint count = Be(b, 12);
        var relocations = new uint[count];
        for (int i = 0; i < count; i++)
        {
            uint word = Be(b, 16 + 4 * i);
            relocations[i] = version == 1 ? word >> 8 << 5 | word & 0xFF : word;
        }
        return (Be(b, 4), Be(b, 8), relocations);
    }

    // The file, in version 2: for a DLL moved to another base, and for an AOT image.
    public static void WriteRelocations(string path, (uint Base, uint ImageBytes, uint[] Relocations) relocs)
    {
        var body = new byte[16 + 4 * relocs.Relocations.Length];
        PutBe(body, 0, 2);
        PutBe(body, 4, relocs.Base);
        PutBe(body, 8, relocs.ImageBytes);
        PutBe(body, 12, (uint)relocs.Relocations.Length);
        for (int i = 0; i < relocs.Relocations.Length; i++)
            PutBe(body, 16 + 4 * i, relocs.Relocations[i]);
        var file = new MemoryStream();
        file.Write(System.Text.Encoding.ASCII.GetBytes("ADKRELOC"));
        using (var deflate = new ZLibStream(file, CompressionLevel.SmallestSize, leaveOpen: true))
            deflate.Write(body);
        File.WriteAllBytes(path, file.ToArray());
    }

    public static byte[] Rebase(byte[] xex, (uint Base, uint ImageBytes, uint[] Relocations) relocs, uint newBase)
    {
        if (Be(xex, 0) != 0x58455832)
            throw new InvalidDataException("not an XEX2 file");
        int headerSize = (int)Be(xex, 8), security = (int)Be(xex, 0x10), count = (int)Be(xex, 0x14);
        var headers = Enumerable.Range(0, count).Select(i => (Key: Be(xex, 0x18 + 8 * i), Value: Be(xex, 0x1C + 8 * i), At: 0x18 + 8 * i)).ToList();
        uint oldBase = headers.First(h => h.Key == HeaderImageBase).Value;
        uint imageBytes = Be(xex, security + 4);
        if (oldBase != relocs.Base || imageBytes != relocs.ImageBytes)
            throw new InvalidDataException($"the relocations are of an image of 0x{relocs.ImageBytes:X} bytes at {relocs.Base:X8}, " +
                $"not this DLL's 0x{imageBytes:X} at {oldBase:X8}: they came from another build of it");
        if (newBase % Move != 0)
            throw new ArgumentException($"a DLL moves to a base on 64 KB, not {newBase:X8}");
        uint delta = newBase - oldBase;
        if (delta == 0)
            return (byte[])xex.Clone();

        // The image, from its [data, zeros] blocks.
        int format = (int)headers.First(h => h.Key == HeaderFileFormat).Value;
        if (Be16(xex, format + 4) != 0 || Be16(xex, format + 6) != 1)
            throw new InvalidDataException("the DLL's image is encrypted or not in basic compression");
        var blocks = new List<(int Data, int Zeros)>();
        for (int at = format + 8; at < format + (int)Be(xex, format); at += 8)
            blocks.Add(((int)Be(xex, at), (int)Be(xex, at + 4)));
        var image = new byte[imageBytes];
        int from = headerSize, to = 0;
        foreach (var (data, zeros) in blocks)
        {
            Buffer.BlockCopy(xex, from, image, to, data);
            from += data;
            to += data + zeros;
        }

        foreach (uint relocation in relocs.Relocations)
        {
            int at = (int)(relocation >> 5);
            switch ((int)(relocation & 0x1F))
            {
                case R_PPC_ADDR32:
                case R_PPC_UADDR32:
                    PutBe(image, at, Be(image, at) + delta);
                    break;
                case R_PPC_ADDR16_HI:
                case R_PPC_ADDR16_HA:
                    PutBe16(image, at, (ushort)(Be16(image, at) + (delta >> 16)));
                    break;
                default:
                    throw new InvalidDataException($"relocation type {relocation & 0x1F} at 0x{at:X}");
            }
        }

        // The PE headers' ImageBase, and the export table's base (its ninth word, after the magic and five zeros).
        int optional = (int)BinaryPrimitives.ReadUInt32LittleEndian(image.AsSpan(0x3C)) + 0x18;
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(optional + 0x1C), newBase);
        uint exportTable = Be(xex, security + 0x160);
        if (exportTable != 0)
        {
            int table = (int)(exportTable - oldBase);
            if (Be(image, table) != 0x48000000 || Be(image, table + 4) != 0x00485645 || Be(image, table + 32) != oldBase >> 16)
                throw new InvalidDataException("the DLL's export table isn't where its headers say");
            PutBe(image, table + 32, newBase >> 16);
        }

        var header = xex.AsSpan(0, headerSize).ToArray();
        foreach (var (key, value, at) in headers)
            if (key == HeaderEntryPoint)
                PutBe(header, at + 4, value + delta);
            else if (key == HeaderImageBase)
                PutBe(header, at + 4, newBase);
        PutBe(header, security + 0x110, newBase);
        if (exportTable != 0)
            PutBe(header, security + 0x160, exportTable + delta);

        // The import libraries: each record's addresses move; each record's digest covers the next record's body, the
        // security info's the first's.
        using var sha1 = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        var imports = headers.Where(h => h.Key == HeaderImportLibraries).Select(h => (int?)h.Value).FirstOrDefault();
        if (imports is int library)
        {
            int libraries = (int)Be(header, library + 8);
            int at = library + 12 + (int)Be(header, library + 4);
            var records = new List<(int At, int Size)>();
            for (int i = 0; i < libraries; i++)
            {
                int size = (int)Be(header, at);
                int addresses = Be16(header, at + 4 + 20 + 14);
                for (int a = 0; a < addresses; a++)
                {
                    int word = at + 4 + 20 + 16 + 4 * a;
                    PutBe(header, word, Be(header, word) + delta);
                }
                records.Add((at, size));
                at += size;
            }
            var next = new byte[20];
            for (int i = records.Count - 1; i >= 0; i--)
            {
                var (recordAt, size) = records[i];
                next.CopyTo(header, recordAt + 4);
                sha1.AppendData(next);
                sha1.AppendData(header, recordAt + 24, size - 24);
                next = sha1.GetHashAndReset();
            }
            next.CopyTo(header, security + 0x12C);
        }

        // The page descriptors' digests, over the moved image.
        int descriptors = (int)Be(header, security + 0x180);
        int pageBytes = (Be(header, security + 0x10C) & ImagePageSize4Kb) != 0 ? 0x1000 : 0x10000;
        var digest = new byte[20];
        int pages = 0;
        for (int d = 0; d < descriptors; d++)
            pages += (int)(Be(header, security + SecurityInfoBytes + d * DescriptorBytes) >> 4);
        if ((long)pages * pageBytes != imageBytes)
            throw new InvalidDataException("the DLL's page descriptors don't cover its image");
        int pageAt = pages;
        for (int d = descriptors - 1; d >= 0; d--)
        {
            int at = security + SecurityInfoBytes + d * DescriptorBytes;
            int span = (int)(Be(header, at) >> 4);
            pageAt -= span;
            digest.CopyTo(header, at + 4);
            sha1.AppendData(image, pageAt * pageBytes, span * pageBytes);
            sha1.AppendData(header, at, DescriptorBytes);
            digest = sha1.GetHashAndReset();
        }
        digest.CopyTo(header, security + 0x114);
        sha1.AppendData(header, security + 0x17C, headerSize - (security + 0x17C));
        sha1.AppendData(header, 0, security + 8);
        sha1.GetHashAndReset().CopyTo(header, security + 0x164);

        // The data, in the same blocks: a moved address is never zero, so no page changes between data and zeros.
        var result = new byte[xex.Length];
        header.CopyTo(result, 0);
        from = 0;
        to = headerSize;
        foreach (var (data, zeros) in blocks)
        {
            for (int page = from; page < from + data; page += ZeroRunBytes)
                if (image.AsSpan(page, Math.Min(ZeroRunBytes, from + data - page)).IndexOfAnyExcept((byte)0) < 0 && page != 0)
                    throw new InvalidDataException("a page of the moved image became zeros: the DLL needs its blocks laid out again");
            Buffer.BlockCopy(image, from, result, to, data);
            to += data;
            from += data + zeros;
        }
        return result;
    }
}
