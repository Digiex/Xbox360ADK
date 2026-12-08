// The Xbox Silverlight runtime's gamepad events as Avalonia routed events, for ports of Silverlight titles such as
// Silverdash360 (its AVALONIA.md). There, a Control has GamePadButtonDown, GamePadButtonUp, GamePadThumbStickMoved and
// GamePadTriggerMoved, raised on the focused control and bubbling up. Here they're GamePad's routed events, taken with
// AddHandler:
//
//     grid.AddHandler(GamePad.ButtonDownEvent, (object sender, GamePadButtonEventArgs e) => e.Handled = ...);
//
// GamePadInput turns a controller's states, polled once a frame, into the events, raised on the window's focused
// element (or the window when nothing has focus):
// - A button's down when it's pressed and up when it's let go. A held D-pad direction repeats its down (IsRepeat) as
//   the Xbox Silverlight runtime's did: after 375 ms, then every 30 ms, without speeding up; its other buttons don't
//   repeat (its npctrl.dll, docs/console-runs.md "The Silverlight runtime's repeats"). A grid scrolling a step a repeat
//   glides, each step's scroll taking over from the last. The first repeat comes within Silverdash's hub's 400 ms edge
//   cooldown, as its comment says a held D-pad stops at a shelf's end.
// - A stick's moved on each poll while it's off centre past the dead zone, and once as it comes back. TileGrid makes
//   its own repeats from these.
// - A trigger's moved when its position changes.
//
// The state comes from the console's controller (ReadController: xenon_pad_state, in the kit's native/xenon_display.c) or from
// code, such as a bench's scripted input.
using System;
using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Adk360.Input;

public enum GamePadButton
{
    A, B, X, Y,
    DPadUp, DPadDown, DPadLeft, DPadRight,
    Start, Back,
    LeftShoulder, RightShoulder,
    LeftStick, RightStick,
    BigButton,
}

public enum GamePadSide { Left, Right }

public sealed class GamePadButtonEventArgs : RoutedEventArgs
{
    public GamePadButtonEventArgs(RoutedEvent routedEvent, GamePadButton button, bool isRepeat) : base(routedEvent)
    {
        Button = button;
        IsRepeat = isRepeat;
    }

    public GamePadButton Button { get; }
    // A held D-pad direction's repeat, not a new press.
    public bool IsRepeat { get; }
}

public sealed class GamePadThumbStickMovedEventArgs : RoutedEventArgs
{
    public GamePadThumbStickMovedEventArgs(GamePadSide side, double x, double y) : base(GamePad.ThumbStickMovedEvent)
    {
        Side = side;
        XPosition = x;
        YPosition = y;
    }

    public GamePadSide Side { get; }
    // -1 to 1, right and up positive; 0 inside the dead zone.
    public double XPosition { get; }
    public double YPosition { get; }
}

public sealed class GamePadTriggerMovedEventArgs : RoutedEventArgs
{
    public GamePadTriggerMovedEventArgs(GamePadSide side, double position) : base(GamePad.TriggerMovedEvent)
    {
        Side = side;
        Position = position;
    }

    public GamePadSide Side { get; }
    // 0 (let go) to 1 (pulled all the way).
    public double Position { get; }
}

public static class GamePad
{
    public static readonly RoutedEvent<GamePadButtonEventArgs> ButtonDownEvent =
        RoutedEvent.Register<Interactive, GamePadButtonEventArgs>("GamePadButtonDown", RoutingStrategies.Bubble);
    public static readonly RoutedEvent<GamePadButtonEventArgs> ButtonUpEvent =
        RoutedEvent.Register<Interactive, GamePadButtonEventArgs>("GamePadButtonUp", RoutingStrategies.Bubble);
    public static readonly RoutedEvent<GamePadThumbStickMovedEventArgs> ThumbStickMovedEvent =
        RoutedEvent.Register<Interactive, GamePadThumbStickMovedEventArgs>("GamePadThumbStickMoved", RoutingStrategies.Bubble);
    public static readonly RoutedEvent<GamePadTriggerMovedEventArgs> TriggerMovedEvent =
        RoutedEvent.Register<Interactive, GamePadTriggerMovedEventArgs>("GamePadTriggerMoved", RoutingStrategies.Bubble);
}

// One controller's state: xsdk/kernel.h's INPUT_GAMEPAD, widened.
public struct GamePadState
{
    // INPUT_GAMEPAD_* bits.
    public int Buttons;
    // 0-255.
    public int LeftTrigger, RightTrigger;
    // -32768-32767, y up.
    public int LeftX, LeftY, RightX, RightY;

    public const int DPadUp = 0x0001, DPadDown = 0x0002, DPadLeft = 0x0004, DPadRight = 0x0008, Start = 0x0010,
        Back = 0x0020, LeftThumb = 0x0040, RightThumb = 0x0080, LeftShoulder = 0x0100, RightShoulder = 0x0200,
        Guide = 0x0400, A = 0x1000, B = 0x2000, X = 0x4000, Y = 0x8000;
}

public sealed class GamePadInput
{
    // XInput's dead zones: 7849 of 32767 for the left stick, 8689 for the right, 30 of 255 for a trigger.
    const double LeftDeadZone = 7849 / 32767.0, RightDeadZone = 8689 / 32767.0, TriggerThreshold = 30 / 255.0;
    const int FirstRepeatMs = 375, RepeatMs = 30;

