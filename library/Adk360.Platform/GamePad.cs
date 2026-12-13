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

/// <summary>
/// A button on the controller, as <see cref="GamePadButtonEventArgs.Button"/> gives it.
/// </summary>
public enum GamePadButton
{
    /// <summary>The A button.</summary>
    A,
    /// <summary>The B button.</summary>
    B,
    /// <summary>The X button.</summary>
    X,
    /// <summary>The Y button.</summary>
    Y,
    /// <summary>Up on the D-pad.</summary>
    DPadUp,
    /// <summary>Down on the D-pad.</summary>
    DPadDown,
    /// <summary>Left on the D-pad.</summary>
    DPadLeft,
    /// <summary>Right on the D-pad.</summary>
    DPadRight,
    /// <summary>The START button.</summary>
    Start,
    /// <summary>The BACK button.</summary>
    Back,
    /// <summary>The left bumper.</summary>
    LeftShoulder,
    /// <summary>The right bumper.</summary>
    RightShoulder,
    /// <summary>The left stick, pressed in.</summary>
    LeftStick,
    /// <summary>The right stick, pressed in.</summary>
    RightStick,
    /// <summary>The Guide button, the Xbox logo in the middle of the controller.</summary>
    BigButton,
}

/// <summary>
/// Which of a controller's two sticks or two triggers moved.
/// </summary>
public enum GamePadSide
{
    /// <summary>The left stick or trigger.</summary>
    Left,
    /// <summary>The right stick or trigger.</summary>
    Right,
}

/// <summary>
/// The data of <see cref="GamePad.ButtonDownEvent"/> and <see cref="GamePad.ButtonUpEvent"/>: which button, and whether
/// a down is a held D-pad direction's repeat.
/// </summary>
public sealed class GamePadButtonEventArgs : RoutedEventArgs
{
    /// <summary>
    /// Makes the data for a button event, such as one an app or a test raises itself.
    /// </summary>
    /// <param name="routedEvent"><see cref="GamePad.ButtonDownEvent"/> or <see cref="GamePad.ButtonUpEvent"/>.</param>
    /// <param name="button">The button pressed or let go.</param>
    /// <param name="isRepeat">Whether a down is a held D-pad direction's repeat.</param>
    public GamePadButtonEventArgs(RoutedEvent routedEvent, GamePadButton button, bool isRepeat) : base(routedEvent)
    {
        Button = button;
        IsRepeat = isRepeat;
    }

    /// <summary>
    /// The button pressed or let go.
    /// </summary>
    public GamePadButton Button { get; }
    /// <summary>
    /// Whether this down is a held D-pad direction's repeat rather than a new press: first after 375 ms, then every
    /// 30 ms. Always false for an up and for the other buttons.
    /// </summary>
    public bool IsRepeat { get; }
}

/// <summary>
/// The data of <see cref="GamePad.ThumbStickMovedEvent"/>: which stick, and where it is.
/// </summary>
public sealed class GamePadThumbStickMovedEventArgs : RoutedEventArgs
{
    /// <summary>
    /// Makes the data for a stick event, such as one an app or a test raises itself.
    /// </summary>
    /// <param name="side">The stick that moved.</param>
    /// <param name="x">Its position left to right, -1 to 1.</param>
    /// <param name="y">Its position down to up, -1 to 1.</param>
    public GamePadThumbStickMovedEventArgs(GamePadSide side, double x, double y) : base(GamePad.ThumbStickMovedEvent)
    {
        Side = side;
        XPosition = x;
        YPosition = y;
    }

    /// <summary>
    /// The stick that moved.
    /// </summary>
    public GamePadSide Side { get; }
    /// <summary>
    /// The stick's position left to right, -1 to 1, right positive; 0 when it's back inside the dead zone.
    /// </summary>
    public double XPosition { get; }
    /// <summary>
    /// The stick's position down to up, -1 to 1, up positive; 0 when it's back inside the dead zone.
    /// </summary>
    public double YPosition { get; }
}

