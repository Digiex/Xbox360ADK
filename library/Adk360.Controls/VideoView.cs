// Shows a MediaPlayer's video (Adk360.Platform): each new frame copied, once a frame of the app's (XboxApp.Frame), and
// drawn at the video's pixel shape (square pixels: a sample aspect ratio isn't applied yet), as large as the control's
// room allows, on black. Without a player, or before its first frame, it's black. Without a size of its own it asks
// for the video's size, scaled to fit its room.
//
//     var video = new VideoView { Player = await MediaPlayer.OpenAsync("Assets/clip.mp4") };
//
// When the app draws on the GPU (XboxApp.Gpu), the player hands out its frames' Y, U and V planes as decoded
// (MediaPlayer.Output Planes), and the GPU converts them to RGB as it draws them: a shader of Skia's (SkSL) samples the
// three planes, uploaded as one-channel images, and applies the frame's matrix (BT.601 or BT.709) and range. The copy on
// the UI thread is then 1.5 bytes a pixel (0.6 MB at 480p, 1.4 MB at 720p, 3.1 MB at 1080p), and the player's thread
// converts nothing. Drawn without a GPU, the player converts each frame to BGRA (libswscale, on the CPU) and the view
// copies that, 4 bytes a pixel, into a bitmap Skia scales as it draws.
using System;
using System.Threading;
using Adk360.Platform;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;

namespace Adk360.Controls
{
    /// <summary>
    /// Shows a <see cref="MediaPlayer"/>'s video: each new frame, copied once a frame of the app's
    /// (<see cref="XboxApp.Frame"/>), drawn at the video's pixel shape (square pixels: a sample aspect ratio isn't
    /// applied yet), as large as the control's room allows, on black.
    /// Without a player, or before its first frame, it's black. Without a Width and Height of its own it asks for the
    /// player's video size (<see cref="MediaPlayer.Width"/> by <see cref="MediaPlayer.Height"/>), scaled to fit its
    /// room (<see cref="MeasureOverride"/>), so it shows in a StackPanel or an Auto row too; without a player, or for
    /// sound alone, it asks for nothing.
    /// <code>
    /// var video = new VideoView { Player = await MediaPlayer.OpenAsync("Assets/clip.mp4") };
    /// </code>
    /// When the app draws on the GPU (<see cref="XboxApp.Gpu"/>), the GPU converts the frames from YUV to RGB as it
    /// draws them; otherwise the player converts them on the CPU.
    /// </summary>
    public sealed class VideoView : Control
    {
        MediaPlayer player;
        WriteableBitmap bitmap;
        PlaneFrame planes;
        bool usePlanes;
        int shown;
        bool attached;

        /// <summary>
        /// The frames copied from the player so far, for a check or a counter.
        /// </summary>
        public int FramesCopied { get; private set; }

        /// <summary>
        /// Whether the frames come as Y, U and V planes and the GPU converts them, rather than BGRA converted by the
        /// player on the CPU.
        /// </summary>
        public bool ConvertsOnGpu => usePlanes;

        /// <summary>
        /// The player whose video it shows, or null for black. Setting it on an app that draws on the GPU sets the
        /// player's <see cref="MediaPlayer.Output"/> to <see cref="VideoOutput.Planes"/>. Setting it lays the view out
        /// again, for the new video's size. The view doesn't dispose the player.
        /// </summary>
        public MediaPlayer Player
        {
            get => player;
            set
            {
                player = value;
                shown = 0;
                usePlanes = false;
                ReleasePlanes();
                if (value != null && XboxApp.Gpu != null && PlanesDraw.Effect != null)
                {
                    try
                    {
                        value.Output = VideoOutput.Planes;
                        usePlanes = true;
                    }
                    catch (NotSupportedException e)
                    {
                        Console.WriteLine($"VideoView: {e.Message}; converting on the CPU");
                    }
                }
                InvalidateMeasure();
                InvalidateVisual();
            }
        }

