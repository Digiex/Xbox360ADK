// The app's splash screen: the host puts the package's splash.raw (SplashScreenImage.png beside the project), or
// vulkan4xenon's logo without one, up as the app starts, and the app's first frame takes it down. By default that
// first frame comes as soon as XboxApp.Run has the window. An app with more to load holds the splash instead, as
// HelloApp and HelloXaml keep theirs up until their view is ready:
//
//     SplashScreen.Hold();                        // before XboxApp.Run
//     ...
//     SplashScreen.Dismiss();                     // once the first screen has what it shows
//
// Hold() gives up after 60 s, in case Dismiss never comes (Hold(0) holds it until Dismiss), or
// SplashScreen.Hold(LoadAsync()) dismisses it when a task ends. While the splash is held, Run keeps running the
// dispatcher's jobs (input, layout, the app's own work, timers) once a vblank, but renders and presents nothing, so
// the console keeps showing the splash and the GPU draws nothing. The first frame after Dismiss replaces the splash.
// The exception is while XAM may be showing a toast ("Player1 signed in", Guide.KeepsPresenting), which moves only as
// frames are presented: then the frames show the splash's image alone, the app's content hidden under it.
//
// The splash then fades out over FadeOutMs (0: it goes at once). The app draws the same image itself (the package's
// splash.raw, centred on black as the host shows it) over its content, so its first frame looks just as the
// console's splash did, and fades that layer out on the GPU, the app showing through.
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;

namespace Adk360.Platform;

/// <summary>
/// The app's splash screen: the host shows the package's splash image (SplashScreenImage.png beside the project) as the
/// app starts, and by default the app's first frame takes it down. An app with more to load holds the splash until it's
/// ready.
/// </summary>
/// <remarks>
/// While the splash is held, <see cref="XboxApp.Run{TApp}"/> keeps running the dispatcher's jobs (input, layout, the
/// app's own work, timers) once a vblank, but presents nothing, so the console keeps showing the splash. Once the app's
/// frames show, the splash fades out over <see cref="FadeOutMs"/>.
/// </remarks>
/// <example>
/// <code>
/// SplashScreen.Hold();       // before XboxApp.Run; gives up after 60 s
/// ...
/// SplashScreen.Dismiss();    // once the first screen has what it shows
/// </code>
/// or <c>SplashScreen.Hold(LoadAsync())</c> to dismiss it when a task ends.
/// </example>
public static class SplashScreen
{
    static volatile bool held;
    static double heldUntil;
    static Border overlay;
    static Bitmap overlayImage;
    // On a PC (XboxApp.RunDesktop): the image's file, in place of the package's splash.raw.
    internal static string DesktopImage { get; set; }
    // The app's content, hidden under the splash in frames rendered while it's held; the frames presented by then.
    static Control appContent;
    static int presentedAtDismiss;

    /// <summary>
    /// How long the splash takes to fade out once the app's frames show, in milliseconds (400 by default); 0 takes it
    /// down at once. Set it before <see cref="XboxApp.Run{TApp}"/>.
    /// </summary>
    public static double FadeOutMs = 400;

    // The package's splash.raw, as the host reads it.
    const string RawPath = "/game:/splash.raw";

    /// <summary>
    /// Whether the splash is being held: the app renders nothing until <see cref="Dismiss"/>.
    /// </summary>
    public static bool IsHeld => held;

    /// <summary>
    /// Raised on the UI thread when a held splash is dismissed, just before the app's first frame is rendered.
    /// </summary>
    public static event Action Dismissed;

    /// <summary>
    /// Keeps the splash up past the app's first frame, until <see cref="Dismiss"/>. Call it before
    /// <see cref="XboxApp.Run{TApp}"/>: once the app shows frames, the splash is gone.
    /// </summary>
    /// <param name="maxSeconds">Dismisses the splash that many seconds after Run started, in case the app never does
    /// (60 by default), with a line in the log; 0 or <see cref="double.PositiveInfinity"/> holds it until Dismiss.</param>
    /// <exception cref="InvalidOperationException">Run has already made the window.</exception>
    public static void Hold(double maxSeconds = 60)
    {
        if (XboxApp.Window != null)
            throw new InvalidOperationException("SplashScreen.Hold comes before XboxApp.Run: the splash is gone once the app shows a frame.");
        heldUntil = maxSeconds > 0 ? maxSeconds * 1000 : double.PositiveInfinity;
        held = true;
        // The image the splash fades out from is read meanwhile, off the UI thread (Wrap takes it): 3.7 MB for a
        // 1280x720 one, 30 ms of the start when Wrap read it.
        rawRead ??= Task.Run(ReadRaw);
    }

