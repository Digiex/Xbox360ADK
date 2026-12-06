// The app's splash screen: the host puts the package's splash.raw (SplashScreenImage.png beside the project), or
// vulkan4xenon's logo without one, up as the app starts, and the app's first frame takes it down. By default that
// first frame comes as soon as XboxApp.Run has the window. An app with more to load holds the splash instead, as
// Silverdash keeps its splash up until it's ready:
//
//     SplashScreen.Hold();                        // before XboxApp.Run
//     ...
//     SplashScreen.Dismiss();                     // once the first screen has what it shows
//
// or SplashScreen.Hold(LoadAsync()) to dismiss it when a task ends. While the splash is held, Run keeps running the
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

public static class SplashScreen
{
    static volatile bool held;
    static double heldUntil;
    static Border overlay;
    static WriteableBitmap overlayImage;
    // The app's content, hidden under the splash in frames rendered while it's held; the frames presented by then.
    static Control appContent;
    static int presentedAtDismiss;

    // How long the splash takes to fade out once the app's frames show, in milliseconds; 0 for none. Set before
    // XboxApp.Run.
    public static double FadeOutMs = 400;

    // The package's splash.raw, as the host reads it.
    const string RawPath = "/game:/splash.raw";

    // Whether the splash is being held: Run renders nothing until Dismiss.
    public static bool IsHeld => held;

    // Raised on the UI thread when a held splash is dismissed, just before the app's first frame is rendered.
    public static event Action Dismissed;

    // Keeps the splash up past the app's first frame, until Dismiss. maxSeconds above 0 dismisses it after that long
    // from the start, in case the app never does. Called before XboxApp.Run: once the app shows frames, the splash is
    // gone.
    public static void Hold(double maxSeconds = 0)
    {
        if (XboxApp.Window != null)
            throw new InvalidOperationException("SplashScreen.Hold comes before XboxApp.Run: the splash is gone once the app shows a frame.");
        heldUntil = maxSeconds > 0 ? maxSeconds * 1000 : double.PositiveInfinity;
        held = true;
    }

    // Holds the splash until loading ends, then dismisses it (whether it ended well or not: the app shows its error).
    public static void Hold(Task loading, double maxSeconds = 0)
    {
        Hold(maxSeconds);
        loading.ContinueWith(_ => Dismiss(), TaskScheduler.Default);
    }

    // Lets the app's frames show: the next one replaces the splash. From any thread; again does nothing.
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
        if (FadeOutMs <= 0 || !(LoadRaw() is WriteableBitmap image))
            return content;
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
        faded.Transitions = new Transitions
        {
            new DoubleTransition { Property = Visual.OpacityProperty, Duration = TimeSpan.FromMilliseconds(FadeOutMs) },
        };
        faded.Opacity = 0;
        int presented = XboxApp.Presented;
        DispatcherTimer.RunOnce(() =>
        {
            Console.WriteLine($"SplashScreen: faded out, {XboxApp.Presented - presented} frames shown");
            (faded.Parent as Panel)?.Children.Remove(faded);
            overlayImage?.Dispose();
            overlayImage = null;
        }, TimeSpan.FromMilliseconds(FadeOutMs + 100));
    }

    // splash.raw: the width and height, big-endian, then each pixel as 0x00RRGGBB (bytes 0, R, G, B), row by row.
    static unsafe WriteableBitmap LoadRaw()
    {
        try
        {
            if (!File.Exists(RawPath))
                return null;
            byte[] raw = File.ReadAllBytes(RawPath);
            if (raw.Length < 8)
                return null;
            int width = raw[0] << 24 | raw[1] << 16 | raw[2] << 8 | raw[3];
            int height = raw[4] << 24 | raw[5] << 16 | raw[6] << 8 | raw[7];
            if (width <= 0 || height <= 0 || width > XboxApp.Width || height > XboxApp.Height || raw.Length < 8 + width * height * 4)
                return null;
            var bitmap = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
            using (ILockedFramebuffer frame = bitmap.Lock())
            {
                for (int y = 0; y < height; y++)
                {
                    byte* row = (byte*)frame.Address + y * frame.RowBytes;
                    int from = 8 + y * width * 4;
                    for (int x = 0; x < width; x++, from += 4)
                    {
                        row[x * 4] = raw[from + 3];
                        row[x * 4 + 1] = raw[from + 2];
                        row[x * 4 + 2] = raw[from + 1];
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
    }
}
