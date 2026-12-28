using System;
using System.Collections.Generic;
using System.IO;



/// <summary>
/// LZX with a 32 KB window, as a XEX's image is compressed ("normal" compression): written here from the format alone,
/// for the images an app's build compresses (XexCompress). The data goes in frames of 32 KB, each one's bits ending on
/// a 16-bit word, so a frame is a chunk of the file; a block, with its codes, holds four frames, verbatim or with
/// aligned offsets, whichever is smaller. Each frame is parsed for the fewest bits: every place's matches (the nearest
/// of each length, from hash chains, and the last three offsets) weighed by what their symbols cost, twice, the second
/// time with the block's own code as the costs. About a quarter of the image's size for compiled code, the same as
/// xextool makes of the same images to within half a percent.
/// </summary>
static class Lzx
{
    public const int WindowBytes = 0x8000, FrameBytes = 0x8000;
    const int MinMatch = 2, MaxMatch = 257, Chars = 256, PrimaryLengths = 7, SecondaryLengths = 249;
    const int PositionSlots = 30, MainSymbols = Chars + PositionSlots * 8, PretreeSymbols = 20, AlignedSymbols = 8;
    const int Verbatim = 1, Aligned = 2;
    // The furthest back a match reaches: the window less three.
    const int MaxOffset = WindowBytes - 3;
    const int HashBits = 16, ChainSteps = 64, GoodLength = 64, MatchesKept = 16, BlockFrames = 4;
    // The furthest back two bytes are worth a match.
    const int NearOffset = 512;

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
        int bytes = data.Length, blockMost = BlockFrames * FrameBytes;
        var head = new int[1 << HashBits];
        var pairs = new int[1 << 16];
        var chain = new int[WindowBytes];
        Array.Fill(head, -1);
        Array.Fill(pairs, -1);
        var mainBefore = new byte[MainSymbols];
        var lengthBefore = new byte[SecondaryLengths];
        // A match as the decoder keeps the last three offsets: 0, 1 and 2 name them again.
        int r0 = 1, r1 = 1, r2 = 1;

        // What was found at each place of a block: matches of growing length, each the nearest of its length.
        var found = new byte[blockMost];
        var foundLength = new ushort[blockMost * MatchesKept];
        var foundOffset = new ushort[blockMost * MatchesKept];
        // A block's tokens: a literal (length 0, its byte) or a match (its length, its offset as the stream has it).
        var tokenLength = new ushort[blockMost];
        var tokenValue = new ushort[blockMost];
        var frameTokens = new int[BlockFrames + 1];
        // The cheapest way to each place of a frame: its bits, the step that ends there and the offsets after it.
        var cost = new int[FrameBytes + 1];
        var stepLength = new ushort[FrameBytes + 1];
        var stepOffset = new ushort[FrameBytes + 1];
        var q0 = new int[FrameBytes + 1];
        var q1 = new int[FrameBytes + 1];
        var q2 = new int[FrameBytes + 1];
        var path = new int[FrameBytes];
        // What each symbol costs, in bits: at first a guess, then the last block's code, then this block's own.
        var mainCost = new byte[MainSymbols];
        var lengthCost = new byte[SecondaryLengths];
        Array.Fill(mainCost, (byte)8, 0, Chars);
        Array.Fill(mainCost, (byte)9, Chars, MainSymbols - Chars);
        Array.Fill(lengthCost, (byte)7);

        int Hash(int at) => ((data[at] << 8) ^ (data[at + 1] << 4) ^ data[at + 2] ^ (data[at + 2] << 9)) & ((1 << HashBits) - 1);

        int Same(int at, int from, int most)
        {
            int length = 0;
            while (length < most && data[from + length] == data[at + length])
                length++;
            return length;
        }

        void Insert(int at)
        {
            if (at + 1 < bytes)
                pairs[(data[at] << 8) | data[at + 1]] = at;
            if (at + 2 < bytes)
            {
                int hash = Hash(at);
                chain[at & (WindowBytes - 1)] = head[hash];
                head[hash] = at;
            }
        }

