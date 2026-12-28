using System;
using System.Collections.Generic;
using System.IO;



/// <summary>
/// LZX with a 32 KB window, as a XEX's image is compressed ("normal" compression): written here from the format alone,
/// for the images an app's build compresses (XexCompress). The data goes in frames of 32 KB, each one's bits ending on
/// a 16-bit word, so a frame is a chunk of the file; one block a frame, verbatim or with aligned offsets, whichever is
/// smaller. Matches come from hash chains with one step of lazy matching: about a quarter of the image's size for
/// compiled code, some 7% more than xextool makes of the same images.
/// </summary>
static class Lzx
{
    public const int WindowBytes = 0x8000, FrameBytes = 0x8000;
    const int MinMatch = 2, MaxMatch = 257, Chars = 256, PrimaryLengths = 7, SecondaryLengths = 249;
    const int PositionSlots = 30, MainSymbols = Chars + PositionSlots * 8, PretreeSymbols = 20, AlignedSymbols = 8;
    const int Verbatim = 1, Aligned = 2;
    // The furthest back a match reaches: the window less three.
    const int MaxOffset = WindowBytes - 3;
    const int HashBits = 15, ChainSteps = 96, GoodLength = 64;

    static readonly int[] ExtraBits = new int[PositionSlots + 2], PositionBase = new int[PositionSlots + 2];

    static Lzx()
    {
        for (int i = 0, bits = 0; i < ExtraBits.Length; i += 2)
        {
            ExtraBits[i] = ExtraBits[i + 1] = bits;
            if (i != 0 && bits < 17)
                bits++;
        }
        for (int i = 0, at = 0; i < PositionBase.Length; i++)
        {
            PositionBase[i] = at;
            at += 1 << ExtraBits[i];
        }
    }

    // The bits of a frame: 16-bit words, low byte first, filled from their high bits.
    sealed class BitWriter
    {
        readonly MemoryStream bytes = new();
        uint held;
        int count;

        public void Write(int value, int bits)
        {
            while (bits > 0)
            {
                int take = Math.Min(bits, 16 - count);
                held = (held << take) | ((uint)(value >> (bits - take)) & ((1u << take) - 1));
                count += take;
                bits -= take;
                if (count == 16)
                    Flush();
            }
        }

        void Flush()
        {
            bytes.WriteByte((byte)held);
            bytes.WriteByte((byte)(held >> 8));
            held = 0;
            count = 0;
        }

        public byte[] End()
        {
            if (count > 0)
            {
                held <<= 16 - count;
                Flush();
            }
            return bytes.ToArray();
        }
    }

    // Code lengths for these counts, none over the limit; a lone symbol gets company, since a code of one symbol isn't
    // complete and the decoder takes only complete ones (or none at all).
    static byte[] CodeLengths(int[] counts, int limit)
    {
        int symbols = counts.Length;
        var lengths = new byte[symbols];
        var used = new List<int>();
        for (int i = 0; i < symbols; i++)
            if (counts[i] > 0)
                used.Add(i);
        if (used.Count == 0)
            return lengths;
        var weights = (int[])counts.Clone();
        if (used.Count == 1)
        {
            int other = used[0] == 0 ? 1 : 0;
            weights[other] = 1;
            used.Add(other);
        }
        var parent = new int[used.Count * 2];
        for (; ; )
        {
            // Two queues: the leaves by weight, and the nodes made from them, which come out in order.
            var leaves = used.ToArray();
            Array.Sort(leaves, (a, b) => weights[a] != weights[b] ? weights[a].CompareTo(weights[b]) : a.CompareTo(b));
            int count = leaves.Length;
            var weight = new long[count * 2];
            for (int i = 0; i < count; i++)
                weight[i] = weights[leaves[i]];
            int leaf = 0, node = count, made = count;
            while (made < 2 * count - 1)
            {
                long sum = 0;
                for (int k = 0; k < 2; k++)
                {
                    int take = leaf < count && (node >= made || weight[leaf] <= weight[node]) ? leaf++ : node++;
                    sum += weight[take];
                    parent[take] = made;
                }
                weight[made++] = sum;
            }
            int longest = 0;
            var depth = new int[made];
            for (int i = made - 2; i >= 0; i--)
            {
                depth[i] = depth[parent[i]] + 1;
                if (i < count)
                {
                    lengths[leaves[i]] = (byte)Math.Min(depth[i], 255);
                    longest = Math.Max(longest, depth[i]);
                }
            }
            if (longest <= limit)
                return lengths;
            // Too deep: flatter weights, and again.
            foreach (int symbol in used)
                weights[symbol] = (weights[symbol] + 1) / 2;
        }
    }

