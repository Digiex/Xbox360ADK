// The characters a font file has, from its cmap table alone: a few reads and no parsing of the rest, so AppFonts knows
// which of its fonts can have a character without reading megabytes of those that can't.
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using Avalonia.Media;

namespace Adk360.Platform;

static class FontCoverage
{
    /// <summary>
    /// The ranges of characters the font in <paramref name="file"/> has, in order; null when it can't be told.
    /// </summary>
    public static List<UnicodeRangeSegment> Read(string file)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 4096);
        var head = new byte[12];
        stream.ReadExactly(head);
        int tables = U16(head, 4);
        var directory = new byte[tables * 16];
        stream.ReadExactly(directory);
        for (int i = 0; i < tables; i++)
        {
            int at = i * 16;
            if (directory[at] != 'c' || directory[at + 1] != 'm' || directory[at + 2] != 'a' || directory[at + 3] != 'p')
                continue;
            uint offset = U32(directory, at + 8), length = U32(directory, at + 12);
            if (length > stream.Length - offset)
                return null;
            var cmap = new byte[length];
            stream.Position = offset;
            stream.ReadExactly(cmap);
            return Parse(cmap);
        }
        return null;
    }

    static int U16(byte[] data, int at) => BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(at));
    static uint U32(byte[] data, int at) => BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(at));

    static List<UnicodeRangeSegment> Parse(byte[] cmap)
    {
        // The Unicode subtable: the whole of Unicode (format 12) before its first 65536 characters (format 4).
        int best = -1, bestFormat = 0;
        for (int i = 0; i < U16(cmap, 2); i++)
        {
            int platform = U16(cmap, 4 + i * 8), encoding = U16(cmap, 6 + i * 8), at = (int)U32(cmap, 8 + i * 8);
            if (platform != 0 && !(platform == 3 && encoding is 1 or 10))
                continue;
            int format = U16(cmap, at);
            if (format is 4 or 12 && format > bestFormat)
                (best, bestFormat) = (at, format);
        }
        if (best < 0)
            return null;
        var ranges = new List<UnicodeRangeSegment>();
        int from = -1, to = -2;
        void Add(int first, int last)
        {
            if (first == to + 1)
            {
                to = last;
                return;
            }
            if (from >= 0)
                ranges.Add(new UnicodeRangeSegment(from, to));
            (from, to) = (first, last);
        }
        if (bestFormat == 12)
        {
            uint groups = U32(cmap, best + 12);
            for (int i = 0; i < groups; i++)
            {
                int at = best + 16 + i * 12;
                Add((int)U32(cmap, at), (int)U32(cmap, at + 4));
            }
        }
        else
        {
            int bytes = U16(cmap, best + 6), ends = best + 14, starts = ends + bytes + 2, deltas = starts + bytes, offsets = deltas + bytes;
            for (int i = 0; i < bytes; i += 2)
            {
                int first = U16(cmap, starts + i), last = Math.Min(U16(cmap, ends + i), 0xFFFE);
                int delta = U16(cmap, deltas + i), offset = U16(cmap, offsets + i);
                for (int c = first; c <= last; c++)
                {
                    int glyph;
                    if (offset == 0)
                        glyph = c + delta & 0xFFFF;
                    else
                    {
                        int at = offsets + i + offset + (c - first) * 2;
                        glyph = at + 1 < cmap.Length ? U16(cmap, at) : 0;
                    }
                    if (glyph != 0)
                        Add(c, c);
                }
            }
        }
        if (from >= 0)
            ranges.Add(new UnicodeRangeSegment(from, to));
        return ranges;
    }
}
