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
// The dead zones are the Silverlight runtime's: a stick's is round, 15000 of 32767 from the centre, a trigger's 30 of
// 255, and what's left past them is stretched to 0 to 1, so a stick just past its dead zone reads just over 0 and one
// pushed all the way reads 1.
//
// The state comes from the console's controllers (ReadController: XAM's XamInputGetState, P/Invoked by ordinal as
// Guide.cs's calls are) or from code, such as a bench's scripted input. XboxApp reads them on a thread of its own every
// 8 ms (InputPoller.cs), so a press that comes and goes between two frames isn't lost.
//
// The media remote, a USB keyboard and a controller's chatpad come as keystrokes (Keystrokes.cs): the remote's buttons
// that a controller has too raise the same events, its media buttons raise GamePad.MediaCommandEvent, and keys raise
// Avalonia's own KeyDown, KeyUp and TextInput.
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
    /// <summary>The Guide button, the Xbox logo in the middle of the controller. The button is the console's: the kit
    /// never raises an event for it.</summary>
    BigButton,
}

/// <summary>
/// What a media button asks for, as <see cref="GamePadMediaCommandEventArgs.Command"/> gives it: a button of the
/// console's media remote that a controller doesn't have, or a media key on a USB keyboard.
/// </summary>
public enum MediaCommand
{
    /// <summary>Play.</summary>
    Play,
    /// <summary>Pause.</summary>
    Pause,
    /// <summary>One key for both play and pause, as keyboards have.</summary>
    PlayPause,
    /// <summary>Stop.</summary>
    Stop,
    /// <summary>Record.</summary>
    Record,
    /// <summary>Fast forward.</summary>
    FastForward,
    /// <summary>Rewind.</summary>
    Rewind,
    /// <summary>The next track or chapter.</summary>
    Next,
    /// <summary>The previous track or chapter.</summary>
    Previous,
    /// <summary>The remote's Display button: show or hide what's playing.</summary>
    Display,
    /// <summary>The remote's Title button: a disc's title menu.</summary>
    Title,
    /// <summary>The remote's DVD Menu button.</summary>
    Menu,
    /// <summary>The remote's Info button.</summary>
    Info,
    /// <summary>The next camera angle.</summary>
    Angle,
    /// <summary>The next audio track.</summary>
    Audio,
    /// <summary>The next subtitles.</summary>
    Subtitle,
    /// <summary>Louder.</summary>
    VolumeUp,
    /// <summary>Quieter.</summary>
    VolumeDown,
    /// <summary>The sound off, or on again.</summary>
    Mute,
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
    /// can be given to <see cref="Adk360.Platform.Guide.ShowKeyboardAsync(string, string, string, int, int)"/> as its <c>userIndex</c>, -1 meaning the
    /// controller that last pressed a button there. A button of the media remote, or a USB keyboard's key that acts as
    /// one, carries the controller that last pressed a button.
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
    /// The stick's position left to right, -1 to 1, right positive; 0 when it's back inside the dead zone, which
    /// reaches 46% of the way out. The rest of the way is 0 to 1, so 0.5 here is a stick pushed 73% of the way.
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
    /// How far the trigger is pulled: 0 (let go) to 1 (pulled all the way). A light touch, up to 30 of 255, is 0,
    /// and the rest of the way is 0 to 1.
    /// </summary>
    public double Position { get; }
    /// <summary>
    /// The controller the trigger is on, 0 to 3; -1 for an event raised by code (<see cref="GamePadButtonEventArgs.UserIndex"/>).
    /// </summary>
    public int UserIndex { get; init; } = -1;
}

/// <summary>
/// The data of <see cref="GamePad.MediaCommandEvent"/>: what the media button asks for.
/// </summary>
public sealed class GamePadMediaCommandEventArgs : RoutedEventArgs
{
    /// <summary>
    /// Makes the data for a media command, such as one an app or a test raises itself.
    /// </summary>
    /// <param name="command">What the button asks for.</param>
    /// <param name="isRepeat">Whether the button is held, and this is a repeat.</param>
    public GamePadMediaCommandEventArgs(MediaCommand command, bool isRepeat = false) : base(GamePad.MediaCommandEvent)
    {
        Command = command;
        IsRepeat = isRepeat;
    }