    // Canonical codes: by length, then by symbol.
    static int[] Codes(byte[] lengths)
    {
        var next = new int[18];
        var count = new int[18];
        foreach (byte length in lengths)
            count[length]++;
        count[0] = 0;
        for (int length = 1, code = 0; length < 18; length++)
        {
            code = (code + count[length - 1]) << 1;
            next[length] = code;
        }
        var codes = new int[lengths.Length];
        for (int i = 0; i < lengths.Length; i++)
            if (lengths[i] != 0)
                codes[i] = next[lengths[i]]++;
        return codes;
    }

    // A tree's lengths from first to last as the block's header has them: each against the block before's, through a
    // pretree of twenty symbols, with runs of zeros (17, 18) and of one length (19).
    static void WriteLengths(BitWriter bits, byte[] lengths, byte[] before, int first, int last)
    {
        var symbols = new List<(int Symbol, int Extra, int Then)>();
        for (int at = first; at < last;)
        {
            int run = 1;
            while (at + run < last && lengths[at + run] == lengths[at])
                run++;
            int delta = (before[at] - lengths[at] + 17) % 17;
            if (lengths[at] == 0 && run >= 20)
            {
                run = Math.Min(run, 51);
                symbols.Add((18, run - 20, 0));
            }
            else if (lengths[at] == 0 && run >= 4)
            {
                run = Math.Min(run, 19);
                symbols.Add((17, run - 4, 0));
            }
            else if (run >= 4)
            {
                run = Math.Min(run, 5);
                symbols.Add((19, run - 4, delta));
            }
            else
            {
                run = 1;
                symbols.Add((delta, 0, 0));
            }
            at += run;
        }
        var counts = new int[PretreeSymbols];
        foreach (var (symbol, _, then) in symbols)
        {
            counts[symbol]++;
            if (symbol == 19)
                counts[then]++;
        }
        byte[] pretree = CodeLengths(counts, 8);
        int[] codes = Codes(pretree);
        foreach (byte length in pretree)
            bits.Write(length, 4);
        foreach (var (symbol, extra, then) in symbols)
        {
            bits.Write(codes[symbol], pretree[symbol]);
            if (symbol == 17)
                bits.Write(extra, 4);
            else if (symbol == 18)
                bits.Write(extra, 5);
            else if (symbol == 19)
            {
                bits.Write(extra, 1);
                bits.Write(codes[then], pretree[then]);
            }
        }
    }

    static int Slot(int formatted)
    {
        int low = 0, high = PositionSlots - 1;
        while (low < high)
        {
            int middle = (low + high + 1) / 2;
            if (PositionBase[middle] <= formatted)
                low = middle;
            else
                high = middle - 1;
        }
        return low;
    }