/// <summary>
/// The data of <see cref="GamePad.TriggerMovedEvent"/>: which trigger, and how far it's pulled.
/// </summary>
public sealed class GamePadTriggerMovedEventArgs : RoutedEventArgs
{
    /// <summary>
    /// Makes the data for a trigger event, such as one an app or a test raises itself.
    /// </summary>
    /// <param name="side">The trigger that moved.</param>
    /// <param name="position">How far it's pulled, 0 to 1.</param>
    public GamePadTriggerMovedEventArgs(GamePadSide side, double position) : base(GamePad.TriggerMovedEvent)
    {
        Side = side;
        Position = position;
    }

    /// <summary>
    /// The trigger that moved.
    /// </summary>
    public GamePadSide Side { get; }
    /// <summary>
    /// How far the trigger is pulled: 0 (let go) to 1 (pulled all the way). A light touch, under 30 of 255, is 0.
    /// </summary>
    public double Position { get; }
}

/// <summary>
/// The controller's routed events, the Xbox Silverlight runtime's <c>GamePadButtonDown</c>, <c>GamePadButtonUp</c>,
/// <c>GamePadThumbStickMoved</c> and <c>GamePadTriggerMoved</c>. They're raised on the focused element (the window
/// when nothing has focus) and bubble up; an app takes them with <c>AddHandler</c>:
/// <code>
/// grid.AddHandler(GamePad.ButtonDownEvent, (object sender, GamePadButtonEventArgs e) =&gt; e.Handled = ...);
/// </code>
/// </summary>
public static class GamePad
{
    /// <summary>
    /// A button pressed, and a held D-pad direction's repeats (<see cref="GamePadButtonEventArgs.IsRepeat"/>).
    /// </summary>
    public static readonly RoutedEvent<GamePadButtonEventArgs> ButtonDownEvent =
        RoutedEvent.Register<Interactive, GamePadButtonEventArgs>("GamePadButtonDown", RoutingStrategies.Bubble);
    /// <summary>
    /// A button let go.
    /// </summary>
    public static readonly RoutedEvent<GamePadButtonEventArgs> ButtonUpEvent =
        RoutedEvent.Register<Interactive, GamePadButtonEventArgs>("GamePadButtonUp", RoutingStrategies.Bubble);
    /// <summary>
    /// A stick moved: raised once a frame while it's off centre past the dead zone, and once as it comes back (at 0, 0).
    /// </summary>
    public static readonly RoutedEvent<GamePadThumbStickMovedEventArgs> ThumbStickMovedEvent =
        RoutedEvent.Register<Interactive, GamePadThumbStickMovedEventArgs>("GamePadThumbStickMoved", RoutingStrategies.Bubble);
    /// <summary>
    /// A trigger moved: raised when its position changes.
    /// </summary>
    public static readonly RoutedEvent<GamePadTriggerMovedEventArgs> TriggerMovedEvent =
        RoutedEvent.Register<Interactive, GamePadTriggerMovedEventArgs>("GamePadTriggerMoved", RoutingStrategies.Bubble);
}

/// <summary>
/// One controller's state as the console reads it: the buttons held, and the triggers' and sticks' raw positions.
/// <see cref="GamePadInput.ReadController"/> fills it in; a bench or a test can make one to script input.
/// </summary>
public struct GamePadState
{
    /// <summary>
    /// The buttons held, as the bits of the constants below (<see cref="A"/>, <see cref="DPadUp"/> and the others).
    /// </summary>
    public int Buttons;
    /// <summary>
    /// How far each trigger is pulled, 0 to 255.
    /// </summary>
    public int LeftTrigger, RightTrigger;
    /// <summary>
    /// Each stick's position, -32768 to 32767 on each axis, right and up positive.
    /// </summary>
    public int LeftX, LeftY, RightX, RightY;