    /// <summary>
    /// Holds the splash until <paramref name="loading"/> ends, then dismisses it, whether the task succeeded or not (the
    /// app shows its error). Call it before <see cref="XboxApp.Run{TApp}"/>.
    /// </summary>
    /// <param name="loading">The app's loading.</param>
    /// <param name="maxSeconds">Above 0, dismisses the splash that many seconds after Run started even if the task
    /// hasn't ended; 0, the default, waits for the task.</param>
    /// <exception cref="InvalidOperationException">Run has already made the window.</exception>
    public static void Hold(Task loading, double maxSeconds = 0)
    {
        Hold(maxSeconds);
        loading.ContinueWith(_ => Dismiss(), TaskScheduler.Default);
    }

    /// <summary>
    /// Lets the app's frames show: the next one replaces the splash. It can be called from any thread; calling it again
    /// does nothing.
    /// </summary>
    public static void Dismiss() => held = false;

    // XboxApp.Run's check, once a frame: whether to render. Raises Dismissed the first frame after Dismiss.
    internal static bool Rendering(double now)
    {
        if (held && now >= heldUntil)
        {
            Console.WriteLine($"SplashScreen: dismissed after {now / 1000:0.0} s, the most Hold allowed");
            held = false;
        }
        if (held)
            return false;
        if (!double.IsNaN(heldUntil))
        {
            bool wasHeld = heldUntil != 0;
            heldUntil = double.NaN;
            if (appContent != null)
                appContent.Opacity = 1;
            presentedAtDismiss = XboxApp.Presented;
            if (wasHeld)
            {
                Console.WriteLine($"SplashScreen: dismissed at {now / 1000:0.0} s");
                XboxApp.TraceMark("splash: the app's frames let through");
                Dispatcher.UIThread.VerifyAccess();
                Dismissed?.Invoke();
            }
        }
        // The fade starts once the first frame, the splash's image over the app, is on screen: that frame takes a few
        // hundred milliseconds (first draws), and a fade begun with it would be over before the next one showed.
        if (overlay != null && XboxApp.Presented > presentedAtDismiss)
            FadeOut(now);
        return true;
    }

    // While the splash is held: makes the frames show the splash alone, the app's content hidden under it, and says
    // whether there's a splash image to show so (XboxApp renders such frames while XAM may be showing a toast, which
    // moves only as frames are presented). Without one the host's logo stays, and nothing renders.
    internal static bool ShowAloneWhileHeld()
    {
        if (overlay == null || appContent == null)
            return false;
        appContent.Opacity = 0;
        return true;
    }

    // XboxApp.Run's window content: the app's, under the splash's image while it fades out.
    // hidden: the app's own content within it, hidden in frames rendered while the splash is held.
    internal static Control Wrap(Control content, Control hidden)
    {
        if (FadeOutMs <= 0 || !((XboxApp.IsDesktop ? LoadFile() : LoadRaw()) is Bitmap image))
        {
            // Hold's read is not used: with no fade there is no image to draw, and on a PC it's a file's.
            ReleaseRaw();
            return content;
        }
        appContent = hidden;
        var size = image.PixelSize;
        overlayImage = image;
        overlay = new Border
        {
            Background = Brushes.Black,
            IsHitTestVisible = false,
            // Where the host put it: whole pixels, as (screen - image) / 2 rounds down.
            Child = new Image
            {
                Source = image,
                Stretch = Stretch.None,
                Width = size.Width,
                Height = size.Height,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness((XboxApp.Width - size.Width) / 2, (XboxApp.Height - size.Height) / 2, 0, 0),
            },
        };
        return new Panel { Children = { content, overlay } };
    }

    // Fades the layer out; it goes once the fade is done.
    static void FadeOut(double now)
    {
        if (overlay is not Border faded)
            return;
        overlay = null;
        Console.WriteLine($"SplashScreen: fading out at {now / 1000:0.0} s over {FadeOutMs} ms");
        XboxApp.TraceMark("splash: the app's first frame is on screen, fading out");
        faded.Transitions = new Transitions
        {
            new DoubleTransition { Property = Visual.OpacityProperty, Duration = TimeSpan.FromMilliseconds(FadeOutMs) },
        };
        faded.Opacity = 0;
        int presented = XboxApp.Presented;
        void Done()
        {
            // The Guide stopped the fade (XboxApp.PausesForGuide): looked at again later.
            if (faded.Opacity > 0)
            {
                DispatcherTimer.RunOnce(Done, TimeSpan.FromMilliseconds(FadeOutMs));
                return;
            }
            Console.WriteLine($"SplashScreen: faded out, {XboxApp.Presented - presented} frames shown");
            XboxApp.TraceMark("splash: faded out");
            XboxApp.WriteStartFiles();
            (faded.Parent as Panel)?.Children.Remove(faded);
            overlayImage?.Dispose();
            overlayImage = null;
        }
        DispatcherTimer.RunOnce(Done, TimeSpan.FromMilliseconds(FadeOutMs + 100));
    }

