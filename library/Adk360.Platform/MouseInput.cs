// A USB mouse on the console, as Avalonia has one on a PC: its movement, buttons and wheel become the window's raw pointer
// events, so everything Avalonia does with a mouse works (hover, clicks, the wheel, dragging, text selection, capture).
//
// The input thread (InputPoller.cs) reads the reports every 8 ms from the host (native/xenon_mouse.c), turns their counts
// into the way the cursor goes, and keeps them in a short list, movement with the same buttons down as one entry, so a
// click between two frames isn't lost. Once a frame the UI thread takes the list and raises the events (Frame).
//
// The cursor is the kit's own, a round one, drawn over everything in the window. It comes as the mouse is moved or
// clicked, and goes as anything else is used: a controller, a keyboard, a remote (LastInput.Set tells).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using Adk360.Platform;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace Adk360.Input;

/// <summary>
/// A USB mouse on the console. The app gets Avalonia's own pointer events from it, as on a PC, and the kit draws a round
/// cursor; the right button and a mouse's Back button are B. On a PC the mouse is Windows' and none of this is used.
/// </summary>
public static unsafe class MouseInput
{
    /// <summary>Whether a mouse is plugged into the console and can be read.</summary>
    public static bool IsConnected { get; private set; }

    /// <summary>
    /// Whether the cursor is showing: from the mouse being moved or clicked until a controller, a keyboard or a remote is
    /// used, or the Guide opens.
    /// </summary>
    public static bool IsCursorVisible { get; private set; }

    /// <summary>Where the cursor is, or was last, in the window's units.</summary>
    public static Point Position => position;

    /// <summary>
    /// How far the cursor goes for the same movement of the mouse: 1 at the start, 2 for twice as far. Quick movements
    /// go further than slow ones at any speed.
    /// </summary>
    public static double Speed { get; set; } = 1;

    /// <summary>
    /// Does what a mouse's report does, for a test or an app's remote control: call it from any thread. It works without
    /// a mouse too.
    /// </summary>
    /// <param name="buttons">The buttons that are down: 1 left, 2 right, 4 middle, 8 back, 16 forward, added up.</param>
    /// <param name="x">How far right the cursor goes, in the window's units (<see cref="Speed"/> doesn't count).</param>
    /// <param name="y">How far down it goes.</param>
    /// <param name="wheel">Notches of the wheel, away from the user positive.</param>
    public static void Send(int buttons, double x, double y, int wheel = 0) => Add(new Entry { Buttons = buttons, X = x, Y = y, Wheel = wheel });

    struct Entry
    {
        public int Buttons, Wheel;
        public double X, Y;
    }

    [DllImport("__Internal")] static extern int xenon_mouse_start();
    [DllImport("__Internal")] static extern int xenon_mouse_read(int* reports, int count);
    [DllImport("__Internal")] static extern void xenon_mouse_stop();

    // ---- The input thread ----

    const int ReportInts = 4, ReportsARead = 16, Capacity = 256;
    static readonly object gate = new();
    static readonly List<Entry> waiting = new(Capacity);
    static bool started, connected;

    internal static void Start()
    {
        try
        {
            started = xenon_mouse_start() >= 0;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            // Not the console, or a host from before the mouse.
        }
    }

    internal static void Read()
    {
        if (!started)
            return;
        int* reports = stackalloc int[ReportsARead * ReportInts];
        int count = xenon_mouse_read(reports, ReportsARead);
        connected = count >= 0;
        for (int i = 0; i < count; i++, reports += ReportInts)
        {
            double gain = Gain(reports[1], reports[2]) * Speed;
            Add(new Entry { Buttons = reports[0], X = reports[1] * gain, Y = reports[2] * gain, Wheel = reports[3] });
        }
    }

    // After the input thread has ended.
    internal static void Stop()
    {
        if (!started)
            return;
        started = false;
        xenon_mouse_stop();
    }

    // Units of a 1280 by 720 window a count. A mouse sends some 1000 counts an inch, about 125 times a second: slow
    // movement is finer than a pixel of a 1080p screen, and a flick crosses the screen, as with Windows' own pointer
    // precision.
    const double SlowGain = 0.45, FastGain = 1.5, SlowCounts = 3, FastCounts = 30;

    internal static double Gain(int x, int y)
    {
        double counts = Math.Sqrt((double)x * x + (double)y * y);
        double way = Math.Clamp((counts - SlowCounts) / (FastCounts - SlowCounts), 0, 1);
        return SlowGain + (FastGain - SlowGain) * way;
    }

