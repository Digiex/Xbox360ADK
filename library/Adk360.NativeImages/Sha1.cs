// SHA-1 in managed code, for the XEX's page and header digests (NiDll.cs) and the plugin hashes (NativeImages.cs): on
// the console a host may have no crypto library for System.Security.Cryptography, and nothing here is about security.
using System;

sealed class Sha1
{
    readonly uint[] state = new uint[5];
    readonly byte[] block = new byte[64];
    readonly uint[] words = new uint[80];
    int filled;
    long total;

    public Sha1() => Reset();

    void Reset()
    {
        state[0] = 0x67452301;
        state[1] = 0xEFCDAB89;
        state[2] = 0x98BADCFE;
        state[3] = 0x10325476;
        state[4] = 0xC3D2E1F0;
        filled = 0;
        total = 0;
    }

    public void AppendData(byte[] data, int offset, int count)
    {
        total += count;
        while (count > 0)
        {
            int take = Math.Min(64 - filled, count);
            Buffer.BlockCopy(data, offset, block, filled, take);
            filled += take;
            offset += take;
            count -= take;
            if (filled == 64)
            {
                Compress();
                filled = 0;
            }
        }
    }

    public void AppendData(byte[] data) => AppendData(data, 0, data.Length);

    /// <summary>
    /// The digest of what was appended, 20 bytes; then it starts over.
    /// </summary>
    public byte[] GetHashAndReset()
    {
        long bits = total * 8;
        block[filled++] = 0x80;
        if (filled > 56)
        {
            Array.Clear(block, filled, 64 - filled);
            Compress();
            filled = 0;
        }
        Array.Clear(block, filled, 56 - filled);
        for (int i = 0; i < 8; i++)
            block[56 + i] = (byte)(bits >> (56 - 8 * i));
        Compress();
        var hash = new byte[20];
        for (int i = 0; i < 5; i++)
        {
            hash[4 * i] = (byte)(state[i] >> 24);
            hash[4 * i + 1] = (byte)(state[i] >> 16);
            hash[4 * i + 2] = (byte)(state[i] >> 8);
            hash[4 * i + 3] = (byte)state[i];
        }
        Reset();
        return hash;
    }

    public static byte[] Hash(byte[] data)
    {
        var sha = new Sha1();
        sha.AppendData(data);
        return sha.GetHashAndReset();
    }

    static uint Rotate(uint value, int bits) => value << bits | value >> (32 - bits);

    void Compress()
    {
        for (int i = 0; i < 16; i++)
            words[i] = (uint)(block[4 * i] << 24 | block[4 * i + 1] << 16 | block[4 * i + 2] << 8 | block[4 * i + 3]);
        for (int i = 16; i < 80; i++)
            words[i] = Rotate(words[i - 3] ^ words[i - 8] ^ words[i - 14] ^ words[i - 16], 1);
        uint a = state[0], b = state[1], c = state[2], d = state[3], e = state[4];
        for (int i = 0; i < 80; i++)
        {
            uint f, k;
            if (i < 20) { f = (b & c) | (~b & d); k = 0x5A827999; }
            else if (i < 40) { f = b ^ c ^ d; k = 0x6ED9EBA1; }
            else if (i < 60) { f = (b & c) | (b & d) | (c & d); k = 0x8F1BBCDC; }
            else { f = b ^ c ^ d; k = 0xCA62C1D6; }
            uint t = Rotate(a, 5) + f + e + k + words[i];
            e = d;
            d = c;
            c = Rotate(b, 30);
            b = a;
            a = t;
        }
        state[0] += a;
        state[1] += b;
        state[2] += c;
        state[3] += d;
        state[4] += e;
    }
}