    /// <summary>
    /// The bits of <see cref="Buttons"/>, one for each button. <see cref="LeftThumb"/> and <see cref="RightThumb"/> are
    /// the sticks pressed in, <see cref="LeftShoulder"/> and <see cref="RightShoulder"/> the bumpers, and
    /// <see cref="Guide"/> the Guide button.
    /// </summary>
    public const int DPadUp = 0x0001, DPadDown = 0x0002, DPadLeft = 0x0004, DPadRight = 0x0008, Start = 0x0010,
        Back = 0x0020, LeftThumb = 0x0040, RightThumb = 0x0080, LeftShoulder = 0x0100, RightShoulder = 0x0200,
        Guide = 0x0400, A = 0x1000, B = 0x2000, X = 0x4000, Y = 0x8000;
}

/// <summary>
/// Turns a controller's states, read once a frame, into <see cref="GamePad"/>'s routed events on the window's focused
/// element. <see cref="Adk360.Platform.XboxApp"/> runs one for controller 0 itself; an app makes its own only to raise events from
/// states of its own, such as a bench's scripted input.
/// </summary>
public sealed class GamePadInput
{
    // XInput's dead zones: 7849 of 32767 for the left stick, 8689 for the right, 30 of 255 for a trigger.
    const double LeftDeadZone = 7849 / 32767.0, RightDeadZone = 8689 / 32767.0, TriggerThreshold = 30 / 255.0;
    const int FirstRepeatMs = 375, RepeatMs = 30;

    /// <summary>
    /// The time between repeats, in milliseconds, for a trigger pulled or a stick pushed <paramref name="amount"/> far
    /// (0 to 1, past the dead zone), as the Silverlight runtime timed them: 375 ms barely, 30 ms all the way. A control
    /// that makes its own repeats from stick or trigger events works it out again for each repeat.
    /// </summary>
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

    /// <summary>
    /// How many events this has raised so far, for a bench's report: button downs (not counting repeats), D-pad
    /// repeats, stick events and trigger events.
    /// </summary>
    public int ButtonsDown, Repeats, StickMoves, TriggerMoves;

    [DllImport("__Internal")] static extern unsafe int xenon_pad_state(int* state);

    // Whether the console's controller can be read: false off the console (a PC build of an app), where the host's
    // xenon_pad_state isn't there.
    static bool noController;

    /// <summary>
    /// Reads controller 0's state now.
    /// </summary>
    /// <param name="state">The state read; all zeros when there's none.</param>
    /// <returns>False when the controller isn't connected, and off the console (a PC build of an app).</returns>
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

    /// <summary>
    /// The element the events are raised on: <paramref name="window"/>'s focused element, or the window when nothing
    /// has focus.
    /// </summary>
    public static Interactive Target(TopLevel window) =>
        window?.FocusManager?.GetFocusedElement() as Interactive ?? window;

    /// <summary>
    /// Raises the events for a new state, compared with the last one given, on the window's focused element: a down
    /// or an up for each button pressed or let go, a held D-pad direction's repeat when one is due, and the sticks'
    /// and triggers' moves. Call it once a frame.
    /// </summary>
    /// <remarks>
    /// An exception a handler throws doesn't leave Update: the state's other events are still raised, and the exception
    /// is rethrown in a dispatcher job of the highest priority, where Avalonia offers it to
    /// <see cref="Avalonia.Threading.Dispatcher.UnhandledException"/> (see the remarks on
    /// <see cref="Adk360.Platform.XboxApp"/>). A press whose handler threw isn't raised again on the next frame.
    /// </remarks>
    /// <param name="state">The controller's state now.</param>
    /// <param name="window">The window whose focused element takes the events.</param>
    /// <param name="nowMs">A clock in milliseconds, which times the D-pad's repeats.</param>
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

    // A handler's exception goes to the dispatcher, so the rest of the state's events are raised and the state is
    // kept as the last: caught by a caller, the same press would be raised again, and throw again, every frame.
    static void Raise(TopLevel window, RoutedEventArgs args)
    {
        try
        {
            Target(window)?.RaiseEvent(args);
        }
        catch (Exception e)
        {
            Adk360.Platform.XboxApp.OfferToDispatcher(e);
        }
    }
}
