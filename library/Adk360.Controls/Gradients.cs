// Gradients as bitmaps. Avalonia's Skia backend makes a gradient shader each time it draws a gradient brush, every
// frame the brush is redrawn: on the console that was a tenth of Silverdash's render thread while its shelves scrolled
// (docs/console-runs.md, "Gradients drawn as bitmaps"). A vertical gradient is the same in every column, so it is made
// once here as a bitmap a pixel wide, cached by its colours, and drawn stretched: a bitmap draw needs no new shader.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Adk360.Controls
{
    public static class Gradients
    {
        // Rows in a gradient's bitmap; drawn stretched and filtered, they blend into a smooth ramp.
        const int Rows = 128;

        static readonly Dictionary<(Color, Color, double), Bitmap> made = new();

        // A bitmap a pixel wide going from top to bottom, top to bottom at bottomOffset (0 to 1) of its height and
        // bottom past it, as a LinearGradientBrush from (0, 0) to (0, 1) with stops (top, 0) and (bottom, bottomOffset).
        public static Bitmap Vertical(Color top, Color bottom, double bottomOffset = 1)
        {
            var key = (top, bottom, bottomOffset);
            if (made.TryGetValue(key, out Bitmap bitmap))
                return bitmap;
            var writeable = new WriteableBitmap(new PixelSize(1, Rows), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
            using (ILockedFramebuffer frame = writeable.Lock())
            {
                for (int y = 0; y < Rows; y++)
                {
                    double at = (y + 0.5) / Rows;
                    double t = bottomOffset <= 0 ? 1 : Math.Min(1, at / bottomOffset);
                    Color c = Mix(top, bottom, t);
                    int a = c.A;
                    // Premultiplied, and byte by byte in Bgra8888's order: an int would go in big-endian on the console.
                    nint row = frame.Address + y * frame.RowBytes;
                    Marshal.WriteByte(row, 0, (byte)(c.B * a / 255));
                    Marshal.WriteByte(row, 1, (byte)(c.G * a / 255));
                    Marshal.WriteByte(row, 2, (byte)(c.R * a / 255));
                    Marshal.WriteByte(row, 3, (byte)a);
                }
            }
            made[key] = writeable;
            return writeable;
        }

        // A GradientFill of Vertical(top, bottom, bottomOffset): a background to put first in a panel, in place of a
        // LinearGradientBrush Background.
        public static GradientFill VerticalFill(Color top, Color bottom, double bottomOffset = 1) =>
            new() { Bitmap = Vertical(top, bottom, bottomOffset) };

        static Color Mix(Color a, Color b, double t) => Color.FromArgb(
            (byte)Math.Round(a.A + (b.A - a.A) * t),
            (byte)Math.Round(a.R + (b.R - a.R) * t),
            (byte)Math.Round(a.G + (b.G - a.G) * t),
            (byte)Math.Round(a.B + (b.B - a.B) * t));
    }

    // A gradient's bitmap (Gradients.Vertical) drawn over the control's bounds, filtered. It asks for no size, so it
    // fills its panel without sizing it, as a Background would.
    public sealed class GradientFill : Control
    {
        Bitmap bitmap;

        public GradientFill()
        {
            IsHitTestVisible = false;
            RenderOptions.SetBitmapInterpolationMode(this, Avalonia.Media.Imaging.BitmapInterpolationMode.LowQuality);
        }

        public Bitmap Bitmap
        {
            get => bitmap;
            set
            {
                if (bitmap == value)
                    return;
                bitmap = value;
                InvalidateVisual();
            }
        }

        protected override Size MeasureOverride(Size availableSize) => default;

        public override void Render(DrawingContext context)
        {
            if (bitmap != null && Bounds.Width > 0 && Bounds.Height > 0)
                context.DrawImage(bitmap, new Rect(0, 0, bitmap.PixelSize.Width, bitmap.PixelSize.Height), new Rect(Bounds.Size));
        }
    }
}
