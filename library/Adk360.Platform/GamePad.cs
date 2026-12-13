// The Xbox Silverlight runtime's gamepad events as Avalonia routed events, for ports of Silverlight titles such as
// Silverdash360 (its AVALONIA.md). There, a Control has GamePadButtonDown, GamePadButtonUp, GamePadThumbStickMoved and
// GamePadTriggerMoved, raised on the focused control and bubbling up. Here they're GamePad's routed events, taken with
// AddHandler:
//
//     grid.AddHandler(GamePad.ButtonDownEvent, (object sender, GamePadButtonEventArgs e) => e.Handled = ...);
//
// GamePadInput turns a controller's states, polled once a frame, into the events, raised on the window's focused
// element (or the window when nothing has focus). Each event says which controller it came from (UserIndex), as the
// Silverlight runtime's PlayerIndex did; XboxApp reads all four controllers (GamePadInputs), each with its own
// GamePadInput, so any of them drives the app unless XboxApp.GamePadUserIndex picks one:
// - A button's down when it's pressed and up when it's let go. A held D-pad direction repeats its down (IsRepeat) as
//   the Xbox Silverlight runtime's did: after 375 ms, then every 30 ms, without speeding up; its other buttons don't
//   repeat (its npctrl.dll, docs/console-runs.md "The Silverlight runtime's repeats"). A grid scrolling a step a repeat
//   glides, each step's scroll taking over from the last. The first repeat comes within Silverdash's hub's 400 ms edge
//   cooldown, as its comment says a held D-pad stops at a shelf's end.
// - A stick's moved on each poll while it's off centre past the dead zone, and once as it comes back. TileGrid makes
//   its own repeats from these.
// - A trigger's moved when its position changes.
//
// The state comes from the console's controllers (ReadController: XAM's XamInputGetState, P/Invoked by ordinal as
// Guide.cs's calls are) or from code, such as a bench's scripted input.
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
    /// <summary>
    /// The controller the button is on, 0 to 3 (the quadrant of its ring of light, top left first), as the Silverlight
    /// runtime's <c>PlayerIndex</c> gave it; -1 for an event raised by code rather than read from a controller. It
    /// can be given to <see cref="Adk360.Platform.Guide.ShowKeyboardAsync"/> as its <c>userIndex</c>, -1 meaning the
    /// first signed-in profile's controller there.
    /// </summary>
    public int UserIndex { get; init; } = -1;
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
    /// <summary>
    /// The controller the stick is on, 0 to 3; -1 for an event raised by code (<see cref="GamePadButtonEventArgs.UserIndex"/>).
    /// </summary>
    public int UserIndex { get; init; } = -1;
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
    /// <summary>
    /// The controller the trigger is on, 0 to 3; -1 for an event raised by code (<see cref="GamePadButtonEventArgs.UserIndex"/>).
    /// </summary>
    public int UserIndex { get; init; } = -1;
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
/// <see cref="GamePadInput.ReadController(int, out GamePadState)"/> fills it in; a bench or a test can make one to script input.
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
/// element. <see cref="Adk360.Platform.XboxApp"/> runs one for each of the four controllers itself
/// (<see cref="GamePadInputs"/>); an app makes its own only to raise events from states of its own, such as a bench's
/// scripted input.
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

    /// <summary>
    /// Makes one for events raised by code: their <c>UserIndex</c> is -1.
    /// </summary>
    public GamePadInput() : this(-1)
    {
    }

    /// <summary>
    /// Makes one for a controller's states: the events it raises carry <paramref name="userIndex"/> as their
    /// <c>UserIndex</c>.
    /// </summary>
    /// <param name="userIndex">The controller, 0 to 3, or -1 for states that don't come from one.</param>
    public GamePadInput(int userIndex)
    {
        UserIndex = userIndex;
    }

    /// <summary>
    /// The controller whose states this is given, 0 to 3, which its events carry; -1 for states made by code.
    /// </summary>
    public int UserIndex { get; }

    // The buttons held in the last state given, for GamePadInputs to tell a new press.
    internal int LastButtons => last.Buttons;

    // Whether the last state given was at rest: no button held, the sticks centred and the triggers let go.
    internal bool AtRest => last.Buttons == 0 && !leftOff && !rightOff && leftTrigger == 0 && rightTrigger == 0;

    // XAM's controller state (xsdk:include/xsdk/kernel.h INPUT_STATE), in the console's byte order like everything the
    // runtime marshals.
    [StructLayout(LayoutKind.Sequential)]
    struct InputState
    {
        public uint PacketNumber;
        public ushort Buttons;
        public byte LeftTrigger, RightTrigger;
        public short LeftX, LeftY, RightX, RightY;
    }

    // xam.xex's XamInputGetState, by ordinal (xsdk:imports/imports.txt, 0x191): ERROR_SUCCESS (0) when the controller
    // is read, ERROR_DEVICE_NOT_CONNECTED when there's none in that slot.
    [DllImport("xam.xex", EntryPoint = "#401")] static extern unsafe uint XamInputGetState(uint userIndex, uint flags, InputState* state);

    // Whether the console's controllers can be read: false off the console (a PC build of an app), where there's no
    // xam.xex.
    static bool noController;

    /// <summary>
    /// Reads controller 0's state now: <see cref="ReadController(int, out GamePadState)"/> for the controller in the
    /// first slot.
    /// </summary>
    /// <param name="state">The state read; all zeros when there's none.</param>
    /// <returns>False when the controller isn't connected, and off the console (a PC build of an app).</returns>
    public static bool ReadController(out GamePadState state) => ReadController(0, out state);

    /// <summary>
    /// Reads a controller's state now.
    /// </summary>
    /// <param name="userIndex">The controller, 0 to 3 (the quadrant of its ring of light, top left first).</param>
    /// <param name="state">The state read; all zeros when there's none.</param>
    /// <returns>False when no controller is connected in that slot, for an index outside 0 to 3, and off the console
    /// (a PC build of an app).</returns>
    public static unsafe bool ReadController(int userIndex, out GamePadState state)
    {
        state = default;
        if (noController || (uint)userIndex > 3)
            return false;
        InputState raw;
        try
        {
            if (XamInputGetState((uint)userIndex, 0, &raw) != 0)
                return false;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            // Once: expected off the console, a fault on it.
            Console.WriteLine($"GamePadInput: the controllers can't be read here ({e.GetType().Name})");
            noController = true;
            return false;
        }
        state = new GamePadState
        {
            Buttons = raw.Buttons, LeftTrigger = raw.LeftTrigger, RightTrigger = raw.RightTrigger,
            LeftX = raw.LeftX, LeftY = raw.LeftY, RightX = raw.RightX, RightY = raw.RightY,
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
                Raise(window, new GamePadButtonEventArgs(GamePad.ButtonUpEvent, button, false) { UserIndex = UserIndex });
                if (bit == repeatBit)
                    repeatBit = 0;
            }
            if ((pressed & bit) != 0)
            {
                ButtonsDown++;
                Raise(window, new GamePadButtonEventArgs(GamePad.ButtonDownEvent, button, false) { UserIndex = UserIndex });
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
                    Raise(window, new GamePadButtonEventArgs(GamePad.ButtonDownEvent, button, true) { UserIndex = UserIndex });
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
        Raise(window, new GamePadThumbStickMovedEventArgs(side, now ? x : 0, now ? y : 0) { UserIndex = UserIndex });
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
        Raise(window, new GamePadTriggerMovedEventArgs(side, position) { UserIndex = UserIndex });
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

/// <summary>
/// The four controllers' input, as <see cref="Adk360.Platform.XboxApp"/> reads it once a frame: a
/// <see cref="GamePadInput"/> for each, so any controller drives the app, as on the Silverlight runtime, and each
/// event says which one it came from (<see cref="GamePadButtonEventArgs.UserIndex"/>). While the Guide or one of XAM's
/// dialogs is up a controller's input is XAM's, and none of it reaches the app until every button on that controller is
/// let go after it closes; BACK and START held together for a second on one controller ask the app to end.
/// </summary>
public sealed class GamePadInputs
{
    /// <summary>
    /// How many controllers the console takes: 4.
    /// </summary>
    public const int Count = 4;

    const int Chord = GamePadState.Back | GamePadState.Start, ChordMs = 1000;

    readonly GamePadInput[] inputs = { new(0), new(1), new(2), new(3) };
    // Whether each controller's input is XAM's: from the Guide opening until every button on it is let go after it
    // closes.
    readonly bool[] held = new bool[Count];
    // When each controller started holding BACK and START, or -1.
    readonly long[] chordSince = { -1, -1, -1, -1 };

    /// <summary>
    /// Which controller drives the app: -1 (the default) any of the four, 0 to 3 only that one, the others not read.
    /// A controller left out while it holds a button, a stick or a trigger is let go: its ups and its sticks' and
    /// triggers' returns are raised at the next <see cref="Poll"/>. <see cref="Adk360.Platform.XboxApp.GamePadUserIndex"/>
    /// sets it for the app's own.
    /// </summary>
    public int UserIndex { get; set; } = -1;

    /// <summary>
    /// The controller that last pressed a button the app was given, 0 to 3; -1 before the first press.
    /// </summary>
    public int LastUserIndex { get; private set; } = -1;

    /// <summary>
    /// A controller's <see cref="GamePadInput"/>, for its counts.
    /// </summary>
    /// <param name="userIndex">The controller, 0 to 3.</param>
    public GamePadInput this[int userIndex] => inputs[userIndex];

    /// <summary>
    /// Whether a controller's input is XAM's: from the Guide opening until every button on it is let go after it closes.
    /// </summary>
    /// <param name="userIndex">The controller, 0 to 3.</param>
    public bool IsHeld(int userIndex) => held[userIndex];

    /// <summary>
    /// Reads the controllers <see cref="UserIndex"/> picks (<see cref="GamePadInput.ReadController(int, out GamePadState)"/>)
    /// and raises their events on the window's focused element. Call it once a frame.
    /// </summary>
    /// <param name="window">The window whose focused element takes the events.</param>
    /// <param name="nowMs">A clock in milliseconds, which times the D-pad's repeats and the BACK and START hold.</param>
    /// <param name="guideVisible">Whether the Guide or one of XAM's dialogs is up (<see cref="Adk360.Platform.Guide.IsVisible"/>).</param>
    /// <returns>True when BACK and START have been held together on one controller for a second.</returns>
    public bool Poll(TopLevel window, long nowMs, bool guideVisible)
    {
        bool chord = false;
        for (int user = 0; user < Count; user++)
        {
            if (UserIndex >= 0 && user != UserIndex)
            {
                // Left out: let go of what it held, once, so no press or stick is left held in the app.
                if (!inputs[user].AtRest)
                    inputs[user].Update(default, window, nowMs);
                chordSince[user] = -1;
                continue;
            }
            bool connected = GamePadInput.ReadController(user, out GamePadState state);
            chord |= Update(user, connected, state, window, nowMs, guideVisible);
        }
        return chord;
    }

    /// <summary>
    /// Takes one controller's state for this frame, read or scripted, and raises its events on the window's focused
    /// element unless the controller's input is XAM's (<see cref="IsHeld"/>). <see cref="Poll"/> calls it for each
    /// controller it reads.
    /// </summary>
    /// <param name="userIndex">The controller, 0 to 3.</param>
    /// <param name="connected">Whether the controller was read; when false, <paramref name="state"/> is ignored.</param>
    /// <param name="state">The controller's state now.</param>
    /// <param name="window">The window whose focused element takes the events.</param>
    /// <param name="nowMs">A clock in milliseconds, which times the D-pad's repeats and the BACK and START hold.</param>
    /// <param name="guideVisible">Whether the Guide or one of XAM's dialogs is up.</param>
    /// <returns>True when BACK and START have been held together on this controller for a second.</returns>
    public bool Update(int userIndex, bool connected, in GamePadState state, TopLevel window, long nowMs, bool guideVisible)
    {
        if (guideVisible)
            held[userIndex] = true;
        if (!connected)
        {
            // Unplugged or switched off with something held: let go of it, once, so no press is left held in the app.
            if (!held[userIndex] && !inputs[userIndex].AtRest)
                inputs[userIndex].Update(default, window, nowMs);
            chordSince[userIndex] = -1;
            return false;
        }
        if (held[userIndex] && !guideVisible && (state.Buttons & ~GamePadState.Guide) == 0)
            held[userIndex] = false;
        if (!held[userIndex])
        {
            GamePadInput input = inputs[userIndex];
            // Before the events, so a handler of the press sees it.
            if ((state.Buttons & ~input.LastButtons) != 0)
                LastUserIndex = userIndex;
            input.Update(state, window, nowMs);
        }
        // Not while the controller is XAM's: in its keyboard BACK and START are editing keys.
        if (held[userIndex] || (state.Buttons & Chord) != Chord)
        {
            chordSince[userIndex] = -1;
            return false;
        }
        if (chordSince[userIndex] < 0)
            chordSince[userIndex] = nowMs;
        return nowMs - chordSince[userIndex] >= ChordMs;
    }
}