    static Bitmap LoadFile()
    {
        try
        {
            return DesktopImage != null && File.Exists(DesktopImage) ? new Bitmap(DesktopImage) : null;
        }
        catch (Exception e)
        {
            Console.WriteLine($"SplashScreen: {DesktopImage}: {e.Message}");
            return null;
        }
    }

    // splash.raw as read: its pixels in native memory (not a 3.7 MB array for the collector to keep and move), freed
    // once they are in the bitmap.
    sealed unsafe class Raw
    {
        public int Width, Height;
        public byte* Pixels;
    }

    static Task<Raw> rawRead;

    // splash.raw: the width and height, big-endian, then each pixel as 0x00RRGGBB (bytes 0, R, G, B), row by row.
    static unsafe Raw ReadRaw()
    {
        byte* pixels = null;
        try
        {
            if (!File.Exists(RawPath))
                return null;
            // No buffer of the stream's: the pixels come in one read.
            using var file = new FileStream(RawPath, FileMode.Open, FileAccess.Read, FileShare.Read, 1);
            Span<byte> header = stackalloc byte[8];
            if (file.ReadAtLeast(header, 8, false) < 8)
                return null;
            int width = header[0] << 24 | header[1] << 16 | header[2] << 8 | header[3];
            int height = header[4] << 24 | header[5] << 16 | header[6] << 8 | header[7];
            if (width <= 0 || height <= 0 || width > 4096 || height > 4096 || file.Length < 8 + (long)width * height * 4)
                return null;
            int bytes = width * height * 4;
            pixels = (byte*)NativeMemory.Alloc((nuint)bytes);
            if (file.ReadAtLeast(new Span<byte>(pixels, bytes), bytes, false) < bytes)
            {
                NativeMemory.Free(pixels);
                return null;
            }
            return new Raw { Width = width, Height = height, Pixels = pixels };
        }
        catch (Exception e)
        {
            NativeMemory.Free(pixels);
            Console.WriteLine($"SplashScreen: splash.raw: {e.Message}");
            return null;
        }
    }

    // Frees the pixels of a read Hold started that nothing took (LoadRaw takes it): no fade, or Run ended before the
    // window was made. Once the read is done, if it is still under way.
    internal static unsafe void ReleaseRaw()
    {
        Task<Raw> read = rawRead;
        rawRead = null;
        read?.ContinueWith(static done =>
        {
            if (done.Status == TaskStatus.RanToCompletion && done.Result is Raw raw)
            {
                NativeMemory.Free(raw.Pixels);
                raw.Pixels = null;
            }
        }, TaskScheduler.Default);
    }

    static unsafe WriteableBitmap LoadRaw()
    {
        Raw raw = null;
        try
        {
            // Hold's read, or one made here for a splash that isn't held.
            raw = rawRead != null ? rawRead.GetAwaiter().GetResult() : ReadRaw();
            rawRead = null;
            int width = raw?.Width ?? 0, height = raw?.Height ?? 0;
            if (raw == null || width > XboxApp.Width || height > XboxApp.Height)
                return null;
            var bitmap = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
            using (ILockedFramebuffer frame = bitmap.Lock())
            {
                for (int y = 0; y < height; y++)
                {
                    byte* row = (byte*)frame.Address + y * frame.RowBytes;
                    byte* from = raw.Pixels + y * width * 4;
                    for (int x = 0; x < width; x++, from += 4)
                    {
                        row[x * 4] = from[3];
                        row[x * 4 + 1] = from[2];
                        row[x * 4 + 2] = from[1];
                        row[x * 4 + 3] = 255;
                    }
                }
            }
            return bitmap;
        }
        catch (Exception e)
        {
            Console.WriteLine($"SplashScreen: splash.raw: {e.Message}");
            return null;
        }
        finally
        {
            if (raw != null)
                NativeMemory.Free(raw.Pixels);
        }
    }
}