    static void Add(in Entry entry)
    {
        lock (gate)
        {
            if (waiting.Count > 0)
            {
                Span<Entry> entries = CollectionsMarshal.AsSpan(waiting);
                ref Entry last = ref entries[^1];
                // Movement goes together until a button or the wheel does something in between. Seconds without a frame
                // fill the list: then all of it does.
                if ((last.Buttons == entry.Buttons && entry.Wheel == 0 && last.Wheel == 0) || waiting.Count == Capacity)
                {
                    last.X += entry.X;
                    last.Y += entry.Y;
                    last.Wheel += entry.Wheel;
                    last.Buttons = entry.Buttons;
                    return;
                }
            }
            waiting.Add(entry);
        }
    }

    // ---- The UI thread ----

    // A knock on the table doesn't bring the cursor back: this far within this time does.
    const double WakeDistance = 4;
    const int WakeMs = 400;
    const int AwakeMs = 5000;

    static readonly (int Bit, RawPointerEventType Down, RawPointerEventType Up, RawInputModifiers Modifier)[] buttonEvents =
    {
        (1, RawPointerEventType.LeftButtonDown, RawPointerEventType.LeftButtonUp, RawInputModifiers.LeftMouseButton),
        (2, RawPointerEventType.RightButtonDown, RawPointerEventType.RightButtonUp, RawInputModifiers.RightMouseButton),
        (4, RawPointerEventType.MiddleButtonDown, RawPointerEventType.MiddleButtonUp, RawInputModifiers.MiddleMouseButton),
        (8, RawPointerEventType.XButton1Down, RawPointerEventType.XButton1Up, RawInputModifiers.XButton1MouseButton),
        (16, RawPointerEventType.XButton2Down, RawPointerEventType.XButton2Up, RawInputModifiers.XButton2MouseButton),
    };

    static readonly List<Entry> taken = new(Capacity);
    static XsdkWindowImpl window;
    static Cursor cursor;
    static Point position = new(double.NaN, double.NaN);
    // The buttons down for the app; those down on the mouse; and those of them the app doesn't get until they're let go,
    // held since before the Guide closed or something else was used.
    static int buttons, held, kept;
    static double wakeDistance;
    static long wakeAt, awakeAt;

    /// <summary>Raises the events of everything the mouse did since the last frame.</summary>
    /// <param name="to">The window.</param>
    /// <param name="app">The window's visual root, for the cursor.</param>
    /// <param name="blocked">Whether the input isn't the app's: the Guide is open, or nothing is on screen yet.</param>
    internal static void Frame(XsdkWindowImpl to, Window app, bool blocked)
    {
        window = to;
        IsConnected = connected;
        taken.Clear();
        lock (gate)
        {
            if (waiting.Count > 0)
            {
                taken.AddRange(waiting);
                waiting.Clear();
            }
        }
        if (blocked)
        {
            // What's down is let go, as the controllers' buttons are.
            if (taken.Count > 0)
                held = taken[^1].Buttons;
            Hide();
            return;
        }
        if (taken.Count == 0)
            return;
        if (double.IsNaN(position.X))
            position = new Point(to.ClientSize.Width / 2, to.ClientSize.Height / 2);
        bool moved = false;
        for (int i = 0; i < taken.Count; i++)
        {
            Entry entry = taken[i];
            held = entry.Buttons;
            kept &= held;
            entry.Buttons &= ~kept;
            if (!IsCursorVisible && !Wakes(entry))
                continue;
            if (entry.X != 0 || entry.Y != 0)
            {
                position = new Point(Math.Clamp(position.X + entry.X, 0, to.ClientSize.Width - 1),
                                     Math.Clamp(position.Y + entry.Y, 0, to.ClientSize.Height - 1));
                moved = true;
            }
            if (!IsCursorVisible)
            {
                IsCursorVisible = true;
                moved = true;
            }
            if (entry.Buttons != buttons || entry.Wheel != 0)
            {
                // Where it's pressed comes before the press.
                if (moved)
                    Raise(RawPointerEventType.Move);
                moved = false;
                Press(entry.Buttons);
                if (entry.Wheel != 0)
                    Send(new RawMouseWheelEventArgs(window.MouseDevice, window.InputTime, window.InputRoot, position,
                                                    new Vector(0, entry.Wheel), Modifiers));
            }
        }
        if (!IsCursorVisible)
            return;
        if (moved)
            Raise(RawPointerEventType.Move);
        // An event's handler may have hidden it (a page that opened the Guide, say).
        if (IsCursorVisible)
            Show(app);
        // XAM doesn't see the mouse, and would dim the screen under it.
        long now = Environment.TickCount64;
        if (now - awakeAt >= AwakeMs)
        {
            awakeAt = now;
            ScreenSaver.Used();
        }
    }

