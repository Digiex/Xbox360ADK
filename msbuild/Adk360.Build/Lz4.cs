// LZ4's block format, for the files of a package in one file (Bundle.cs): the host unpacks them on its own threads,
// several times faster than the console unpacks a compressed XEX, and hands the console plain images. Written from
// the format's description (a token of two 4-bit lengths, literals, a 2-byte little-endian offset, lengths of 15
// going on in further bytes): for every position the longest match within 64 KB, found through chains of positions
// with the same hash, then the cheapest way to cut the block into literals and matches, worked out from the end
// backwards. A match costs three bytes and more for a long length, a literal one, whatever the offset.
using System;
using System.Buffers.Binary;

static class Lz4
{
    const int MinMatch = 4, LastMatchStart = 12, LastLiterals = 5, MaxOffset = 65535, HashBits = 16;
    // A match this long is taken as found: the positions inside it take its rest instead of searching.
    const int LongMatch = 256;
    // Every length up to this is tried for a match, then its full length alone.
    const int TryLengths = 64;
    // How many earlier positions with the same hash each position is compared with.
    const int Depth = 256;

    public static int Bound(int bytes) => bytes + bytes / 255 + 16;

    static int LengthBytes(int value) => value < 15 ? 0 : 1 + (value - 15) / 255;

    static void PutLength(byte[] to, ref int at, int value)
    {
        if (value < 15)
            return;
        for (value -= 15; value >= 255; value -= 255)
            to[at++] = 255;
        to[at++] = (byte)value;
    }

    // One block of all of data.
    public static byte[] Compress(byte[] data)
    {
        int n = data.Length;
        var head = new int[1 << HashBits];
        Array.Fill(head, -1);
        var previous = new ushort[n + 1];
        var length = new int[n + 1];
        var offset = new ushort[n + 1];
        var cost = new int[n + 1];

        int searchEnd = n >= LastMatchStart ? n - LastMatchStart + 1 : 0;
        for (int i = 0; i < searchEnd; i++)
        {
            int most = n - LastLiterals - i;
            int h = (int)(BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(i)) * 2654435761u >> (32 - HashBits));
            int best = 0, bestOffset = 0;
            if (i > 0 && length[i - 1] > LongMatch)
            {
                best = length[i - 1] - 1;
                bestOffset = offset[i - 1];
            }
            else
            {
                int candidate = head[h];
                for (int tries = Depth; tries > 0 && candidate >= 0 && i - candidate <= MaxOffset; tries--)
                {
                    if (data[candidate + best] == data[i + best])
                    {
                        int same = data.AsSpan(candidate, most).CommonPrefixLength(data.AsSpan(i, most));
                        if (same > best)
                        {
                            best = same;
                            bestOffset = i - candidate;
                            if (best == most)
                                break;
                        }
                    }
                    if (previous[candidate] == 0)
                        break;
                    candidate -= previous[candidate];
                }
            }
            if (best >= MinMatch)
            {
                length[i] = best;
                offset[i] = (ushort)bestOffset;
            }
            previous[i] = head[h] >= 0 && i - head[h] <= MaxOffset ? (ushort)(i - head[h]) : (ushort)0;
            head[h] = i;
        }

        // The cheapest encoding of everything from i on; length[i] becomes the choice at i.
        for (int i = n - 1; i >= 0; i--)
        {
            int cheapest = cost[i + 1] + 1, choice = 0, longest = length[i];
            if (longest >= MinMatch)
            {
                int tried = Math.Min(longest, TryLengths);
                for (int l = MinMatch; l <= tried; l++)
                {
                    int c = 3 + LengthBytes(l - MinMatch) + cost[i + l];
                    if (c <= cheapest)
                    {
                        cheapest = c;
                        choice = l;
                    }
                }
                if (longest > tried)
                {
                    int c = 3 + LengthBytes(longest - MinMatch) + cost[i + longest];
                    if (c <= cheapest)
                    {
                        cheapest = c;
                        choice = longest;
                    }
                }
            }
            cost[i] = cheapest;
            length[i] = choice;
        }