        /// <summary>
        /// Asks for the player's video size, scaled uniformly to fit <paramref name="availableSize"/>: when either
        /// direction has no limit, such as down a StackPanel, no larger than the video; when both have one, as large
        /// as fits. Nothing without a player or video. A Width or Height set on the view still wins.
        /// </summary>
        protected override Size MeasureOverride(Size availableSize)
        {
            MediaPlayer current = player;
            if (current == null || current.Width <= 0 || current.Height <= 0)
                return default;
            double scale = Math.Min(availableSize.Width / current.Width, availableSize.Height / current.Height);
            if (double.IsInfinity(availableSize.Width) || double.IsInfinity(availableSize.Height))
                scale = Math.Min(1, scale);
            return new Size(current.Width * scale, current.Height * scale);
        }

        /// <inheritdoc/>
        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            if (!attached)
                XboxApp.Frame += Update;
            attached = true;
        }

        /// <inheritdoc/>
        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnDetachedFromVisualTree(e);
            XboxApp.Frame -= Update;
            attached = false;
            ReleasePlanes();
        }

        void ReleasePlanes()
        {
            planes?.Release();
            planes = null;
        }

        unsafe void Update()
        {
            MediaPlayer current = player;
            if (current == null)
                return;
            bool copied;
            try
            {
                copied = usePlanes ? current.CopyPlanes(shown, CopyPlanes) : current.CopyFrame(shown, CopyBgra);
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

        void CopyPlanes(VideoPlanes frame)
        {
            PlaneFrame next = PlaneFrame.Copy(frame);
            ReleasePlanes();
            planes = next;
            shown = frame.Number;
        }

        unsafe void CopyBgra(nint pixels, int width, int height, int pitch, int number)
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
        }

        /// <inheritdoc/>
        public override void Render(DrawingContext context)
        {
            var bounds = new Rect(Bounds.Size);
            context.FillRectangle(Brushes.Black, bounds);
            if (player == null)
                return;
            Size size = planes != null ? new Size(planes.Width, planes.Height) : bitmap?.Size ?? default;
            if (size.Width <= 0 || size.Height <= 0)
                return;
            double scale = Math.Min(bounds.Width / size.Width, bounds.Height / size.Height);
            var drawn = new Size(size.Width * scale, size.Height * scale);
            var at = new Point((bounds.Width - drawn.Width) / 2, (bounds.Height - drawn.Height) / 2);
            if (planes != null)
                context.Custom(new PlanesDraw(planes.AddRef(), new Rect(at, drawn)));
            else
                context.DrawImage(bitmap, new Rect(size), new Rect(at, drawn));
        }

        // A frame's planes as Skia images, shared by the view and the draw operations that show it (the compositor draws
        // them on its own thread, later): freed when the last lets go.
        sealed class PlaneFrame
        {
            public SKImage Y, U, V;
            public int Width, Height;
            /// <summary>
            /// The matrix's rows: R, G and B each from Y, U and V, plus an offset, in 0-1 units.
            /// </summary>
            public float[] R, G, B;
            /// <summary>
            /// The last texel centres the shader samples in Y and in U and V: their images may be wider (Padded).
            /// </summary>
            public float[] Edge;
            int refs = 1;

            public static PlaneFrame Copy(VideoPlanes p)
            {
                int cw = (p.Width + 1) / 2, ch = (p.Height + 1) / 2;
                var f = new PlaneFrame
                {
                    Width = p.Width,
                    Height = p.Height,
                    Y = Plane(p.Y, p.Width, p.Height, p.StrideY),
                    U = Plane(p.U, cw, ch, p.StrideU),
                    V = Plane(p.V, cw, ch, p.StrideV),
                    Edge = new[] { p.Width - 0.5f, p.Height - 0.5f, cw - 0.5f, ch - 0.5f },
                };
                // Y' = (Y - yo) ys and C' = (C - 128/255) cs, then R = Y' + 2(1 - kr) Cr', B = Y' + 2(1 - kb) Cb',
                // G = Y' - 2 kb (1 - kb) / kg Cb' - 2 kr (1 - kr) / kg Cr'.
                double kr = p.Matrix == 709 ? 0.2126 : 0.299, kb = p.Matrix == 709 ? 0.0722 : 0.114, kg = 1 - kr - kb;
                double ys = p.FullRange ? 1 : 255.0 / 219, yo = p.FullRange ? 0 : 16.0 / 255;
                double cs = p.FullRange ? 1 : 255.0 / 224, co = 128.0 / 255;
                float[] Row(double u, double v) =>
                    new[] { (float)ys, (float)(u * cs), (float)(v * cs), (float)-(ys * yo + (u + v) * cs * co) };
                f.R = Row(0, 2 * (1 - kr));
                f.G = Row(-2 * kb * (1 - kb) / kg, -2 * kr * (1 - kr) / kg);
                f.B = Row(2 * (1 - kb), 0);
                return f;
            }

            // A plane as an image whose rows are a whole number of words, taking the bytes past its width from the
            // frame's own row padding: vulkan4xenon's upload goes through xsdk, which tiles rows of whole words a run at
            // a time and any other row a texel at a time, 224 ms a frame for a 854x480 clip's planes on the console.
            static SKImage Plane(nint pixels, int width, int height, int stride)
            {
                int padded = (width + 3) & ~3;
                if (padded <= stride)
                    width = padded;
                return SKImage.FromPixelCopy(new SKImageInfo(width, height, SKColorType.Gray8, SKAlphaType.Opaque), pixels, stride);
            }

            public PlaneFrame AddRef()
            {
                Interlocked.Increment(ref refs);
                return this;
            }

            public void Release()
            {
                if (Interlocked.Decrement(ref refs) != 0)
                    return;
                Y?.Dispose();
                U?.Dispose();
                V?.Dispose();
            }
        }

        // Draws a PlaneFrame through the shader, on the compositor's Skia canvas.
        sealed class PlanesDraw : ICustomDrawOperation
        {
            const string Source = @"
uniform shader y;
uniform shader u;
uniform shader v;
uniform float4 rowR;
uniform float4 rowG;
uniform float4 rowB;
uniform float4 edge;
half4 main(float2 p) {
    float2 q = min(p * 0.5, edge.zw);
    float3 c = float3(y.eval(min(p, edge.xy)).r, u.eval(q).r, v.eval(q).r);
    return half4(half(dot(rowR.xyz, c) + rowR.w), half(dot(rowG.xyz, c) + rowG.w), half(dot(rowB.xyz, c) + rowB.w), 1);
}";

            static readonly Lazy<SKRuntimeEffect> effect = new(() =>
            {
                SKRuntimeEffect e = SKRuntimeEffect.CreateShader(Source, out string errors);
                if (e == null)
                    Console.WriteLine($"VideoView: the planes' shader didn't compile: {errors}");
                return e;
            });

            /// <summary>
            /// The shader, or null if Skia couldn't compile it (the view then converts on the CPU).
            /// </summary>
            public static SKRuntimeEffect Effect => effect.Value;

            static readonly SKSamplingOptions Linear = new(SKFilterMode.Linear);

            readonly PlaneFrame frame;

            public PlanesDraw(PlaneFrame frame, Rect bounds)
            {
                this.frame = frame;
                Bounds = bounds;
            }

            public Rect Bounds { get; }

            public bool HitTest(Point p) => false;

            public bool Equals(ICustomDrawOperation other) => ReferenceEquals(this, other);

            public void Render(ImmediateDrawingContext context)
            {
                var feature = context.TryGetFeature(typeof(ISkiaSharpApiLeaseFeature)) as ISkiaSharpApiLeaseFeature;
                if (feature == null)
                    return;
                using ISkiaSharpApiLease lease = feature.Lease();
                SKCanvas canvas = lease.SkCanvas;
                using SKShader ys = frame.Y.ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp, Linear);
                using SKShader us = frame.U.ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp, Linear);
                using SKShader vs = frame.V.ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp, Linear);
                var uniforms = new SKRuntimeEffectUniforms(Effect)
                {
                    ["rowR"] = frame.R,
                    ["rowG"] = frame.G,
                    ["rowB"] = frame.B,
                    ["edge"] = frame.Edge,
                };
                var children = new SKRuntimeEffectChildren(Effect)
                {
                    ["y"] = ys,
                    ["u"] = us,
                    ["v"] = vs,
                };
                using SKShader shader = Effect.ToShader(uniforms, children);
                using var paint = new SKPaint { Shader = shader };
                int save = canvas.Save();
                canvas.Translate((float)Bounds.X, (float)Bounds.Y);
                canvas.Scale((float)(Bounds.Width / frame.Width), (float)(Bounds.Height / frame.Height));
                canvas.DrawRect(0, 0, frame.Width, frame.Height, paint);
                canvas.RestoreToCount(save);
            }

            public void Dispose() => frame.Release();
        }
    }
}