    /// <summary>
    /// What the button asks for.
    /// </summary>
    public MediaCommand Command { get; }
    /// <summary>
    /// Whether this is a held button's repeat rather than a new press: first after 400 ms, then every 150 ms on the
    /// remote and every 100 ms on a keyboard. An app ignores them for a command that switches (play and pause, mute).
    /// </summary>
    public bool IsRepeat { get; }
    /// <summary>
    /// The controller the command is taken to be from, 0 to 3: the remote and a USB keyboard belong to none, so it's
    /// the one that last pressed a button; -1 before any has, and for an event raised by code.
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
    /// <summary>
    /// A media button pressed, on the console's media remote or a USB keyboard, and a held one's repeats
    /// (<see cref="GamePadMediaCommandEventArgs.IsRepeat"/>). The remote's buttons that a controller has too (the
    /// arrows, OK, Back, A, B, X, Y) raise <see cref="ButtonDownEvent"/> and <see cref="ButtonUpEvent"/> instead.
    /// A command no handler set <c>Handled</c> for then acts as the controller's button that does the nearest thing:
    /// Play is A, Previous and Next LB and RB, Rewind and Fast forward the left and the right trigger, Info and Display
    /// START, and Menu BACK.
    /// </summary>
    public static readonly RoutedEvent<GamePadMediaCommandEventArgs> MediaCommandEvent =
        RoutedEvent.Register<Interactive, GamePadMediaCommandEventArgs>("GamePadMediaCommand", RoutingStrategies.Bubble);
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
    // The Silverlight runtime's dead zones: 15000 of 32767 for a stick, from its centre in any direction, and 30 of 255
    // for a trigger; what's past them is stretched to 0 to 1.
    const double StickDeadZone = 15000 / 32767.0;
    const int TriggerDeadZone = 30;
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
    public int UserIndex { get; internal set; }

    // The buttons held in the last state given, for GamePadInputs to tell a new press.
    internal int LastButtons => last.Buttons;

    // Whether the last state given was at rest: no button held, the sticks centred and the triggers let go.
    internal bool AtRest => last.Buttons == 0 && !leftOff && !rightOff && leftTrigger == 0 && rightTrigger == 0;

    /// <summary>
    /// Where a stick is past its dead zone: the direction as it was, how far 0 to 1 from the dead zone's edge to all
    /// the way, and both 0 inside it.
    /// </summary>
    internal static (double X, double Y) StickPosition(int rawX, int rawY)
    {
        double x = Math.Clamp(rawX / 32767.0, -1, 1), y = Math.Clamp(rawY / 32767.0, -1, 1);
        double length = Math.Sqrt(x * x + y * y);
        if (length <= StickDeadZone)
            return (0, 0);
        // A stick pushed into a corner reaches past 1: all the way is 1 there too.
        double scale = (Math.Min(length, 1) - StickDeadZone) / (1 - StickDeadZone) / length;
        return (x * scale, y * scale);
    }

    /// <summary>
    /// How far a trigger is pulled past its dead zone, 0 to 1.
    /// </summary>
    internal static double TriggerPosition(int raw) =>
        Math.Clamp((raw - TriggerDeadZone) / (255.0 - TriggerDeadZone), 0, 1);

