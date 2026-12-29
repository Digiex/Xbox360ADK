// Where the console puts its popups over an app's frames. Shows one at each corner and in the middle, seven seconds
// apart, over a frame with a white edge, then ends. The popups are in the display's overlay, which no screenshot
// holds, so the app reads the overlay's place from the display's registers and writes it to its log, in the frame's
// own pixels, beside the frame's size (docs/console-runs.md, "Popups").
using System;
using Adk360.Controls;
using Adk360.Platform;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

sealed class App : Application
{
    public override void Initialize() => Styles.Add(new XboxTheme());
}

static class Program
{
    static readonly NotificationPosition[] places =
    {
        NotificationPosition.TopLeft, NotificationPosition.TopRight, NotificationPosition.BottomLeft,
        NotificationPosition.BottomRight, NotificationPosition.Center,
    };

    // The display's registers through the GPU's register window: the overlay's enable, and its start and end in the
    // frame, x in the high half.
    const uint Registers = 0x7FC80000, OverlayEnable = 0x1860, OverlayStart = 0x1869, OverlayEnd = 0x186A, ViewportSize = 0x1961;

    static unsafe uint Register(uint index) => Guide.IsAvailable ? *(uint*)(Registers + index * 4) : 0;

    static (uint Start, uint End) widest;

    static void Sample()
    {
        if ((Register(OverlayEnable) & 1) == 0)
            return;
        uint start = Register(OverlayStart), end = Register(OverlayEnd);
        if (widest.End == 0 || (end >> 16) - (start >> 16) >= (widest.End >> 16) - (widest.Start >> 16))
            widest = (start, end);
    }

    static void Report(NotificationPosition place)
    {
        uint frame = Register(ViewportSize);
        uint width = frame >> 16, height = frame & 0xFFFF;
        var (start, end) = widest;
        widest = default;
        if (end == 0 || width == 0)
        {
            Console.WriteLine($"NotifyCheck: FAIL {place}: no overlay showed");
            return;
        }
        uint x = ((start >> 16) + (end >> 16)) / 2 * 100 / width, y = ((start & 0xFFFF) + (end & 0xFFFF)) / 2 * 100 / height;
        int value = (int)place;
        bool across = (value & 8) != 0 ? x > 66 : (value & 4) != 0 ? x < 33 : x > 33 && x < 66;
        bool down = (value & 2) != 0 ? y > 66 : (value & 1) != 0 ? y < 33 : y > 33 && y < 66;
        Console.WriteLine($"NotifyCheck: {(across && down ? "PASS" : "FAIL")} {place}: overlay ({start >> 16}, {start & 0xFFFF}) to ({end >> 16}, {end & 0xFFFF}) in a {width}x{height} frame, its middle {x}% across and {y}% down");
    }

    static int Main()
    {
        return XboxApp.Run<App>(() =>
        {
            var text = new TextBlock
            {
                FontSize = 36,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            var view = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0x30, 0x30, 0x30)),
                BorderBrush = Brushes.White,
                BorderThickness = new Thickness(8),
                Child = text,
            };
            int ticks = 0;
            // A frame a tick, so the popups have frames to show in.
            DispatcherTimer.Run(() =>
            {
                const int Start = 30, Apart = 70;
                int step = ticks - Start;
                Sample();
                if (step >= 0 && step % Apart == 0)
                {
                    int place = step / Apart;
                    if (place > 0)
                        Report(places[place - 1]);
                    if (place == places.Length)
                    {
                        Console.WriteLine("NotifyCheck: done");
                        XboxApp.Exit();
                        return false;
                    }
                    bool shown = Guide.ShowNotification(places[place].ToString(), places[place]);
                    Console.WriteLine($"NotifyCheck: {places[place]} at {view.Bounds.Width}x{view.Bounds.Height}: {shown}");
                }
                text.Text = $"Popup {Math.Clamp(step / Apart + 1, 0, places.Length)} of {places.Length}, tick {ticks}";
                ticks++;
                return true;
            }, TimeSpan.FromMilliseconds(100));
            return view;
        });
    }
}