        // The matches at a place, none longer than most; the longest one's length.
        int Find(int at, int slot, int most)
        {
            int count = 0, best = 1;
            if (most >= 2 && at + 1 < bytes)
            {
                int from = pairs[(data[at] << 8) | data[at + 1]];
                if (from >= 0 && at - from <= NearOffset)
                {
                    foundLength[slot] = 2;
                    foundOffset[slot] = (ushort)(at - from);
                    count = 1;
                    best = 2;
                }
            }
            if (most >= 3 && at + 2 < bytes)
            {
                int steps = ChainSteps;
                for (int from = head[Hash(at)]; from >= 0 && at - from <= MaxOffset && steps-- > 0; from = chain[from & (WindowBytes - 1)])
                {
                    if (best < most && data[from + best] != data[at + best])
                        continue;
                    int same = Same(at, from, most);
                    if (same <= best || same < 3)
                        continue;
                    if (count == MatchesKept)
                        count--;
                    foundLength[slot + count] = (ushort)same;
                    foundOffset[slot + count] = (ushort)(at - from);
                    count++;
                    best = same;
                    if (same >= most)
                        break;
                }
            }
            found[slot / MatchesKept] = (byte)count;
            return best;
        }

        int MatchCost(int slot, int length) =>
            mainCost[Chars + (slot << 3) + Math.Min(length - MinMatch, PrimaryLengths)] +
            (length >= MinMatch + PrimaryLengths ? lengthCost[length - MinMatch - PrimaryLengths] : 0);