    // The Silverlight runtime's repeat for a trigger pulled, or a stick pushed, this far (0 to 1, past the dead zone):
    // 375 ms barely, 30 ms all the way, worked out again for each repeat.
    public static double AnalogRepeatMs(double amount) => 375 - 345 * Math.Clamp(amount, 0, 1);

    static readonly (int Bit, GamePadButton Button)[] buttons =
    {
        (GamePadState.A, GamePadButton.A), (GamePadState.B, GamePadButton.B),
        (GamePadState.X, GamePadButton.X), (GamePadState.Y, GamePadButton.Y),
        (GamePadState.DPadUp, GamePadButton.DPadUp), (GamePadState.DPadDown, GamePadButton.DPadDown),
        (GamePadState.DPadLeft, GamePadButton.DPadLeft), (GamePadState.DPadRight, GamePadButton.DPadRight),
        (GamePadState.Start, GamePadButton.Start), (GamePadState.Back, GamePadButton.Back),
        (GamePadState.LeftShoulder, GamePadButton.LeftShoulder), (GamePadState.RightShoulder, GamePadButton.RightShoulder),
        (GamePadState.LeftThumb, GamePadButton.LeftStick), (GamePadState.RightThumb, GamePadButton.RightStick),
        (GamePadState.Guide, GamePadButton.BigButton),
    };

    GamePadState last;
    bool leftOff, rightOff;
    double leftTrigger, rightTrigger;
    // The D-pad direction held, and when its next repeat is due.
    int repeatBit;
    long repeatDue;

    // Events raised so far, for a bench's report.
    public int ButtonsDown, Repeats, StickMoves, TriggerMoves;

    [DllImport("__Internal")] static extern unsafe int xenon_pad_state(int* state);

    // Whether the console's controller can be read: false off the console (a PC build of an app), where the host's
    // xenon_pad_state isn't there.
    static bool noController;

    // The console's controller 0, or false when it isn't connected (or off the console).
    public static unsafe bool ReadController(out GamePadState state)
    {
        state = default;
        if (noController)
            return false;
        int* raw = stackalloc int[7];
        try
        {
            if (xenon_pad_state(raw) != 0)
                return false;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            noController = true;
            return false;
        }
        state = new GamePadState
        {
            Buttons = raw[0], LeftTrigger = raw[1], RightTrigger = raw[2],
            LeftX = raw[3], LeftY = raw[4], RightX = raw[5], RightY = raw[6],
        };
        return true;
    }

    // The element that takes the events: the focused one, or the window.
    public static Interactive Target(TopLevel window) =>
        window?.FocusManager?.GetFocusedElement() as Interactive ?? window;

    // Raises the events for a new state on the window's focused element. nowMs: a clock in milliseconds, for repeats.
    public void Update(in GamePadState state, TopLevel window, long nowMs)
    {
        int pressed = state.Buttons & ~last.Buttons, released = last.Buttons & ~state.Buttons;
        foreach ((int bit, GamePadButton button) in buttons)
        {
            if ((released & bit) != 0)
            {
                Raise(window, new GamePadButtonEventArgs(GamePad.ButtonUpEvent, button, false));
                if (bit == repeatBit)
                    repeatBit = 0;
            }
            if ((pressed & bit) != 0)
            {
                ButtonsDown++;
                Raise(window, new GamePadButtonEventArgs(GamePad.ButtonDownEvent, button, false));
                if (bit <= GamePadState.DPadRight)
                {
                    repeatBit = bit;
                    repeatDue = nowMs + FirstRepeatMs;
                }
            }
        }
        if (repeatBit != 0 && (state.Buttons & repeatBit) != 0 && nowMs >= repeatDue)
        {
            Repeats++;
            repeatDue = Math.Max(repeatDue + RepeatMs, nowMs);
            foreach ((int bit, GamePadButton button) in buttons)
                if (bit == repeatBit)
                    Raise(window, new GamePadButtonEventArgs(GamePad.ButtonDownEvent, button, true));
        }
        Stick(window, GamePadSide.Left, state.LeftX, state.LeftY, LeftDeadZone, ref leftOff);
        Stick(window, GamePadSide.Right, state.RightX, state.RightY, RightDeadZone, ref rightOff);
        Trigger(window, GamePadSide.Left, state.LeftTrigger, ref leftTrigger);
        Trigger(window, GamePadSide.Right, state.RightTrigger, ref rightTrigger);
        last = state;
    }

    void Stick(TopLevel window, GamePadSide side, int rawX, int rawY, double deadZone, ref bool off)
    {
        double x = Math.Clamp(rawX / 32767.0, -1, 1), y = Math.Clamp(rawY / 32767.0, -1, 1);
        bool now = Math.Sqrt(x * x + y * y) > deadZone;
        if (!now && !off)
            return;
        off = now;
        StickMoves++;
        Raise(window, now ? new GamePadThumbStickMovedEventArgs(side, x, y) : new GamePadThumbStickMovedEventArgs(side, 0, 0));
    }

    void Trigger(TopLevel window, GamePadSide side, int raw, ref double previous)
    {
        double position = raw / 255.0;
        if (position < TriggerThreshold)
            position = 0;
        if (position == previous)
            return;
        previous = position;
        TriggerMoves++;
        Raise(window, new GamePadTriggerMovedEventArgs(side, position));
    }

    static void Raise(TopLevel window, RoutedEventArgs args) => Target(window)?.RaiseEvent(args);
}
