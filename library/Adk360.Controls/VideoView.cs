// Shows a MediaPlayer's video (Adk360.Platform): each new frame copied, once a frame of the app's (XboxApp.Frame), into
// a bitmap the control draws at the video's shape, as large as its room allows, on black. Without a player, or before
// its first frame, it's black.
//
//     var video = new VideoView { Player = await MediaPlayer.OpenAsync("Assets/clip.mp4") };
//
// The frames come converted to BGRA by the player's video thread (libswscale), at the video's size; Skia scales them
// as it draws. The copy, on the UI thread, is a frame's bytes: 1.6 MB at 480p, 3.7 MB at 720p.
using System;
using Adk360.Platform;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Adk360.Controls
{
    public sealed class VideoView : Control
    {
        MediaPlayer player;
        WriteableBitmap bitmap;
        int shown;
        bool attached;

        // Frames copied into the bitmap, for a check or a counter.
        public int FramesCopied { get; private set; }

        public MediaPlayer Player
        {
            get => player;
            set
            {
                player = value;
                shown = 0;
                InvalidateVisual();
            }
        }

        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            if (!attached)
                XboxApp.Frame += Update;
            attached = true;
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnDetachedFromVisualTree(e);
            XboxApp.Frame -= Update;
            attached = false;
        }

        unsafe void Update()
        {
            MediaPlayer current = player;
            if (current == null)
                return;
            bool copied;
            try
            {
                copied = current.CopyFrame(shown, (pixels, width, height, pitch, number) =>
                {
                    if (bitmap == null || bitmap.PixelSize.Width != width || bitmap.PixelSize.Height != height)
                    {
                        bitmap?.Dispose();
                        bitmap = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
                    }
                    using (ILockedFramebuffer frame = bitmap.Lock())
                    {
                        int rowBytes = width * 4;
                        if (frame.RowBytes == pitch)
                            Buffer.MemoryCopy((void*)pixels, (void*)frame.Address, (long)pitch * height, (long)pitch * height);
                        else
                            for (int y = 0; y < height; y++)
                                Buffer.MemoryCopy((byte*)pixels + (long)y * pitch, (byte*)frame.Address + (long)y * frame.RowBytes, rowBytes, rowBytes);
                    }
                    shown = number;
                });
            }
            catch (ObjectDisposedException)
            {
                return;
            }
            if (copied)
            {
                FramesCopied++;
                InvalidateVisual();
            }
        }

        public override void Render(DrawingContext context)
        {
            var bounds = new Rect(Bounds.Size);
            context.FillRectangle(Brushes.Black, bounds);
            if (bitmap == null || player == null)
                return;
            Size size = bitmap.Size;
            double scale = Math.Min(bounds.Width / size.Width, bounds.Height / size.Height);
            var drawn = new Size(size.Width * scale, size.Height * scale);
            var at = new Point((bounds.Width - drawn.Width) / 2, (bounds.Height - drawn.Height) / 2);
            context.DrawImage(bitmap, new Rect(size), new Rect(at, drawn));
        }
    }
}