        for (int block = 0; block < bytes; block += blockMost)
        {
            int blockEnd = Math.Min(block + blockMost, bytes), frames = (blockEnd - block + FrameBytes - 1) / FrameBytes;
            for (int at = block; at < blockEnd;)
            {
                int frameEnd = Math.Min(blockEnd, block + ((at - block) / FrameBytes + 1) * FrameBytes);
                int longest = Find(at, (at - block) * MatchesKept, Math.Min(MaxMatch, frameEnd - at));
                Insert(at++);
                // A long match is taken whole: nothing is looked for inside it.
                if (longest >= GoodLength)
                    for (int end = at + longest - 1; at < end; at++)
                    {
                        found[at - block] = 0;
                        Insert(at);
                    }
            }

            int[] mainCounts = null, lengthCounts = null, alignedCounts = null;
            int tokens = 0, s0 = r0, s1 = r1, s2 = r2;
            // Twice: the second time with what the first made of the block as the costs.
            for (int pass = 0; pass < 2; pass++)
            {
                mainCounts = new int[MainSymbols];
                lengthCounts = new int[SecondaryLengths];
                alignedCounts = new int[AlignedSymbols];
                tokens = 0;
                (r0, r1, r2) = (s0, s1, s2);
                for (int frame = 0; frame < frames; frame++)
                {
                    int start = block + frame * FrameBytes, size = Math.Min(FrameBytes, blockEnd - start);
                    Array.Fill(cost, int.MaxValue, 0, size + 1);
                    cost[0] = 0;
                    (q0[0], q1[0], q2[0]) = (r0, r1, r2);

                    void Relax(int to, int bits, int length, int offset, int a0, int a1, int a2)
                    {
                        if (bits >= cost[to])
                            return;
                        cost[to] = bits;
                        stepLength[to] = (ushort)length;
                        stepOffset[to] = (ushort)offset;
                        (q0[to], q1[to], q2[to]) = (a0, a1, a2);
                    }

                    for (int i = 0; i < size;)
                    {
                        int at = start + i, bits = cost[i], a0 = q0[i], a1 = q1[i], a2 = q2[i], most = Math.Min(MaxMatch, size - i);
                        Relax(i + 1, bits + mainCost[data[at]], 1, 0, a0, a1, a2);
                        int count = found[at - block], slot = (at - block) * MatchesKept;
                        int longest = count > 0 ? foundLength[slot + count - 1] : 0;
                        int repeat0 = a0 <= at ? Same(at, at - a0, most) : 0, repeat1 = a1 <= at ? Same(at, at - a1, most) : 0,
                            repeat2 = a2 <= at ? Same(at, at - a2, most) : 0;
                        int repeated = Math.Max(repeat0, Math.Max(repeat1, repeat2));
                        if (Math.Max(longest, repeated) >= GoodLength)
                        {
                            // Long enough to take without weighing what's inside it: one of the last three offsets
                            // if it's as long.
                            if (repeated >= longest)
                            {
                                if (repeat0 == repeated)
                                    Relax(i + repeated, bits + MatchCost(0, repeated), repeated, a0, a0, a1, a2);
                                else if (repeat1 == repeated)
                                    Relax(i + repeated, bits + MatchCost(1, repeated), repeated, a1, a1, a0, a2);
                                else
                                    Relax(i + repeated, bits + MatchCost(2, repeated), repeated, a2, a2, a1, a0);
                                i += repeated;
                            }
                            else
                            {
                                int offset = foundOffset[slot + count - 1], position = Slot(offset + 2);
                                Relax(i + longest, bits + MatchCost(position, longest) + ExtraBits[position], longest, offset, offset, a0, a1);
                                i += longest;
                            }
                            // The way there may not be this one, but there is one: this.
                            continue;
                        }
                        for (int length = MinMatch; length <= repeat0; length++)
                            Relax(i + length, bits + MatchCost(0, length), length, a0, a0, a1, a2);
                        for (int length = MinMatch; length <= repeat1; length++)
                            Relax(i + length, bits + MatchCost(1, length), length, a1, a1, a0, a2);
                        for (int length = MinMatch; length <= repeat2; length++)
                            Relax(i + length, bits + MatchCost(2, length), length, a2, a2, a1, a0);
                        for (int m = 0, length = MinMatch; m < count; m++)
                        {
                            int offset = foundOffset[slot + m], position = Slot(offset + 2), extra = ExtraBits[position];
                            for (int last = Math.Min(foundLength[slot + m], most); length <= last; length++)
                                Relax(i + length, bits + MatchCost(position, length) + extra, length, offset, offset, a0, a1);
                        }
                        i++;
                    }

                    // The steps, back from the frame's end, then forward as tokens, with the last three offsets as
                    // the decoder will have them.
                    int steps = 0;
                    for (int i = size; i > 0; i -= stepLength[i])
                        path[steps++] = i;
                    for (int step = steps - 1; step >= 0; step--)
                    {
                        int to = path[step], length = stepLength[to], at = start + to - length;
                        if (length == 1)
                        {
                            tokenLength[tokens] = 0;
                            tokenValue[tokens++] = data[at];
                            mainCounts[data[at]]++;
                            continue;
                        }
                        int offset = stepOffset[to], formatted;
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
                        int position = Slot(formatted);
                        tokenLength[tokens] = (ushort)length;
                        tokenValue[tokens++] = (ushort)formatted;
                        mainCounts[Chars + (position << 3) + Math.Min(length - MinMatch, PrimaryLengths)]++;
                        if (length >= MinMatch + PrimaryLengths)
                            lengthCounts[length - MinMatch - PrimaryLengths]++;
                        if (ExtraBits[position] >= 3)
                            alignedCounts[(formatted - PositionBase[position]) & 7]++;
                    }
                    frameTokens[frame + 1] = tokens;
                }
                // The costs from this pass: a symbol it didn't use costs more than any it did.
                byte[] mainNow = CodeLengths(mainCounts, 16), lengthNow = CodeLengths(lengthCounts, 16);
                for (int i = 0; i < MainSymbols; i++)
                    mainCost[i] = mainNow[i] != 0 ? mainNow[i] : (byte)(i < Chars ? 13 : 15);
                for (int i = 0; i < SecondaryLengths; i++)
                    lengthCost[i] = lengthNow[i] != 0 ? lengthNow[i] : (byte)10;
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

            for (int frame = 0; frame < frames; frame++)
            {
                var bits = new BitWriter();
                if (frame == 0)
                {
                    if (block == 0)
                        bits.Write(0, 1); // no translation of x86 calls
                    bits.Write(useAligned ? Aligned : Verbatim, 3);
                    bits.Write((blockEnd - block) >> 8, 16);
                    bits.Write((blockEnd - block) & 0xFF, 8);
                    if (useAligned)
                        foreach (byte length in aligned)
                            bits.Write(length, 3);
                    WriteLengths(bits, main, mainBefore, 0, Chars);
                    WriteLengths(bits, main, mainBefore, Chars, MainSymbols);
                    WriteLengths(bits, lengths, lengthBefore, 0, SecondaryLengths);
                }
                for (int t = frameTokens[frame]; t < frameTokens[frame + 1]; t++)
                {
                    int length = tokenLength[t], value = tokenValue[t];
                    if (length == 0)
                    {
                        bits.Write(mainCodes[value], main[value]);
                        continue;
                    }
                    int slot = Slot(value), symbol = Chars + (slot << 3) + Math.Min(length - MinMatch, PrimaryLengths);
                    bits.Write(mainCodes[symbol], main[symbol]);
                    int extraLength = length - MinMatch - PrimaryLengths;
                    if (extraLength >= 0)
                        bits.Write(lengthCodes[extraLength], lengths[extraLength]);
                    int extra = ExtraBits[slot], low = value - PositionBase[slot];
                    if (useAligned && extra >= 3)
                    {
                        if (extra > 3)
                            bits.Write(low >> 3, extra - 3);
                        bits.Write(alignedCodes[low & 7], aligned[low & 7]);
                    }
                    else if (extra > 0)
                        bits.Write(low, extra);
                }
                chunks.Add(bits.End());
            }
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
