// A PNG decoder for the splash screen (Program.WriteSplash), with no native code, so the build's tool runs as it is
// on Windows, Linux and macOS: every colour type and bit depth of the PNG specification, palettes and tRNS, and
// interlaced (Adam7) images. Ancillary chunks other than tRNS (gamma, colour profiles, text) are ignored.
using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;

static class Png
{
    static readonly byte[] Signature = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

    // The image as rows of RGBA bytes, 8 bits each, not premultiplied.
    public sealed class Image
    {
        public int Width, Height;
        public byte[] Rgba;
    }

    public static bool IsPng(string path)
    {
        using var stream = File.OpenRead(path);
        var head = new byte[8];
        return stream.Read(head, 0, 8) == 8 && head.AsSpan().SequenceEqual(Signature);
    }

    public static Image Decode(string path)
    {
        byte[] file = File.ReadAllBytes(path);
        if (file.Length < 8 || !file.AsSpan(0, 8).SequenceEqual(Signature))
            throw new InvalidDataException($"{path} isn't a PNG image");
        int width = 0, height = 0, depth = 0, colour = 0, interlace = 0;
        byte[] palette = null, transparency = null;
        var data = new MemoryStream();
        int at = 8;
        bool header = false, end = false;
        while (!end)
        {
            if (at + 12 > file.Length)
                throw new InvalidDataException($"{path} ends before its IEND chunk");
            int length = checked((int)BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(at)));
            string type = System.Text.Encoding.ASCII.GetString(file, at + 4, 4);
            if (at + 12 + length > file.Length)
                throw new InvalidDataException($"{path}: the {type} chunk runs past the end of the file");
            ReadOnlySpan<byte> chunk = file.AsSpan(at + 8, length);
            switch (type)
            {
                case "IHDR":
                    width = checked((int)BinaryPrimitives.ReadUInt32BigEndian(chunk));
                    height = checked((int)BinaryPrimitives.ReadUInt32BigEndian(chunk.Slice(4)));
                    depth = chunk[8];
                    colour = chunk[9];
                    if (chunk[10] != 0 || chunk[11] != 0)
                        throw new InvalidDataException($"{path}: unknown compression or filter method");
                    interlace = chunk[12];
                    header = true;
                    break;
                case "PLTE":
                    palette = chunk.ToArray();
                    break;
                case "tRNS":
                    transparency = chunk.ToArray();
                    break;
                case "IDAT":
                    data.Write(chunk);
                    break;
                case "IEND":
                    end = true;
                    break;
            }
            at += 12 + length;
        }
        if (!header || width <= 0 || height <= 0)
            throw new InvalidDataException($"{path} has no image header");
        int channels = colour switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, 6 => 4, _ => throw new InvalidDataException($"{path}: unknown colour type {colour}") };
        if (colour == 3 && palette == null)
            throw new InvalidDataException($"{path}: a palette image with no palette");

        data.Position = 0;
        using var inflated = new MemoryStream();
        using (var zlib = new ZLibStream(data, CompressionMode.Decompress))
            zlib.CopyTo(inflated);
        byte[] raw = inflated.ToArray();

        var image = new Image { Width = width, Height = height, Rgba = new byte[checked(width * height * 4)] };
        int bitsPerPixel = channels * depth;
        int bytesPerPixel = Math.Max(1, bitsPerPixel / 8);
        int offset = 0;
        // Adam7's passes: each a grid of every xStep-th pixel from xStart, every yStep-th row from yStart.
        (int XStart, int YStart, int XStep, int YStep)[] passes = interlace == 0
            ? new[] { (0, 0, 1, 1) }
            : new[] { (0, 0, 8, 8), (4, 0, 8, 8), (0, 4, 4, 8), (2, 0, 4, 4), (0, 2, 2, 4), (1, 0, 2, 2), (0, 1, 1, 2) };
        foreach (var pass in passes)
        {
            int passWidth = (width - pass.XStart + pass.XStep - 1) / pass.XStep;
            int passHeight = (height - pass.YStart + pass.YStep - 1) / pass.YStep;
            if (passWidth <= 0 || passHeight <= 0)
                continue;
            int stride = (passWidth * bitsPerPixel + 7) / 8;
            var previous = new byte[stride];
            var row = new byte[stride];
            for (int y = 0; y < passHeight; y++)
            {
                if (offset + 1 + stride > raw.Length)
                    throw new InvalidDataException($"{path}: the image data ends early");
                byte filter = raw[offset];
                Array.Copy(raw, offset + 1, row, 0, stride);
                offset += 1 + stride;
                Unfilter(filter, row, previous, bytesPerPixel, path);
                for (int x = 0; x < passWidth; x++)
                {
                    int target = ((pass.YStart + y * pass.YStep) * width + pass.XStart + x * pass.XStep) * 4;
                    Pixel(row, x, depth, colour, palette, transparency, image.Rgba, target);
                }
                (previous, row) = (row, previous);
            }
        }
        return image;
    }

    static void Unfilter(byte filter, byte[] row, byte[] previous, int bpp, string path)
    {
        switch (filter)
        {
            case 0:
                break;
            case 1:
                for (int i = bpp; i < row.Length; i++)
                    row[i] += row[i - bpp];
                break;
            case 2:
                for (int i = 0; i < row.Length; i++)
                    row[i] += previous[i];
                break;
            case 3:
                for (int i = 0; i < row.Length; i++)
                    row[i] += (byte)(((i >= bpp ? row[i - bpp] : 0) + previous[i]) / 2);
                break;
            case 4:
                for (int i = 0; i < row.Length; i++)
                {
                    int a = i >= bpp ? row[i - bpp] : 0, b = previous[i], c = i >= bpp ? previous[i - bpp] : 0;
                    int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
                    row[i] += (byte)(pa <= pb && pa <= pc ? a : pb <= pc ? b : c);
                }
                break;
            default:
                throw new InvalidDataException($"{path}: unknown row filter {filter}");
        }
    }

    // Sample n of a row, of depth bits: 1, 2, 4 and 8 bits as they are, 16 bits as the high byte's value (0-65535).
    static int Sample(byte[] row, int n, int depth) => depth switch
    {
        8 => row[n],
        16 => (row[n * 2] << 8) | row[n * 2 + 1],
        _ => (row[n * depth / 8] >> (8 - depth - n * depth % 8)) & ((1 << depth) - 1),
    };

    static byte To8(int value, int depth) => depth switch
    {
        8 => (byte)value,
        16 => (byte)(value >> 8),
        _ => (byte)(value * 255 / ((1 << depth) - 1)),
    };

    static void Pixel(byte[] row, int x, int depth, int colour, byte[] palette, byte[] transparency, byte[] rgba, int at)
    {
        byte r, g, b, a = 255;
        switch (colour)
        {
            case 0:
            {
                int v = Sample(row, x, depth);
                r = g = b = To8(v, depth);
                if (transparency != null && transparency.Length >= 2 && v == ((transparency[0] << 8) | transparency[1]))
                    a = 0;
                break;
            }
            case 2:
            {
                int vr = Sample(row, x * 3, depth), vg = Sample(row, x * 3 + 1, depth), vb = Sample(row, x * 3 + 2, depth);
                r = To8(vr, depth);
                g = To8(vg, depth);
                b = To8(vb, depth);
                if (transparency != null && transparency.Length >= 6 && vr == ((transparency[0] << 8) | transparency[1]) &&
                    vg == ((transparency[2] << 8) | transparency[3]) && vb == ((transparency[4] << 8) | transparency[5]))
                    a = 0;
                break;
            }
            case 3:
            {
                int index = Sample(row, x, depth);
                if (index * 3 + 2 >= palette.Length)
                    throw new InvalidDataException("a palette index past the palette's end");
                r = palette[index * 3];
                g = palette[index * 3 + 1];
                b = palette[index * 3 + 2];
                if (transparency != null && index < transparency.Length)
                    a = transparency[index];
                break;
            }
            case 4:
                r = g = b = To8(Sample(row, x * 2, depth), depth);
                a = To8(Sample(row, x * 2 + 1, depth), depth);
                break;
            default:
                r = To8(Sample(row, x * 4, depth), depth);
                g = To8(Sample(row, x * 4 + 1, depth), depth);
                b = To8(Sample(row, x * 4 + 2, depth), depth);
                a = To8(Sample(row, x * 4 + 3, depth), depth);
                break;
        }
        rgba[at] = r;
        rgba[at + 1] = g;
        rgba[at + 2] = b;
        rgba[at + 3] = a;
    }

    // The image scaled down by area: each target pixel the average of the source pixels it covers, weighted by how
    // much of each it covers, the colour weighted by alpha (so transparent pixels' colour doesn't bleed in).
    public static Image ScaleDown(Image source, int width, int height)
    {
        var target = new Image { Width = width, Height = height, Rgba = new byte[width * height * 4] };
        double sx = (double)source.Width / width, sy = (double)source.Height / height;
        for (int ty = 0; ty < height; ty++)
        {
            double y0 = ty * sy, y1 = y0 + sy;
            for (int tx = 0; tx < width; tx++)
            {
                double x0 = tx * sx, x1 = x0 + sx;
                double r = 0, g = 0, b = 0, a = 0, area = 0;
                for (int y = (int)y0; y < Math.Min(source.Height, (int)Math.Ceiling(y1)); y++)
                {
                    double wy = Math.Min(y + 1, y1) - Math.Max(y, y0);
                    for (int x = (int)x0; x < Math.Min(source.Width, (int)Math.Ceiling(x1)); x++)
                    {
                        double w = wy * (Math.Min(x + 1, x1) - Math.Max(x, x0));
                        int i = (y * source.Width + x) * 4;
                        double pa = source.Rgba[i + 3] * w;
                        r += source.Rgba[i] * pa;
                        g += source.Rgba[i + 1] * pa;
                        b += source.Rgba[i + 2] * pa;
                        a += pa;
                        area += w;
                    }
                }
                int o = (ty * width + tx) * 4;
                if (a > 0)
                {
                    target.Rgba[o] = (byte)Math.Round(r / a);
                    target.Rgba[o + 1] = (byte)Math.Round(g / a);
                    target.Rgba[o + 2] = (byte)Math.Round(b / a);
                }
                target.Rgba[o + 3] = (byte)Math.Round(a / area);
            }
        }
        return target;
    }
}