    /// <summary>The data's frames, each compressed: a chunk of the file each.</summary>
    public static List<byte[]> Compress(byte[] data)
    {
        var chunks = new List<byte[]>();
        var head = new int[1 << HashBits];
        var chain = new int[WindowBytes];
        Array.Fill(head, -1);
        var mainBefore = new byte[MainSymbols];
        var lengthBefore = new byte[SecondaryLengths];
        // A match as the decoder keeps the last three offsets: 0, 1 and 2 name them again.
        int r0 = 1, r1 = 1, r2 = 1;
        var literals = new int[FrameBytes];
        var matchLengths = new int[FrameBytes];
        var matchOffsets = new int[FrameBytes];
        int inserted = 0;

        int Hash(int at) => ((data[at] << 10) ^ (data[at + 1] << 5) ^ data[at + 2]) & ((1 << HashBits) - 1);

        void Insert(int upTo)
        {
            for (; inserted < upTo; inserted++)
            {
                if (inserted + 2 >= data.Length)
                    continue;
                int hash = Hash(inserted);
                chain[inserted & (WindowBytes - 1)] = head[hash];
                head[hash] = inserted;
            }
        }

        int Same(int at, int from, int most)
        {
            int length = 0;
            while (length < most && data[from + length] == data[at + length])
                length++;
            return length;
        }

        // The best match at a place, no longer than most: one of the last three offsets when it's nearly as long.
        (int Length, int Offset) Find(int at, int most)
        {
            if (most < MinMatch)
                return (0, 0);
            int length = 0, offset = 0;
            if (at + 2 < data.Length && most >= 3)
            {
                Insert(at);
                int steps = ChainSteps;
                for (int from = head[Hash(at)]; from >= 0 && at - from <= MaxOffset && steps-- > 0; from = chain[from & (WindowBytes - 1)])
                {
                    if (data[from + length] != data[at + length])
                        continue;
                    int same = Same(at, from, most);
                    if (same > length)
                    {
                        length = same;
                        offset = at - from;
                        if (same >= most)
                            break;
                    }
                }
                // Three bytes from far back cost more than three literals.
                if (length < 3 || (length == 3 && offset > 2048))
                    length = 0;
            }
            int repeated = 0, repeatedOffset = 0;
            for (int k = 0; k < 3; k++)
            {
                int back = k == 0 ? r0 : k == 1 ? r1 : r2;
                if (back > at)
                    continue;
                int same = Same(at, at - back, most);
                if (same > repeated)
                {
                    repeated = same;
                    repeatedOffset = back;
                }
            }
            if (repeated >= MinMatch && repeated + 1 >= length)
                return (repeated, repeatedOffset);
            return (length, offset);
        }

        for (int frame = 0; frame < data.Length; frame += FrameBytes)
        {
            int end = Math.Min(frame + FrameBytes, data.Length);
            var mainCounts = new int[MainSymbols];
            var lengthCounts = new int[SecondaryLengths];
            var alignedCounts = new int[AlignedSymbols];
            int tokens = 0;
            // What each token is for the decoder: its main symbol, and for a match its length symbol and offset bits.
            var mainOf = new int[FrameBytes];
            var footer = new int[FrameBytes];
            (int Length, int Offset)? ahead = null;
            for (int at = frame; at < end;)
            {
                var (length, offset) = ahead ?? Find(at, Math.Min(MaxMatch, end - at));
                ahead = null;
                if (length >= MinMatch && length < GoodLength && at + 1 < end)
                {
                    // One step ahead: a longer match there, and this byte goes as it is. (What was found there holds
                    // for the next turn: a literal changes none of the last three offsets.)
                    ahead = Find(at + 1, Math.Min(MaxMatch, end - at - 1));
                    if (ahead.Value.Length > length + (offset == r0 ? 1 : 0))
                        length = 0;
                    else
                        ahead = null;
                }
                if (length < MinMatch)
                {
                    literals[tokens] = data[at];
                    matchLengths[tokens] = 0;
                    mainOf[tokens] = data[at];
                    mainCounts[data[at]]++;
                    tokens++;
                    at++;
                    continue;
                }
                int formatted;
                if (offset == r0)
                    formatted = 0;
                else if (offset == r1)
                {
                    formatted = 1;
                    (r0, r1) = (r1, r0);
                }
                else if (offset == r2)
                {
                    formatted = 2;
                    (r0, r2) = (r2, r0);
                }
                else
                {
                    formatted = offset + 2;
                    (r0, r1, r2) = (offset, r0, r1);
                }
                int slot = Slot(formatted);
                int header = Math.Min(length - MinMatch, PrimaryLengths);
                matchLengths[tokens] = length;
                matchOffsets[tokens] = formatted;
                mainOf[tokens] = Chars + (slot << 3) + header;
                footer[tokens] = slot;
                mainCounts[mainOf[tokens]]++;
                if (header == PrimaryLengths)
                    lengthCounts[length - MinMatch - PrimaryLengths]++;
                if (ExtraBits[slot] >= 3)
                    alignedCounts[(formatted - PositionBase[slot]) & 7]++;
                tokens++;
                Insert(Math.Min(at + length, data.Length));
                at += length;
            }

            byte[] main = CodeLengths(mainCounts, 16), lengths = CodeLengths(lengthCounts, 16), aligned = CodeLengths(alignedCounts, 7);
            int[] mainCodes = Codes(main), lengthCodes = Codes(lengths), alignedCodes = Codes(aligned);
            // Aligned offsets: the low three bits of an offset through a tree of their own, where that's fewer bits than
            // three each and the tree's 24.
            long alignedBits = 24, plainBits = 0;
            for (int i = 0; i < AlignedSymbols; i++)
            {
                alignedBits += (long)alignedCounts[i] * aligned[i];
                plainBits += (long)alignedCounts[i] * 3;
            }
            bool useAligned = alignedBits < plainBits;

            var bits = new BitWriter();
            if (frame == 0)
                bits.Write(0, 1); // no translation of x86 calls
            bits.Write(useAligned ? Aligned : Verbatim, 3);
            bits.Write((end - frame) >> 8, 16);
            bits.Write((end - frame) & 0xFF, 8);
            if (useAligned)
                foreach (byte length in aligned)
                    bits.Write(length, 3);
            WriteLengths(bits, main, mainBefore, 0, Chars);
            WriteLengths(bits, main, mainBefore, Chars, MainSymbols);
            WriteLengths(bits, lengths, lengthBefore, 0, SecondaryLengths);
            for (int t = 0; t < tokens; t++)
            {
                int symbol = mainOf[t];
                bits.Write(mainCodes[symbol], main[symbol]);
                if (matchLengths[t] == 0)
                    continue;
                int extraLength = matchLengths[t] - MinMatch - PrimaryLengths;
                if (extraLength >= 0)
                    bits.Write(lengthCodes[extraLength], lengths[extraLength]);
                int slot = footer[t], extra = ExtraBits[slot], value = matchOffsets[t] - PositionBase[slot];
                if (useAligned && extra >= 3)
                {
                    if (extra > 3)
                        bits.Write(value >> 3, extra - 3);
                    bits.Write(alignedCodes[value & 7], aligned[value & 7]);
                }
                else if (extra > 0)
                    bits.Write(value, extra);
            }
            chunks.Add(bits.End());
            mainBefore = main;
            lengthBefore = lengths;
        }
        return chunks;
    }