    /// <summary>
    /// Whether a state has nothing held: no button, the sticks and the triggers inside their dead zones.
    /// </summary>
    internal static bool IsRest(in GamePadState state) =>
        state.Buttons == 0 && state.LeftTrigger <= TriggerDeadZone && state.RightTrigger <= TriggerDeadZone &&
        StickPosition(state.LeftX, state.LeftY) == (0, 0) && StickPosition(state.RightX, state.RightY) == (0, 0);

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
        if ((uint)userIndex > 3)
            return false;
        if (Adk360.Platform.XboxApp.IsDesktop)
            return XInput.Read(userIndex, out state);
        if (noController)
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
            // The Guide button is the console's, whatever XAM says of it.
            Buttons = raw.Buttons & ~GamePadState.Guide, LeftTrigger = raw.LeftTrigger, RightTrigger = raw.RightTrigger,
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
        Stick(window, GamePadSide.Left, state.LeftX, state.LeftY, ref leftOff);
        Stick(window, GamePadSide.Right, state.RightX, state.RightY, ref rightOff);
        Trigger(window, GamePadSide.Left, state.LeftTrigger, ref leftTrigger);
        Trigger(window, GamePadSide.Right, state.RightTrigger, ref rightTrigger);
        last = state;
    }

    void Stick(TopLevel window, GamePadSide side, int rawX, int rawY, ref bool off)
    {
        (double x, double y) = StickPosition(rawX, rawY);
        bool now = x != 0 || y != 0;
        if (!now && !off)
            return;
        off = now;
        StickMoves++;
        Raise(window, new GamePadThumbStickMovedEventArgs(side, x, y) { UserIndex = UserIndex });
    }

    void Trigger(TopLevel window, GamePadSide side, int raw, ref double previous)
    {
        double position = TriggerPosition(raw);
        if (position == previous)
            return;
        previous = position;
        TriggerMoves++;
        Raise(window, new GamePadTriggerMovedEventArgs(side, position) { UserIndex = UserIndex });
    }

    // A handler's exception goes to the dispatcher, so the rest of the state's events are raised and the state is
    // kept as the last: caught by a caller, the same press would be raised again, and throw again, every frame.
    internal static void Raise(TopLevel window, RoutedEventArgs args)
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
/// The four controllers' input, as <see cref="Adk360.Platform.XboxApp"/> takes it once a frame: a
/// <see cref="GamePadInput"/> for each, so any controller drives the app, as on the Silverlight runtime, and each
/// event says which one it came from (<see cref="GamePadButtonEventArgs.UserIndex"/>); and the media remote's, USB
/// keyboard's and chatpads' keystrokes. As the Guide or one of XAM's dialogs comes up, what was held is let go in the
/// app at once; until it closes, and until everything on a controller is let go after that (buttons, sticks and
/// triggers), none of that controller's input reaches the app. BACK and START held together for a second on one
/// controller ask the app to end.
/// </summary>
public sealed class GamePadInputs
{
    /// <summary>
    /// How many controllers the console takes: 4.
    /// </summary>
    public const int Count = 4;

    const int Chord = GamePadState.Back | GamePadState.Start, ChordMs = 1000;

    readonly GamePadInput[] inputs = { new(0), new(1), new(2), new(3) };
    // Whether each controller's input is XAM's: from the Guide opening until everything on it is let go after it
    // closes.
    readonly bool[] held = new bool[Count];
    readonly bool[] connected = new bool[Count];
    // When each controller started holding BACK and START, or -1.
    readonly long[] chordSince = { -1, -1, -1, -1 };
    readonly KeystrokeInput keys = new();
    // What Source gives, copied here once a frame.
    readonly InputPoller.Entry[] entries = new InputPoller.Entry[InputPoller.Capacity];
    readonly GamePadState[] states = new GamePadState[Count];
    readonly bool[] statesConnected = new bool[Count];

    /// <summary>
    /// The thread that reads the controllers and the keystrokes between frames, or null to read them in Poll.
    /// </summary>
    internal InputPoller Source { get; set; }

    /// <summary>
    /// Which controller drives the app: -1 (the default) any of the four, 0 to 3 only that one, the others not read.
    /// A controller left out while it holds a button, a stick or a trigger is let go: its ups and its sticks' and
    /// triggers' returns are raised at the next <see cref="Poll"/>. <see cref="Adk360.Platform.XboxApp.GamePadUserIndex"/>
    /// sets it for the app's own. The media remote and a USB keyboard, which belong to no controller, always reach the
    /// app.
    /// </summary>
    public int UserIndex { get; set; } = -1;