        var packed = new byte[Bound(n)];
        int at = 0, anchor = 0, literals;
        for (int i = 0; i < n;)
        {
            int match = length[i];
            if (match == 0)
            {
                i++;
                continue;
            }
            literals = i - anchor;
            packed[at++] = (byte)(Math.Min(literals, 15) << 4 | Math.Min(match - MinMatch, 15));
            PutLength(packed, ref at, literals);
            Buffer.BlockCopy(data, anchor, packed, at, literals);
            at += literals;
            packed[at++] = (byte)offset[i];
            packed[at++] = (byte)(offset[i] >> 8);
            PutLength(packed, ref at, match - MinMatch);
            i += match;
            anchor = i;
        }
        literals = n - anchor;
        packed[at++] = (byte)(Math.Min(literals, 15) << 4);
        PutLength(packed, ref at, literals);
        Buffer.BlockCopy(data, anchor, packed, at, literals);
        at += literals;
        Array.Resize(ref packed, at);
        return packed;
    }

    // The block's bytes, which are `bytes` of them; throws for a block that isn't. What Compress wrote is checked with it.
    public static byte[] Decompress(byte[] packed, int bytes)
    {
        var data = new byte[bytes];
        int ip = 0, op = 0;
        int Length(int value)
        {
            if (value == 15)
                for (int more = 255; more == 255; value += more)
                    more = packed[ip++];
            return value;
        }
        for (;;)
        {
            int token = packed[ip++];
            int literals = Length(token >> 4);
            Buffer.BlockCopy(packed, ip, data, op, literals);
            ip += literals;
            op += literals;
            if (ip == packed.Length)
                break;
            int offset = packed[ip] | packed[ip + 1] << 8;
            ip += 2;
            int length = Length(token & 15) + MinMatch;
            if (offset == 0 || offset > op)
                throw new InvalidOperationException("LZ4: a match from before the block");
            for (int k = 0; k < length; k++, op++)
                data[op] = data[op - offset];
        }
        if (op != bytes)
            throw new InvalidOperationException("LZ4: the block isn't the length it should be");
        return data;
    }

    // Compress, with what it made kept in the user's folder for the kit (lz4-cache, a file by the bytes' SHA-256):
    // every build packs the same runtime files, 66 MB of them, which takes seconds each time. A file of 64 KB or
    // more only; one not asked for in 30 days goes. A cache that can't be read or written is passed over.
    public static byte[] CompressCached(byte[] bytes)
    {
        if (bytes.Length < 0x10000)
            return Compress(bytes);
        string folder = System.IO.Path.Combine(Settings.UserFolder, "lz4-cache");
        string file = System.IO.Path.Combine(folder, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant() + $"-{bytes.Length}.lz4");
        try
        {
            if (System.IO.File.Exists(file))
            {
                byte[] kept = System.IO.File.ReadAllBytes(file);
                System.IO.File.SetLastWriteTimeUtc(file, DateTime.UtcNow);
                return kept;
            }
        }
        catch (Exception e) when (e is System.IO.IOException || e is UnauthorizedAccessException)
        {
        }
        byte[] block = Compress(bytes);
        try
        {
            System.IO.Directory.CreateDirectory(folder);
            string unfinished = file + "." + Guid.NewGuid().ToString("n");
            System.IO.File.WriteAllBytes(unfinished, block);
            System.IO.File.Move(unfinished, file, true);
            if (Random.Shared.Next(50) == 0)
                foreach (var old in System.Linq.Enumerable.Where(new System.IO.DirectoryInfo(folder).GetFiles(), f => f.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-30)))
                    old.Delete();
        }
        catch (Exception e) when (e is System.IO.IOException || e is UnauthorizedAccessException)
        {
        }
        return block;
    }
}