    // A frame's bits, read back.
    sealed class BitReader
    {
        readonly byte[] bytes;
        int at, count;
        uint held;

        public BitReader(byte[] bytes) => this.bytes = bytes;

        public int Read(int bits)
        {
            int value = 0;
            while (bits > 0)
            {
                if (count == 0)
                {
                    if (at + 1 >= bytes.Length)
                        throw new InvalidDataException("LZX: a frame's bits end early");
                    held = (uint)(bytes[at] | (bytes[at + 1] << 8));
                    at += 2;
                    count = 16;
                }
                int take = Math.Min(bits, count);
                value = (value << take) | (int)((held >> (count - take)) & ((1u << take) - 1));
                count -= take;
                bits -= take;
            }
            return value;
        }

        public bool AtEnd => at >= bytes.Length;
    }

    sealed class Decoder
    {
        readonly int[] first = new int[18], offset = new int[18], count = new int[18];
        readonly int[] symbols;
        readonly bool empty;

        public Decoder(byte[] lengths, int from, int to)
        {
            symbols = new int[to - from];
            for (int i = from; i < to; i++)
                count[lengths[i]]++;
            count[0] = 0;
            int code = 0, index = 0, space = 0;
            for (int length = 1; length < 18; length++)
            {
                code = (code + count[length - 1]) << 1;
                first[length] = code;
                offset[length] = index;
                index += count[length];
                space += count[length] << (17 - length);
            }
            empty = index == 0;
            if (!empty && space != 1 << 17)
                throw new InvalidDataException("LZX: a tree's code isn't complete");
            var next = (int[])offset.Clone();
            for (int i = from; i < to; i++)
                if (lengths[i] != 0)
                    symbols[next[lengths[i]]++] = i - from;
        }

        public int Read(BitReader bits)
        {
            if (empty)
                throw new InvalidDataException("LZX: a symbol from an empty tree");
            int code = 0;
            for (int length = 1; length < 18; length++)
            {
                code = (code << 1) | bits.Read(1);
                if (code >= first[length] && code - first[length] < count[length])
                    return symbols[offset[length] + code - first[length]];
            }
            throw new InvalidDataException("LZX: a code no symbol has");
        }
    }