    /// <summary>
    /// The controller that last pressed a button the app was given, or a key on its chatpad, 0 to 3; -1 before the
    /// first press.
    /// </summary>
    public int LastUserIndex { get; private set; } = -1;

    /// <summary>
    /// The controller a keystroke from no controller (the remote's, a USB keyboard's) is asked for as.
    /// </summary>
    internal int KeystrokeUser => UserIndex >= 0 ? UserIndex : Math.Max(LastUserIndex, 0);

    /// <summary>
    /// A controller's <see cref="GamePadInput"/>, for its counts.
    /// </summary>
    /// <param name="userIndex">The controller, 0 to 3.</param>
    public GamePadInput this[int userIndex] => inputs[userIndex];

    /// <summary>
    /// Whether a controller's input is XAM's: from the Guide opening until every button, stick and trigger on it is
    /// let go after it closes.
    /// </summary>
    /// <param name="userIndex">The controller, 0 to 3.</param>
    public bool IsHeld(int userIndex) => held[userIndex];

    /// <summary>
    /// Whether a controller was connected when last read.
    /// </summary>
    /// <param name="userIndex">The controller, 0 to 3.</param>
    public bool IsConnected(int userIndex) => connected[userIndex];

    /// <summary>
    /// Takes the input of the controllers <see cref="UserIndex"/> picks, and the remote's, USB keyboard's and
    /// chatpads' keystrokes, and raises their events on the window's focused element. Call it once a frame.
    /// </summary>
    /// <remarks>
    /// <see cref="Adk360.Platform.XboxApp"/> reads the input on a thread of its own every 8 ms, and this raises the
    /// events of every press and release since the last frame, in order. Called by an app with a frame loop of its own
    /// it reads the input itself, as it is now.
    /// </remarks>
    /// <param name="window">The window whose focused element takes the events.</param>
    /// <param name="nowMs">A clock in milliseconds, which times the D-pad's repeats and the BACK and START hold.</param>
    /// <param name="guideVisible">Whether the Guide or one of XAM's dialogs is up (<see cref="Adk360.Platform.Guide.IsVisible"/>).</param>
    /// <returns>True when BACK and START have been held together on one controller for a second.</returns>
    public bool Poll(TopLevel window, long nowMs, bool guideVisible)
    {
        bool chord = false;
        int count = 0;
        bool latched = Source is { Running: true };
        if (latched)
            count = Source.Take(entries, states, statesConnected);
        for (int i = 0; i < count; i++)
        {
            ref InputPoller.Entry entry = ref entries[i];
            if (entry.IsKeystroke)
                Update(entry.Stroke, window, nowMs, guideVisible);
            // While the Guide has the controller only its state now matters: a rest from before the Guide closed must
            // not let in the press that closed it.
            else if (!guideVisible && !held[entry.User] && (UserIndex < 0 || entry.User == UserIndex))
                chord |= Update(entry.User, entry.Connected, entry.State, window, nowMs, false);
        }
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
            bool read;
            GamePadState state;
            if (latched)
                (read, state) = (statesConnected[user], states[user]);
            else
                read = GamePadInput.ReadController(user, out state);
            chord |= Update(user, read, state, window, nowMs, guideVisible);
        }
        if (!latched)
        {
            for (int i = 0; i < InputPoller.StrokesAPoll && KeystrokeInput.Read(KeystrokeUser, out Keystroke stroke); i++)
                Update(stroke, window, nowMs, guideVisible);
        }
        if (guideVisible)
            keys.Release(window, nowMs);
        else
            keys.Frame(window, nowMs);
        return chord;
    }

    // On a PC (XboxApp.RunDesktop) a key's events are Avalonia's own: these take it after them, and say whether it
    // acted as a button.
    internal bool KeyDown(Avalonia.Input.Key key, Avalonia.Input.KeyModifiers modifiers, bool handled, TopLevel window, long nowMs)
    {
        LastInput.Set(InputDevice.Keyboard);
        return keys.DesktopDown(key, modifiers, handled, window, nowMs, Math.Max(LastUserIndex, 0));
    }

    internal void KeyUp(Avalonia.Input.Key key, TopLevel window, long nowMs) => keys.DesktopUp(key, window, nowMs);

    /// <summary>
    /// Takes one keystroke, read or scripted, and raises its events on the window's focused element, unless the Guide
    /// or one of XAM's dialogs is up. <see cref="Poll"/> calls it for each keystroke it reads, and times the repeats of
    /// a key acting as a D-pad direction.
    /// </summary>
    /// <param name="stroke">The keystroke.</param>
    /// <param name="window">The window whose focused element takes the events.</param>
    /// <param name="nowMs">A clock in milliseconds, the one <see cref="Poll"/> is given.</param>
    /// <param name="guideVisible">Whether the Guide or one of XAM's dialogs is up.</param>
    public void Update(in Keystroke stroke, TopLevel window, long nowMs, bool guideVisible)
    {
        if (guideVisible)
        {
            keys.Release(window, nowMs);
            return;
        }
        if (stroke.IsChatpad)
        {
            if (UserIndex >= 0 && stroke.UserIndex != UserIndex)
                return;
            if ((stroke.Flags & Keystroke.Down) != 0)
                LastUserIndex = stroke.UserIndex;
        }
        if ((stroke.Flags & Keystroke.Down) != 0)
        {
            if ((stroke.Flags & Keystroke.Remote) != 0)
                LastInput.SetRemote(stroke.Code);
            else
                LastInput.Set(stroke.IsChatpad ? InputDevice.Controller : InputDevice.Keyboard);
        }
        keys.Update(stroke, window, nowMs, stroke.IsChatpad || UserIndex >= 0 ? stroke.UserIndex : LastUserIndex);
    }

    /// <summary>
    /// Takes one controller's state, read or scripted, and raises its events on the window's focused element unless
    /// the controller's input is XAM's (<see cref="IsHeld"/>). <see cref="Poll"/> calls it for each controller.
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
        GamePadInput input = inputs[userIndex];
        this.connected[userIndex] = connected;
        if (guideVisible)
            held[userIndex] = true;
        // The Guide took it, or it was unplugged or switched off, with something held: let go of it, once, so no press
        // is left held in the app.
        if ((guideVisible || !connected) && !input.AtRest)
            input.Update(default, window, nowMs);
        if (!connected)
        {
            chordSince[userIndex] = -1;
            return false;
        }
        GamePadState given = state;
        given.Buttons &= ~GamePadState.Guide;
        if (held[userIndex] && !guideVisible && GamePadInput.IsRest(given))
            held[userIndex] = false;
        if (!held[userIndex])
        {
            // Before the events, so a handler of the press sees it.
            if ((given.Buttons & ~input.LastButtons) != 0)
                LastUserIndex = userIndex;
            // A press, or a stick or a trigger leaving its rest: not one that's held, or a worn stick that never rests
            // would take the legends back from the keyboard on each frame.
            if ((given.Buttons & ~input.LastButtons) != 0 || (input.AtRest && !GamePadInput.IsRest(given)))
                LastInput.Set(InputDevice.Controller);
            input.Update(given, window, nowMs);
        }
        // Not while the controller is XAM's: in its keyboard BACK and START are editing keys.
        if (held[userIndex] || (given.Buttons & Chord) != Chord)
        {
            chordSince[userIndex] = -1;
            return false;
        }
        if (chordSince[userIndex] < 0)
            chordSince[userIndex] = nowMs;
        return nowMs - chordSince[userIndex] >= ChordMs;
    }
}
