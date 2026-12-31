// Shows a MediaPlayer's video (Adk360.Platform): each new frame copied, once a frame of the app's (XboxApp.Frame), and
// drawn at the shape the video is meant to have (MediaPlayer.AspectRatio), as large as the control's room allows, on
// black. Without a player, or before its first frame, it's black. Without a size of its own it asks for the video's size,
// scaled to fit its room. The player's subtitles (MediaPlayer.SubtitleTrack) are drawn over the picture.
//
//     var video = new VideoView { Player = await MediaPlayer.OpenAsync("Assets/clip.mp4") };
//
// When the app draws on the GPU (XboxApp.Gpu), the player hands out its frames' Y, U and V planes as decoded
// (MediaPlayer.Output Planes), and the GPU converts them to RGB as it draws them: a shader of Skia's (SkSL) samples the
// three planes, uploaded as one-channel images, and applies the frame's matrix (BT.601 or BT.709) and range. The copy on
// the UI thread is then 1.5 bytes a pixel (0.6 MB at 480p, 1.4 MB at 720p, 3.1 MB at 1080p), and the player's thread
// converts nothing. A frame the GPU decoded (MediaOptions.GpuDecoding) isn't copied at all: the shader samples it where the
// decoder left it (MediaPlayer.TakeGpuFrame). Drawn without a GPU, the player converts each frame to BGRA (libswscale, on the CPU) and the view
// copies that, 4 bytes a pixel, into a bitmap Skia scales as it draws.
//
// A subtitle is made into a bitmap when it changes, or the view's size does, and only that is drawn with each frame.
using System;
using System.Globalization;
using System.Threading;
using Adk360.Platform;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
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
    /// (<see cref="XboxApp.Frame"/>), drawn at the shape it's meant to have (<see cref="MediaPlayer.AspectRatio"/>), as
    /// large as the control's room allows, on black.
    /// Without a player, or before its first frame, it's black. Without a Width and Height of its own it asks for the
    /// player's video size (<see cref="MediaPlayer.Height"/>, and the width that goes with it), scaled to fit its
    /// room (<see cref="MeasureOverride"/>), so it shows in a StackPanel or an Auto row too; without a player, or for
    /// sound alone, it asks for nothing.
    /// It draws the player's subtitles (<see cref="MediaPlayer.SubtitleTrack"/>) over the picture, at the bottom: text
    /// in the view's font (<c>TextElement.FontFamily</c>, which it inherits), white with a black outline, and pictures
    /// where the disc or broadcast has them. <see cref="SubtitleBottomMargin"/> keeps them above an app's controls.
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
        double aspect;

        // The subtitle drawn, and what its bitmap was made for.
        Bitmap subtitleBitmap;
        Rect subtitleBounds;
        (MediaSubtitle, Size, double, double, double, double, FontFamily) subtitleMade;

        // The edge of the picture a TV may hide, of each side: the subtitles stay within it.
        const double SafeArea = 0.05;
        // The text's height when SubtitleFontSize doesn't say, of the view's: 37 in a whole 720-line screen.
        const double SubtitleHeight = 0.052;

        /// <summary>Defines <see cref="SubtitleBottomMargin"/>.</summary>
        public static readonly StyledProperty<double> SubtitleBottomMarginProperty =
            AvaloniaProperty.Register<VideoView, double>(nameof(SubtitleBottomMargin));
        /// <summary>Defines <see cref="SubtitleFontSize"/>.</summary>
        public static readonly StyledProperty<double> SubtitleFontSizeProperty =
            AvaloniaProperty.Register<VideoView, double>(nameof(SubtitleFontSize));

        /// <summary>
        /// The room kept free of subtitles at the view's bottom, for controls shown over it: set it to their height while
        /// they show, and back to 0 after. The subtitles keep clear of the edge a TV may hide anyway, 5% of the view's
        /// height.
        /// </summary>
        public double SubtitleBottomMargin
        {
            get => GetValue(SubtitleBottomMarginProperty);
            set => SetValue(SubtitleBottomMarginProperty, value);
        }

        /// <summary>
        /// The size of the subtitles' text, or 0, the default, for one that goes with the view's height: 37 on a whole
        /// screen. Subtitles that are pictures have their own.
        /// </summary>
        public double SubtitleFontSize
        {
            get => GetValue(SubtitleFontSizeProperty);
            set => SetValue(SubtitleFontSizeProperty, value);
        }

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
                aspect = value?.AspectRatio ?? 0;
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
            if (current == null || aspect <= 0 || current.Height <= 0)
                return default;
            double height = current.Height, width = height * aspect;
            double scale = Math.Min(availableSize.Width / width, availableSize.Height / height);
            if (double.IsInfinity(availableSize.Width) || double.IsInfinity(availableSize.Height))
                scale = Math.Min(1, scale);
            return new Size(width * scale, height * scale);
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
            ReleaseSubtitle();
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
                copied = !usePlanes ? current.CopyFrame(shown, CopyBgra) :
                    current.TakeGpuFrame(shown, out GpuVideoFrame taken) ? TakePlanes(taken) : current.CopyPlanes(shown, CopyPlanes);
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
            double shape = current.AspectRatio;
            if (shape != aspect && shape > 0)
            {
                aspect = shape;
                InvalidateMeasure();
                InvalidateVisual();
            }
            UpdateSubtitle(current);
        }

        // Makes the subtitle's bitmap, when something it depends on has changed.
        void UpdateSubtitle(MediaPlayer current)
        {
            MediaSubtitle subtitle = current.Subtitle;
            if (subtitle == null)
            {
                if (subtitleMade.Item1 != null)
                {
                    ReleaseSubtitle();
                    InvalidateVisual();
                }
                return;
            }
            var made = (subtitle, Bounds.Size, aspect, SubtitleBottomMargin, SubtitleFontSize,
                TopLevel.GetTopLevel(this)?.RenderScaling ?? 1, TextElement.GetFontFamily(this));
            if (made.Equals(subtitleMade))
                return;
            ReleaseSubtitle();
            subtitleMade = made;
            InvalidateVisual();
            if (Bounds.Width < 1 || Bounds.Height < 1)
                return;
            if (subtitle.IsPicture)
                MakeSubtitlePicture(current, subtitle);
            else if (subtitle.Text.Length > 0)
                MakeSubtitleText(subtitle, made.Item6, made.Item7);
        }

        void ReleaseSubtitle()
        {
            subtitleBitmap?.Dispose();
            subtitleBitmap = null;
            subtitleMade = default;
        }

        // The text in the middle, at the bottom: white, over black copies of itself moved outwards every way, which make
        // its outline.
        void MakeSubtitleText(MediaSubtitle subtitle, double scaling, FontFamily family)
        {
            double size = SubtitleFontSize > 0 ? SubtitleFontSize : Math.Max(12, Bounds.Height * SubtitleHeight);
            double outline = Math.Max(1, size * 0.07), slant = outline * 0.7;
            double edge = Bounds.Width * SafeArea;
            double room = Math.Max(1, Bounds.Width - 2 * (edge + outline));
            FormattedText Text(IBrush brush)
            {
                var text = new FormattedText(subtitle.Text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                    new Typeface(family), size, brush) { MaxTextWidth = room, TextAlignment = TextAlignment.Center };
                foreach ((int start, int length) in subtitle.Italics)
                    text.SetFontStyle(FontStyle.Italic, start, length);
                return text;
            }
            FormattedText black = Text(Brushes.Black), white = Text(Brushes.White);
            // Only as wide as the text: a bitmap of the whole width would be drawn with every frame.
            double width = Math.Min(room, Math.Ceiling(white.Width) + size);
            black.MaxTextWidth = white.MaxTextWidth = width;
            var area = new Size(width + 2 * outline, Math.Ceiling(white.Height) + 2 * outline);
            var pixels = new PixelSize((int)Math.Ceiling(area.Width * scaling), (int)Math.Ceiling(area.Height * scaling));
            using (var drawn = new RenderTargetBitmap(pixels, new Vector(96 * scaling, 96 * scaling)))
            {
                using (DrawingContext context = drawn.CreateDrawingContext())
                {
                    foreach ((double x, double y) in new[] { (-outline, 0), (outline, 0), (0, -outline), (0, outline),
                        (-slant, -slant), (slant, -slant), (-slant, slant), (slant, slant) })
                        context.DrawText(black, new Point(outline + x, outline + y));
                    context.DrawText(white, new Point(outline, outline));
                }
                subtitleBitmap = Frozen(drawn);
            }
            double bottom = Bounds.Height - Math.Max(SubtitleBottomMargin, Bounds.Height * SafeArea);
            subtitleBounds = new Rect(new Point((Bounds.Width - area.Width) / 2, Math.Max(0, bottom - area.Height)), area);
        }

        // A render target's pixels as a bitmap that doesn't change, which Skia uploads to the GPU once.
        static unsafe Bitmap Frozen(RenderTargetBitmap drawn)
        {
            PixelSize size = drawn.PixelSize;
            int stride = size.Width * 4;
            byte[] pixels = new byte[stride * size.Height];
            fixed (byte* at = pixels)
            {
                drawn.CopyPixels(new PixelRect(size), (nint)at, pixels.Length, stride);
                return new Bitmap(drawn.Format ?? PixelFormat.Bgra8888, drawn.AlphaFormat ?? AlphaFormat.Premul, (nint)at,
                    size, drawn.Dpi, stride);
            }
        }

        // A picture subtitle goes where it is on its canvas, which lies over the video: a DVD's has the video's own pixels,
        // whatever their shape, while a Blu-ray's has square ones and is the whole screen, of which the video may be a part,
        // its black bars cut off.
        unsafe void MakeSubtitlePicture(MediaPlayer current, MediaSubtitle subtitle)
        {
            byte[] pixels = new byte[subtitle.Width * subtitle.Height * 4];
            fixed (byte* at = pixels)
            {
                if (!current.CopySubtitle(subtitle, (nint)at, subtitle.Width * 4))
                    return;
                subtitleBitmap = new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Premul, (nint)at,
                    new PixelSize(subtitle.Width, subtitle.Height), new Vector(96, 96), subtitle.Width * 4);
            }
            Rect video = VideoBounds(aspect > 0 ? aspect : Bounds.Width / Bounds.Height);
            double scaleX = video.Width / subtitle.CanvasWidth, scaleY = video.Height / subtitle.CanvasHeight;
            if (subtitle.CanvasWidth > 720)
                scaleX = scaleY = Math.Max(scaleX, scaleY);
            double x = video.Center.X + (subtitle.X - subtitle.CanvasWidth / 2.0) * scaleX;
            double y = video.Center.Y + (subtitle.Y - subtitle.CanvasHeight / 2.0) * scaleY;
            double width = subtitle.Width * scaleX, height = subtitle.Height * scaleY;
            // Above the controls, and within the view.
            y = Math.Max(0, Math.Min(y, Bounds.Height - SubtitleBottomMargin - height));
            subtitleBounds = new Rect(x, y, width, height);
        }

        // Where the video goes in the view: as large as fits, in the middle.
        Rect VideoBounds(double shape)
        {
            double height = Math.Min(Bounds.Height, Bounds.Width / shape), width = height * shape;
            return new Rect((Bounds.Width - width) / 2, (Bounds.Height - height) / 2, width, height);
        }

        void CopyPlanes(VideoPlanes frame) => ShowPlanes(PlaneFrame.Copy(frame), frame.Number);

        bool TakePlanes(GpuVideoFrame frame)
        {
            if (frame != null)
                ShowPlanes(PlaneFrame.Take(frame), frame.Number);
            return frame != null;
        }

        void ShowPlanes(PlaneFrame next, int number)
        {
            ReleasePlanes();
            planes = next;
            shown = number;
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
            Rect drawn = VideoBounds(aspect > 0 ? aspect : size.Width / size.Height);
            if (planes != null)
                context.Custom(new PlanesDraw(planes.AddRef(), drawn));
            else
                context.DrawImage(bitmap, new Rect(size), drawn);
            if (subtitleBitmap != null)
                // The source is in the bitmap's pixels, not its size by its DPI: at 1080p, where the text's bitmap is made at
                // 1.5 times the layout's scale, its size showed the top left two thirds, half as large again.
                context.DrawImage(subtitleBitmap, new Rect(0, 0, subtitleBitmap.PixelSize.Width, subtitleBitmap.PixelSize.Height), subtitleBounds);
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
            /// <summary>
            /// Where the picture begins in Y, across and down, and in U and V: past a decoded frame's borders.
            /// </summary>
            public float[] Origin = new float[4];
            // A frame the GPU decoded, and its images' handles once they're made, as it's first drawn (Wrap).
            GpuVideoFrame frame;
            nint planeY, planeU, planeV;
            int refs = 1;

            public static PlaneFrame Take(GpuVideoFrame p)
            {
                float luma = p.LumaBorder, chroma = p.ChromaBorder;
                int cw = (p.Width + 1) / 2, ch = (p.Height + 1) / 2;
                var f = new PlaneFrame
                {
                    frame = p,
                    Width = p.Width,
                    Height = p.Height,
                    Origin = new[] { luma, luma, chroma, chroma },
                    Edge = new[] { luma + p.Width - 0.5f, luma + p.Height - 0.5f, chroma + cw - 0.5f, chroma + ch - 0.5f },
                };
                f.SetMatrix(p.Matrix, p.FullRange);
                return f;
            }

            // On the render thread: the images, if they can be made.
            public bool Wrap()
            {
                if (Y != null)
                    return true;
                if (frame == null || XboxApp.Gpu is not XsdkGpu gpu)
                    return false;
                Y = gpu.WrapPlane(frame.Y, frame.LumaSize.Width, frame.LumaSize.Height, out planeY);
                U = gpu.WrapPlane(frame.U, frame.ChromaSize.Width, frame.ChromaSize.Height, out planeU);
                V = gpu.WrapPlane(frame.V, frame.ChromaSize.Width, frame.ChromaSize.Height, out planeV);
                if (Y != null && U != null && V != null)
                    return true;
                Drop();
                return false;
            }

            void Drop()
            {
                foreach ((SKImage image, nint handle) in new[] { (Y, planeY), (U, planeU), (V, planeV) })
                    if (image != null)
                        XboxApp.Gpu.DropPlane(image, handle);
                Y = U = V = null;
            }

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
                f.SetMatrix(p.Matrix, p.FullRange);
                return f;
            }

            void SetMatrix(int matrix, bool fullRange)
            {
                // Y' = (Y - yo) ys and C' = (C - 128/255) cs, then R = Y' + 2(1 - kr) Cr', B = Y' + 2(1 - kb) Cb',
                // G = Y' - 2 kb (1 - kb) / kg Cb' - 2 kr (1 - kr) / kg Cr'.
                double kr = matrix == 709 ? 0.2126 : 0.299, kb = matrix == 709 ? 0.0722 : 0.114, kg = 1 - kr - kb;
                double ys = fullRange ? 1 : 255.0 / 219, yo = fullRange ? 0 : 16.0 / 255;
                double cs = fullRange ? 1 : 255.0 / 224, co = 128.0 / 255;
                float[] Row(double u, double v) =>
                    new[] { (float)ys, (float)(u * cs), (float)(v * cs), (float)-(ys * yo + (u + v) * cs * co) };
                R = Row(0, 2 * (1 - kr));
                G = Row(-2 * kb * (1 - kb) / kg, -2 * kr * (1 - kr) / kg);
                B = Row(2 * (1 - kb), 0);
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
                if (frame != null)
                {
                    Drop();
                    frame.Dispose();
                    return;
                }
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
uniform float4 origin;
half4 main(float2 p) {
    float2 q = min(p * 0.5 + origin.zw, edge.zw);
    float3 c = float3(y.eval(min(p + origin.xy, edge.xy)).r, u.eval(q).r, v.eval(q).r);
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
                if (!frame.Wrap())
                    return;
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
                    ["origin"] = frame.Origin,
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