    static bool Wakes(in Entry entry)
    {
        if (entry.Buttons != buttons || entry.Wheel != 0)
            return true;
        long now = Environment.TickCount64;
        if (now - wakeAt > WakeMs)
            wakeDistance = 0;
        wakeAt = now;
        wakeDistance += Math.Abs(entry.X) + Math.Abs(entry.Y);
        return wakeDistance >= WakeDistance;
    }

    static void Press(int now)
    {
        foreach (var button in buttonEvents)
        {
            if (((now ^ buttons) & button.Bit) == 0)
                continue;
            buttons ^= button.Bit;
            Raise((buttons & button.Bit) != 0 ? button.Down : button.Up);
        }
    }

    static RawInputModifiers Modifiers
    {
        get
        {
            var modifiers = RawInputModifiers.None;
            foreach (var button in buttonEvents)
                if ((buttons & button.Bit) != 0)
                    modifiers |= button.Modifier;
            return modifiers;
        }
    }

    static void Raise(RawPointerEventType type) =>
        Send(new RawPointerEventArgs(window.MouseDevice, window.InputTime, window.InputRoot, type, position, Modifiers));

    // One that throws doesn't keep the rest from coming, as a controller's events (GamePadInput.Raise).
    static void Send(RawInputEventArgs e)
    {
        try
        {
            window.Input?.Invoke(e);
        }
        catch (Exception failure)
        {
            XboxApp.OfferToDispatcher(failure);
        }
    }

    /// <summary>
    /// A controller, a keyboard or a remote was used: the cursor goes, and nothing is under it any more.
    /// </summary>
    internal static void OtherUsed()
    {
        if (IsCursorVisible)
            Hide();
    }

    static void Hide()
    {
        wakeDistance = 0;
        kept = held;
        if (!IsCursorVisible)
            return;
        Press(0);
        IsCursorVisible = false;
        if (cursor != null)
            cursor.IsVisible = false;
        Raise(RawPointerEventType.LeaveWindow);
    }

    static void Show(Window app)
    {
        if (cursor == null || !cursor.IsAttachedToVisualTree())
        {
            cursor ??= new Cursor();
            // Beside the layers the window keeps its popups in, so it's over those too; without them, over the app's
            // own dialogs.
            Panel over = app.GetVisualDescendants().OfType<VisualLayerManager>().FirstOrDefault()?.GetVisualParent() as Panel;
            (over ?? XboxApp.Overlay).Children.Add(cursor);
        }
        cursor.IsVisible = true;
        cursor.Place(position, buttons != 0);
    }

    // Like a touch screen's: a round, see-through spot whose middle is the place pointed at, smaller and fuller while a
    // button is down. White inside a dark edge, to be seen on any picture.
    sealed class Cursor : Control
    {
        const double Radius = 15, PressedRadius = 11;
        static readonly IBrush fill = new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Color.FromArgb(0x58, 0xFF, 0xFF, 0xFF));
        static readonly IBrush pressedFill = new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Color.FromArgb(0xA0, 0xFF, 0xFF, 0xFF));
        static readonly IPen rim = new Avalonia.Media.Immutable.ImmutablePen(new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Color.FromArgb(0xF0, 0xFF, 0xFF, 0xFF)), 2);
        static readonly IPen edge = new Avalonia.Media.Immutable.ImmutablePen(new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Color.FromArgb(0x70, 0, 0, 0)), 1.5);

        readonly TranslateTransform at = new();
        bool pressed;

        public Cursor()
        {
            IsHitTestVisible = false;
            Focusable = false;
            Width = Height = 2 * (Radius + 3);
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left;
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top;
            ZIndex = int.MaxValue;
            // Moved without a layout, and drawn once: only the place changes.
            RenderTransform = at;
        }

        public void Place(Point point, bool down)
        {
            at.X = point.X - Width / 2;
            at.Y = point.Y - Height / 2;
            if (down == pressed)
                return;
            pressed = down;
            InvalidateVisual();
        }

        public override void Render(DrawingContext context)
        {
            double radius = pressed ? PressedRadius : Radius;
            var middle = new Point(Width / 2, Height / 2);
            context.DrawEllipse(null, edge, middle, radius + 1.5, radius + 1.5);
            context.DrawEllipse(pressed ? pressedFill : fill, rim, middle, radius, radius);
        }
    }
}