    static void ReadLengths(BitReader bits, byte[] lengths, int first, int last)
    {
        var pretree = new byte[PretreeSymbols];
        for (int i = 0; i < PretreeSymbols; i++)
            pretree[i] = (byte)bits.Read(4);
        var decoder = new Decoder(pretree, 0, PretreeSymbols);
        for (int at = first; at < last;)
        {
            int symbol = decoder.Read(bits), run = 1, value;
            if (symbol == 17)
                (run, value) = (bits.Read(4) + 4, 0);
            else if (symbol == 18)
                (run, value) = (bits.Read(5) + 20, 0);
            else if (symbol == 19)
            {
                run = bits.Read(1) + 4;
                value = (lengths[at] - decoder.Read(bits) + 17) % 17;
            }
            else
                value = (lengths[at] - symbol + 17) % 17;
            if (at + run > last)
                throw new InvalidDataException("LZX: a tree's lengths run past its end");
            while (run-- > 0)
                lengths[at++] = (byte)value;
        }
    }

    /// <summary>The frames back into their data, as the console's loader decodes them: the build checks what Compress
    /// made against the image it came from.</summary>
    public static byte[] Decompress(IReadOnlyList<byte[]> chunks, int bytes)
    {
        var data = new byte[bytes];
        var main = new byte[MainSymbols];
        var lengths = new byte[SecondaryLengths];
        var aligned = new byte[AlignedSymbols];
        Decoder mainTree = null, lengthTree = null, alignedTree = null;
        int r0 = 1, r1 = 1, r2 = 1, left = 0, type = 0, at = 0;
        for (int chunk = 0; chunk < chunks.Count; chunk++)
        {
            var bits = new BitReader(chunks[chunk]);
            if (chunk == 0 && bits.Read(1) != 0)
                throw new InvalidDataException("LZX: x86 call translation isn't read here");
            int end = Math.Min(at + FrameBytes, bytes);
            while (at < end)
            {
                if (left == 0)
                {
                    type = bits.Read(3);
                    left = (bits.Read(16) << 8) | bits.Read(8);
                    if (type != Verbatim && type != Aligned)
                        throw new InvalidDataException($"LZX: a block of type {type}");
                    if (type == Aligned)
                    {
                        for (int i = 0; i < AlignedSymbols; i++)
                            aligned[i] = (byte)bits.Read(3);
                        alignedTree = new Decoder(aligned, 0, AlignedSymbols);
                    }
                    ReadLengths(bits, main, 0, Chars);
                    ReadLengths(bits, main, Chars, MainSymbols);
                    mainTree = new Decoder(main, 0, MainSymbols);
                    ReadLengths(bits, lengths, 0, SecondaryLengths);
                    lengthTree = new Decoder(lengths, 0, SecondaryLengths);
                }
                int symbol = mainTree.Read(bits);
                if (symbol < Chars)
                {
                    data[at++] = (byte)symbol;
                    left--;
                    continue;
                }
                symbol -= Chars;
                int length = symbol & PrimaryLengths;
                if (length == PrimaryLengths)
                    length += lengthTree.Read(bits);
                length += MinMatch;
                int slot = symbol >> 3, offset;
                if (slot == 0)
                    offset = r0;
                else if (slot == 1)
                {
                    offset = r1;
                    (r0, r1) = (r1, r0);
                }
                else if (slot == 2)
                {
                    offset = r2;
                    (r0, r2) = (r2, r0);
                }
                else
                {
                    int extra = ExtraBits[slot], value = 0;
                    if (type == Aligned && extra >= 3)
                    {
                        if (extra > 3)
                            value = bits.Read(extra - 3) << 3;
                        value += alignedTree.Read(bits);
                    }
                    else if (extra > 0)
                        value = bits.Read(extra);
                    offset = PositionBase[slot] - 2 + value;
                    (r0, r1, r2) = (offset, r0, r1);
                }
                if (offset > at || at + length > end || length > left)
                    throw new InvalidDataException("LZX: a match outside its frame or the data");
                for (int i = 0; i < length; i++, at++)
                    data[at] = data[at - offset];
                left -= length;
            }
        }
        if (at != bytes)
            throw new InvalidDataException("LZX: the frames hold less than the data");
        return data;
    }
}
