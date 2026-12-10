// The AOT host's XEX (a runtime profile's aot/host.xex), as xsdk's elf2xex writes it: its image range, where the
// .ni.dll images go after it, and its JIT pool's size, set after the link.
//
// The pool is the image's last section (xsdk.ld's .jit, zeros the XEX doesn't store), and the host takes the pool to
// run to the image's end, from the PE headers' SizeOfImage (the runtime's src/mono/xsdk/tests/host.c,
// mono_xsdk_title_jit_pool). So a larger pool is pages of code added to the image's end: their page descriptors, the
// image's size in the security info and the PE headers, the last section's size, and the digests over them. The
// stored data doesn't grow: the loader fills the image past the last block with zeros.
using System;
using System.Collections.Generic;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

static class HostXex
{
    const uint PageBytes = 0x10000;
    const int SecurityInfoBytes = 0x184, DescriptorBytes = 0x18;
    const uint HeaderFileFormat = 0x3FF, HeaderImageBase = 0x10201, HeaderImportLibraries = 0x103FF;
    const uint HeaderAlignBytes = 0x1000;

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

    // The XEX with bytes more of the image, pages of the last section's kind at its end. bytes 0 gives the file back
    // as it is (elf2xex's layout throughout), which is what's checked.
    public static byte[] Grow(byte[] xex, uint bytes)
    {
        if (bytes % PageBytes != 0)
            throw new ArgumentException($"the pool grows by 64 KB pages, not 0x{bytes:X}");
        var headers = Headers(xex);
        int headerSize = (int)Be(xex, 8), security = (int)Be(xex, 0x10);
        int securityBytes = (int)Be(xex, security);
        uint imageBytes = Be(xex, security + 4);
        int descriptorCount = (int)Be(xex, security + 0x180);
        if (securityBytes != SecurityInfoBytes + descriptorCount * DescriptorBytes || descriptorCount * PageBytes != imageBytes)
            throw new InvalidDataException("the XEX isn't laid out as elf2xex lays out a title: one descriptor a 64 KB page");

        // The image, from the file format's [data, zeros] blocks (no encryption, basic compression).
        int format = (int)headers.First(h => h.Key == HeaderFileFormat).Value;
        if (BinaryPrimitives.ReadUInt16BigEndian(xex.AsSpan(format + 4)) != 0 || BinaryPrimitives.ReadUInt16BigEndian(xex.AsSpan(format + 6)) != 1)
            throw new InvalidDataException("the XEX's image is encrypted or not in basic compression");
        var blocks = new List<(int Data, int Zeros)>();
        for (int at = format + 8; at < format + (int)Be(xex, format); at += 8)
            blocks.Add(((int)Be(xex, at), (int)Be(xex, at + 4)));
        var image = new byte[imageBytes + bytes];
        int from = headerSize, to = 0;
        foreach (var (data, zeros) in blocks)
        {
            Buffer.BlockCopy(xex, from, image, to, data);
            from += data;
            to += data + zeros;
        }
        if (from != xex.Length)
            throw new InvalidDataException("the XEX's blocks don't cover its data");

        // The PE headers at the image's start: SizeOfUninitializedData, SizeOfImage and the last section's sizes.
        int nt = (int)Le(image, 0x3C);
        if (image[0] != 'M' || image[1] != 'Z' || Le(image, nt) != 0x4550)
            throw new InvalidDataException("the image has no PE headers");
        int optional = nt + 0x18;
        int sectionCount = BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(nt + 6));
        int last = optional + BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(nt + 0x14)) + (sectionCount - 1) * 40;
        if (Le(image, optional + 0x38) != imageBytes || Le(image, last + 12) + Le(image, last + 8) != imageBytes)
            throw new InvalidDataException("the image's last section doesn't end it");
        PutLe(image, optional + 0x0C, Le(image, optional + 0x0C) + bytes);
        PutLe(image, optional + 0x38, imageBytes + bytes);
        PutLe(image, last + 8, Le(image, last + 8) + bytes);
        PutLe(image, last + 16, Le(image, last + 16) + bytes);

        // The page descriptors, the added ones of the last page's type; each digest covers the next page and its
        // descriptor, the security info's the first's.
        var types = new uint[descriptorCount + bytes / PageBytes];
        for (int page = 0; page < types.Length; page++)
            types[page] = Be(xex, security + SecurityInfoBytes + Math.Min(page, descriptorCount - 1) * DescriptorBytes) & 0xF;
        var descriptors = new byte[types.Length * DescriptorBytes];
        var next = new byte[20];
        using var sha1 = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        for (int page = types.Length - 1; page >= 0; page--)
        {
            int at = page * DescriptorBytes;
            PutBe(descriptors, at, 1 << 4 | types[page]);
            next.CopyTo(descriptors, at + 4);
            sha1.AppendData(image, page * (int)PageBytes, (int)PageBytes);
            sha1.AppendData(descriptors, at, DescriptorBytes);
            next = sha1.GetHashAndReset();
        }

        // The headers again, laid out as elf2xex lays them out: the security info and descriptors, the blocks of the
        // headers kept by offset, aligned to 8, and the import libraries at the end, on 4 KB.
        int oldData = Align(security + securityBytes, 8);
        int imports = headers.Where(h => h.Key == HeaderImportLibraries).Select(h => (int)h.Value).DefaultIfEmpty(headerSize).First();
        int dataEnd = oldData;
        foreach (var (key, value) in headers)
            if (!Inline(key) && key != HeaderImportLibraries)
                dataEnd = Math.Max(dataEnd, Align((int)value + ((key & 0xFF) == 0xFF ? (int)Be(xex, (int)value) : (int)(key & 0xFF) * 4), 8));
        int newSecurityBytes = SecurityInfoBytes + descriptors.Length;
        int newData = Align(security + newSecurityBytes, 8);
        int importBytes = headerSize - imports;
        int newHeaderSize = Align(newData + (dataEnd - oldData) + importBytes, (int)HeaderAlignBytes);
        int newImports = newHeaderSize - importBytes;
        var header = new byte[newHeaderSize];
        Buffer.BlockCopy(xex, 0, header, 0, security + SecurityInfoBytes);
        PutBe(header, 8, (uint)newHeaderSize);
        for (int i = 0; i < headers.Count; i++)
        {
            var (key, value) = headers[i];
            if (key == HeaderImportLibraries)
                PutBe(header, 0x1C + 8 * i, (uint)newImports);
            else if (!Inline(key))
                PutBe(header, 0x1C + 8 * i, (uint)(value - oldData + newData));
        }
        PutBe(header, security, (uint)newSecurityBytes);
        PutBe(header, security + 4, imageBytes + bytes);
        next.CopyTo(header, security + 0x114);
        PutBe(header, security + 0x180, (uint)types.Length);
        descriptors.CopyTo(header, security + SecurityInfoBytes);
        Buffer.BlockCopy(xex, oldData, header, newData, dataEnd - oldData);
        Buffer.BlockCopy(xex, imports, header, newImports, importBytes);
        sha1.AppendData(header, security + 0x17C, newHeaderSize - (security + 0x17C));
        sha1.AppendData(header, 0, security + 8);
        sha1.GetHashAndReset().CopyTo(header, security + 0x164);

        // The stored data: the same blocks over the image's start, its PE headers changed.
        var result = new byte[newHeaderSize + (xex.Length - headerSize)];
        header.CopyTo(result, 0);
        from = 0;
        to = newHeaderSize;
        foreach (var (data, zeros) in blocks)
        {
            Buffer.BlockCopy(image, from, result, to, data);
            to += data;
            from += data + zeros;
        }
        return result;
    }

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
