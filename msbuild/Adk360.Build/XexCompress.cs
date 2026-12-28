// A title DLL's image compressed: a XEX in basic compression (data and runs of zeros, as NiDll.cs and elf2xex write
// them) into one in normal compression, LZX with a 32 KB window (Lzx.cs), which the console's loader decodes as it
// loads the image. A quarter of the file for an AOT image: less to read from a slow drive, more for the console to do.
//
// The file's headers stay as they are but for the file format header, which says how the image is stored (the window,
// and the first block's size and SHA-1), and the headers' digest over it. After the headers, blocks: each starts with
// the next one's size and SHA-1 (zeros in the last), then holds chunks, a 16-bit size and that many bytes, each the
// LZX of the image's next 32 KB, and a zero size after the last; a block is padded to 0x800 bytes and its SHA-1 is of
// all of it.
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

static class XexCompress
{
    const uint HeaderFileFormat = 0x3FF;
    const int SecurityInfoBytes = 0x184, DescriptorBytes = 0x18;
    const int FormatBytes = 0x24, BlockHeaderBytes = 24, BlockBytes = 0xF000, BlockAlign = 0x800;

    static uint Be(byte[] b, int at) => BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(at));
    static void PutBe(byte[] b, int at, uint value) => BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(at), value);
    static ushort Be16(byte[] b, int at) => BinaryPrimitives.ReadUInt16BigEndian(b.AsSpan(at));
    static void PutBe16(byte[] b, int at, ushort value) => BinaryPrimitives.WriteUInt16BigEndian(b.AsSpan(at), value);

    /// <summary>Whether the file is a XEX whose image is in basic compression and not encrypted: one Compress takes.</summary>
    public static bool IsBasic(byte[] xex)
    {
        if (xex.Length < 0x18 || Be(xex, 0) != 0x58455832)
            return false;
        int count = (int)Be(xex, 0x14);
        for (int i = 0; i < count; i++)
            if (Be(xex, 0x18 + 8 * i) == HeaderFileFormat)
            {
                int format = (int)Be(xex, 0x1C + 8 * i);
                return Be16(xex, format + 4) == 0 && Be16(xex, format + 6) == 1;
            }
        return false;
    }

    public static byte[] Compress(byte[] xex)
    {
        if (!IsBasic(xex))
            throw new InvalidDataException("not a XEX in basic compression");
        int headerSize = (int)Be(xex, 8), security = (int)Be(xex, 0x10), count = (int)Be(xex, 0x14);
        var headers = Enumerable.Range(0, count).Select(i => (Key: Be(xex, 0x18 + 8 * i), Value: (int)Be(xex, 0x1C + 8 * i), At: 0x18 + 8 * i)).ToList();
        var (_, format, formatAt) = headers.First(h => h.Key == HeaderFileFormat);
        int formatBytes = (int)Be(xex, format);

        // The image, from its [data, zeros] blocks.
        var image = new byte[Be(xex, security + 4)];
        int from = headerSize, to = 0;
        for (int at = format + 8; at < format + formatBytes; at += 8)
        {
            int data = (int)Be(xex, at), zeros = (int)Be(xex, at + 4);
            if (from + data > xex.Length || to + data > image.Length)
                throw new InvalidDataException("the XEX's blocks hold more than its file or its image");
            Buffer.BlockCopy(xex, from, image, to, data);
            from += data;
            to += data + zeros;
        }
        // (What the blocks leave of the image's end is zeros too.)
        if (to > image.Length)
            throw new InvalidDataException("the XEX's blocks hold more than its image");

        List<byte[]> chunks = Lzx.Compress(image);
        // Checked here, where it's a build's error: an image the console can't decode is one it won't load, and the
        // assembly would run through the JIT with nothing said but a line in the log.
        if (!Lzx.Decompress(chunks, image.Length).AsSpan().SequenceEqual(image))
            throw new InvalidOperationException("the compressed image doesn't decode to the image it came from");

        // The blocks, each with as many chunks as fit.
        var blocks = new List<byte[]>();
        for (int next = 0; next < chunks.Count;)
        {
            int used = BlockHeaderBytes + 2, first = next;
            while (next < chunks.Count && (next == first || used + 2 + chunks[next].Length <= BlockBytes))
                used += 2 + chunks[next++].Length;
            var block = new byte[(used + BlockAlign - 1) / BlockAlign * BlockAlign];
            int at = BlockHeaderBytes;
            for (int c = first; c < next; c++)
            {
                if (chunks[c].Length > ushort.MaxValue)
                    throw new InvalidOperationException("a compressed frame over 64 KB");
                PutBe16(block, at, (ushort)chunks[c].Length);
                chunks[c].CopyTo(block, at + 2);
                at += 2 + chunks[c].Length;
            }
            blocks.Add(block);
        }
        for (int i = blocks.Count - 2; i >= 0; i--)
        {
            PutBe(blocks[i], 0, (uint)blocks[i + 1].Length);
            SHA1.HashData(blocks[i + 1]).CopyTo(blocks[i], 4);
        }

        // The file format header: where the old one was if this one fits there, else after the headers' last block,
        // in what was padding.
        var header = xex.AsSpan(0, headerSize).ToArray();
        header.AsSpan(format, formatBytes).Clear();
        int place = format;
        if (formatBytes < FormatBytes)
        {
            int end = Math.Max(0x18 + 8 * count, security + SecurityInfoBytes + (int)Be(xex, security + 0x180) * DescriptorBytes);
            foreach (var (key, value, _) in headers)
            {
                if (key == HeaderFileFormat)
                    continue;
                int size = (key & 0xFF) switch { 0 or 1 => 0, 0xFF => (int)Be(xex, value), var words => (int)words * 4 };
                if (size > 0)
                    end = Math.Max(end, value + size);
            }
            place = (end + 7) & ~7;
            if (place + FormatBytes > headerSize || header.AsSpan(place).IndexOfAnyExcept((byte)0) >= 0)
            {
                // No padding to put it in: the headers grow by a sector, and it goes where they ended.
                place = headerSize;
                headerSize += BlockAlign;
                if (headerSize > 0x10000)
                    throw new InvalidDataException("no room in the XEX's headers for the compressed image's");
                Array.Resize(ref header, headerSize);
                PutBe(header, 8, (uint)headerSize);
            }
            PutBe(header, formatAt + 4, (uint)place);
        }
        PutBe(header, place, FormatBytes);
        PutBe16(header, place + 4, 0); // not encrypted
        PutBe16(header, place + 6, 2); // normal compression
        PutBe(header, place + 8, Lzx.WindowBytes);
        PutBe(header, place + 12, (uint)blocks[0].Length);
        SHA1.HashData(blocks[0]).CopyTo(header, place + 16);

        // The headers' digest covers everything the signature doesn't.
        using var sha1 = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        sha1.AppendData(header, security + 0x17C, headerSize - (security + 0x17C));
        sha1.AppendData(header, 0, security + 8);
        sha1.GetHashAndReset().CopyTo(header, security + 0x164);

        var file = new byte[headerSize + blocks.Sum(b => b.Length)];
        header.CopyTo(file, 0);
        int offset = headerSize;
        foreach (byte[] block in blocks)
        {
            block.CopyTo(file, offset);
            offset += block.Length;
        }
        return file;
    }
}
