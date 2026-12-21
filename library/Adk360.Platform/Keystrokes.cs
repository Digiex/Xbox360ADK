// The console's other input, which XAM gives as keystrokes rather than as a controller's state: the media remote, USB
// keyboards and the chatpads on the controllers. GamePadInputs.Poll takes them once a frame and KeystrokeInput turns
// them into events:
// - A key, on a USB keyboard or a chatpad, goes the way it does in an Avalonia app on a PC: KeyDown (after the window's
//   key bindings), TextInput with the character when nothing handled the key, and KeyUp, on the focused element. So a
//   TextBox types, Tab moves the focus and Enter clicks a Button with no code of the app's. XAM gives the character, so
//   Shift, Caps Lock, AltGr, the chatpad's coloured keys and the keyboard's layout are already in it, and it repeats a
//   held key (after 400 ms, then every 100 ms).
// - A key nothing handled then acts as the controller's button, as keys do in the console's own UI: the arrows are the
//   D-pad, Enter and Space A, Esc and Backspace B, Page Up and Page Down the left and right triggers. The buttons it
//   gives no key are F1 to F8: X, Y, LB, RB, START, BACK and the two sticks; function keys, as letters would clash
//   with typing. An app written for a controller is driven by a keyboard that way. Its D-pad directions repeat as the
//   D-pad's do, not as the key.
// - The remote's buttons that a controller has too raise GamePad's button events (OK is A, Back is B, channel up and
//   down the triggers), its digits are keys, and its media buttons raise GamePad.MediaCommandEvent. One nothing
//   handled acts as a button too: the remote has no shoulders, START or BACK, so Previous and Next, Info and Menu are
//   those.
//
// XAM also gives the controllers' own buttons as keystrokes to a title that asks for them. Read never asks, so a press
// doesn't come twice: once from the controller's state and once from here.
//
// While the Guide or one of XAM's dialogs is up XAM gives a title no keystrokes, and none is passed on.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Raw;

namespace Adk360.Input;

/// <summary>
/// A key or a button going down, repeating or coming up on the media remote, a USB keyboard or a chatpad, as XAM gives
/// it. <see cref="GamePadInputs.Update(in Keystroke, TopLevel, long, bool)"/> turns it into events; a test can make one
/// to script typing.
/// </summary>
public readonly struct Keystroke
{
    /// <summary>
    /// The bits of <see cref="Flags"/>. <see cref="Down"/>: the key went down, with <see cref="Repeat"/> when it's
    /// held and this is a repeat; <see cref="Up"/>: it came up; <see cref="Shift"/> to <see cref="NumLock"/>: the keys
    /// held and the locks on; <see cref="Remote"/>: it's the media remote's.
    /// </summary>
    public const int Down = 0x0001, Up = 0x0002, Repeat = 0x0004, Shift = 0x0008, Control = 0x0010, Alt = 0x0020,
        AltGr = 0x0040, CapsLock = 0x0080, NumLock = 0x0100, Remote = 0x8000;

    /// <summary>
    /// Makes a keystroke.
    /// </summary>
    /// <param name="key">The key, as a Windows virtual-key code, or one of XAM's own from 0x5800 up for the buttons
    /// of a remote.</param>
    /// <param name="character">The character the key types, or 0.</param>
    /// <param name="flags">The flags: <see cref="Down"/>, <see cref="Up"/> and the others.</param>
    /// <param name="code">The key's USB usage code or the remote's button's infrared code, or 0 when it isn't known.</param>
    /// <param name="userIndex">The controller it's from, 0 to 3.</param>
    /// <param name="isChatpad">Whether it's from that controller's chatpad.</param>
    public Keystroke(int key, char character, int flags, int code = 0, int userIndex = 0, bool isChatpad = false)
    {
        Key = key;
        Character = character;
        Flags = flags;
        Code = code;
        UserIndex = userIndex;
        IsChatpad = isChatpad;
    }

    /// <summary>
    /// The key, as a Windows virtual-key code, or one of XAM's own from 0x5800 up for the buttons of a remote.
    /// </summary>
    public int Key { get; }
    /// <summary>
    /// The character the key types with the keys and locks held, in the keyboard's layout; 0 when it types none.
    /// </summary>
    public char Character { get; }
    /// <summary>
    /// The flags, as the bits of the constants (<see cref="Down"/>, <see cref="Up"/> and the others).
    /// </summary>
    public int Flags { get; }
    /// <summary>
    /// The key's USB usage code, which says where it is on the keyboard, or a remote's button's infrared code; 0 when it
    /// isn't known.
    /// </summary>
    public int Code { get; }
    /// <summary>
    /// The controller the keystroke is from, 0 to 3: the one the chatpad is on. A USB keyboard and the remote belong
    /// to none, and carry the one they were read for.
    /// </summary>
    public int UserIndex { get; }
    /// <summary>
    /// Whether the keystroke is known to be from the chatpad on controller <see cref="UserIndex"/>. A chatpad on the
    /// controller the keystrokes are read for can't be told from a USB keyboard, and this is false.
    /// </summary>
    public bool IsChatpad { get; }
}

// Turns keystrokes into events. One for the app: the remote, the keyboards and the chatpads share what's held, as XAM
// repeats only the last key pressed.
sealed class KeystrokeInput
{
    // XAM's keystroke (8 bytes), and what's asked for: the keyboards and chatpads (2) and the remote (4) of any user,
    // not the controllers' own buttons (1).
    [StructLayout(LayoutKind.Sequential)]
    struct RawKeystroke
    {
        public ushort Key, Character, Flags;
        public byte User, Code;
    }
    const uint AskFor = 0x40000006;

    // xam.xex's XamInputGetKeystrokeEx, by ordinal: 0 with a keystroke, another code when there's none.
    [DllImport("xam.xex", EntryPoint = "#408")] static extern unsafe uint XamInputGetKeystrokeEx(uint* userIndex, uint flags, RawKeystroke* stroke);
    static bool noXam;

    /// <summary>
    /// Takes the next keystroke, if there is one. A USB keyboard's and the remote's are given as <paramref name="user"/>'s.
    /// </summary>
    public static unsafe bool Read(int user, out Keystroke stroke)
    {
        stroke = default;
        if (noXam)
            return false;
        RawKeystroke raw = default;
        uint from = (uint)user;
        try
        {
            if (XamInputGetKeystrokeEx(&from, AskFor, &raw) != 0)
                return false;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            // Once: expected off the console, a fault on it.
            Console.WriteLine($"KeystrokeInput: no keystrokes here ({e.GetType().Name})");
            noXam = true;
            return false;
        }
        int owner = raw.User <= 3 ? raw.User : user;
        stroke = new Keystroke(raw.Key, (char)raw.Character, raw.Flags, raw.Code, owner, owner != user);
        return true;
    }

    // XAM's own codes for a controller's buttons, as the remote's buttons have them.
    static readonly Dictionary<int, GamePadButton> remoteButtons = new()
    {
        [0x5800] = GamePadButton.A, [0x5801] = GamePadButton.B, [0x5802] = GamePadButton.X, [0x5803] = GamePadButton.Y,
        [0x5810] = GamePadButton.DPadUp, [0x5811] = GamePadButton.DPadDown, [0x5812] = GamePadButton.DPadLeft,
        [0x5813] = GamePadButton.DPadRight,
        // OK and Back: the console gives them as START and BACK, and takes them as A and B.
        [0x5814] = GamePadButton.A, [0x5815] = GamePadButton.B,
        // The colour buttons some Media Center remotes have (red, green, yellow, blue), as the controller's colours. Its
        // channel up and down, Live TV and Guide come as A, X, B and Y from the console itself.
        [0x588B] = GamePadButton.B, [0x588C] = GamePadButton.A, [0x588D] = GamePadButton.Y, [0x588E] = GamePadButton.X,
    };
    const int RemoteLeftTrigger = 0x5806, RemoteRightTrigger = 0x5807;

    static readonly Dictionary<int, MediaCommand> remoteCommands = new()
    {
        [0xFA] = MediaCommand.Play, [0x13] = MediaCommand.Pause, [0x5876] = MediaCommand.Stop, [0x5877] = MediaCommand.Record,
        [0x5878] = MediaCommand.FastForward, [0x5879] = MediaCommand.Rewind, [0x587A] = MediaCommand.Next,
        [0x587B] = MediaCommand.Previous, [0x587C] = MediaCommand.Info, [0x5870] = MediaCommand.Menu,
        [0x5871] = MediaCommand.Angle, [0x5872] = MediaCommand.Audio, [0x5873] = MediaCommand.Subtitle,
        [0x5875] = MediaCommand.Display, [0x5887] = MediaCommand.Title, [0xAF] = MediaCommand.VolumeUp,
        [0xAE] = MediaCommand.VolumeDown, [0xAD] = MediaCommand.Mute,
    };

    static readonly Dictionary<int, MediaCommand> keyCommands = new()
    {
        [0xAD] = MediaCommand.Mute, [0xAE] = MediaCommand.VolumeDown, [0xAF] = MediaCommand.VolumeUp,
        [0xB0] = MediaCommand.Next, [0xB1] = MediaCommand.Previous, [0xB2] = MediaCommand.Stop, [0xB3] = MediaCommand.PlayPause,
        [0xFA] = MediaCommand.Play,
    };

    // A key acting as a button is let go of when no repeat has come for this long: a keyboard unplugged with the key
    // down gives no up. XAM's first repeat comes after 400 ms.
    const int LostKeyMs = 1000;

    // The keyboard's key that's acting as a controller's button, through a GamePadInput of its own so that its repeats
    // are the D-pad's; 0 when none is.
    readonly GamePadInput pad = new();
    int actingKey;
    GamePadState acting;
    long actingSince;
    // The keys down, a bit for each virtual-key code: an up or a repeat of a key whose press the app wasn't given (the
    // Guide had it) isn't passed on.
    readonly uint[] down = new uint[8];
    // The remote's button that's down, as the controller's.
    GamePadButton? remoteButton;
    int remoteUser;

    bool IsDown(int key) => (down[key >> 5] & 1u << (key & 31)) != 0;

    /// <summary>
    /// Raises a keystroke's events, as controller <paramref name="user"/>'s.
    /// </summary>
    public void Update(in Keystroke stroke, TopLevel window, long nowMs, int user)
    {
        if ((stroke.Flags & Keystroke.Remote) != 0 && Remote(stroke, window, user))
            return;
        // XAM's own codes without the remote's flag are a controller's buttons, which come as its state, and the
        // chatpad's coloured keys, whose characters come with the letters.
        if (stroke.Key is > 0 and < 0xFF)
            Key(stroke, window, nowMs, user);
    }

    /// <summary>
    /// Once a frame: the repeats of a key acting as a D-pad direction.
    /// </summary>
    public void Frame(TopLevel window, long nowMs)
    {
        if (actingKey == 0)
            return;
        // On a PC a key held stops repeating when another is pressed, and always comes up: the window losing the
        // keyboard lets go of it too (Release).
        if (nowMs - actingSince > LostKeyMs && !Adk360.Platform.XboxApp.IsDesktop)
            LetGo(window, nowMs);
        else
            pad.Update(acting, window, nowMs);
    }

    /// <summary>
    /// Lets go of everything, as the Guide takes the input.
    /// </summary>
    public void Release(TopLevel window, long nowMs)
    {
        // No KeyUp for the keys that are down: to a Button, Space coming up is a click.
        Array.Clear(down);
        LetGo(window, nowMs);
        LetGoRemote(window);
    }

    void LetGo(TopLevel window, long nowMs)
    {
        if (actingKey == 0)
            return;
        actingKey = 0;
        acting = default;
        pad.Update(default, window, nowMs);
    }

    void LetGoRemote(TopLevel window)
    {
        if (remoteButton is not GamePadButton button)
            return;
        remoteButton = null;
        GamePadInput.Raise(window, new GamePadButtonEventArgs(GamePad.ButtonUpEvent, button, false) { UserIndex = remoteUser });
    }

    // One of the remote's buttons that isn't a key; false for one that is (a digit, Clear, Enter). XAM hears that a
    // button came up only from 150 ms without its signal, so the D-pad's fast repeats would run on past it: the
    // repeats are the ones XAM makes, after 400 ms and then every 150 ms.
    bool Remote(in Keystroke stroke, TopLevel window, int user)
    {
        bool isDown = (stroke.Flags & Keystroke.Down) != 0, repeat = (stroke.Flags & Keystroke.Repeat) != 0;
        if (remoteButtons.TryGetValue(stroke.Key, out GamePadButton button))
        {
            if (!isDown)
            {
                if (remoteButton == button)
                    LetGoRemote(window);
            }
            else if (!repeat)
            {
                LetGoRemote(window);
                (remoteButton, remoteUser) = (button, user);
                GamePadInput.Raise(window, new GamePadButtonEventArgs(GamePad.ButtonDownEvent, button, false) { UserIndex = user });
            }
            else if (remoteButton == button && button is GamePadButton.DPadUp or GamePadButton.DPadDown or GamePadButton.DPadLeft or GamePadButton.DPadRight)
                GamePadInput.Raise(window, new GamePadButtonEventArgs(GamePad.ButtonDownEvent, button, true) { UserIndex = user });
            return true;
        }
        if (stroke.Key is RemoteLeftTrigger or RemoteRightTrigger)
        {
            // The Xbox remote's channel up and down: a trigger pulled and let go at once, and again for each repeat, so a
            // grid pages once
            // for each.
            if (isDown)
            {
                GamePadSide side = stroke.Key == RemoteLeftTrigger ? GamePadSide.Left : GamePadSide.Right;
                GamePadInput.Raise(window, new GamePadTriggerMovedEventArgs(side, 1) { UserIndex = user });
                GamePadInput.Raise(window, new GamePadTriggerMovedEventArgs(side, 0) { UserIndex = user });
            }
            return true;
        }
        if (remoteCommands.TryGetValue(stroke.Key, out MediaCommand command))
        {
            if (isDown)
                Command(command, repeat, window, user);
            return true;
        }
        return stroke.Key > 0xFF;
    }

    void Key(in Keystroke stroke, TopLevel window, long nowMs, int user)
    {
        int key = Distinct(stroke);
        uint bit = 1u << (key & 31);
        bool repeat = (stroke.Flags & Keystroke.Repeat) != 0;
        char character = stroke.Character;
        // The remote's digits are the keys of that code.
        if (character == 0 && (stroke.Flags & Keystroke.Remote) != 0 && key is >= '0' and <= '9')
            character = (char)key;
        Key named = key < keys.Length ? keys[key] : Avalonia.Input.Key.None;
        PhysicalKey physical = Physical(stroke, key);
        string symbol = character != 0 ? character.ToString() : null;
        if ((stroke.Flags & Keystroke.Down) == 0)
        {
            if (!IsDown(key))
                return;
            down[key >> 5] &= ~bit;
            Send(window, RawKeyEventType.KeyUp, named, Modifiers(stroke), physical, symbol);
            if (key == actingKey)
                LetGo(window, nowMs);
            return;
        }
        if (repeat && !IsDown(key))
            return;
        down[key >> 5] |= bit;
        RawInputModifiers modifiers = Modifiers(stroke);
        bool handled = Send(window, RawKeyEventType.KeyDown, named, modifiers, physical, symbol);
        // As Windows does: a key held with Ctrl or Alt is a command, not text, but AltGr (both at once) types.
        bool types = character >= ' ' && character != 0x7F && (modifiers & RawInputModifiers.Meta) == 0 &&
            ((modifiers & (RawInputModifiers.Control | RawInputModifiers.Alt)) == 0 || (stroke.Flags & Keystroke.AltGr) != 0);
        if (!handled && types)
            handled = Send(window, symbol);
        if (key is >= 0xA0 and <= 0xA5)
            return;
        Act(key, repeat, handled, modifiers, window, nowMs, user);
    }

    // What a key does past its own events: nothing when they were handled, else the button it stands for. Whether it
    // did something.
    bool Act(int key, bool repeat, bool handled, RawInputModifiers modifiers, TopLevel window, long nowMs, int user)
    {
        if (!repeat)
            LetGo(window, nowMs);
        else if (key == actingKey)
        {
            // Handled now, as the focus has moved: it isn't a button any more.
            if (handled)
                LetGo(window, nowMs);
            actingSince = nowMs;
            return true;
        }
        if (handled)
            return false;
        if (keyCommands.TryGetValue(key, out MediaCommand command))
        {
            Command(command, repeat, window, user);
            return true;
        }
        // A repeat of a key that was handled until now (the caret at the end of a text box) isn't a press.
        if (repeat || (modifiers & ~RawInputModifiers.Shift) != 0 || !Acts(key, out GamePadState state))
            return false;
        pad.UserIndex = user;
        (actingKey, acting, actingSince) = (key, state, nowMs);
        pad.Update(state, window, nowMs);
        return true;
    }

    // A key on a PC, by Avalonia's name for it: its own events have been.
    public bool DesktopDown(Key named, KeyModifiers modifiers, bool handled, TopLevel window, long nowMs, int user)
    {
        int key = Array.IndexOf(keys, named);
        if (key <= 0 || key is >= 0xA0 and <= 0xA5)
            return false;
        bool repeat = IsDown(key);
        down[key >> 5] |= 1u << (key & 31);
        return Act(key, repeat, handled, (RawInputModifiers)modifiers, window, nowMs, user);
    }

    public void DesktopUp(Key named, TopLevel window, long nowMs)
    {
        int key = Array.IndexOf(keys, named);
        if (key <= 0)
            return;
        down[key >> 5] &= ~(1u << (key & 31));
        if (key == actingKey)
            LetGo(window, nowMs);
    }

    // A media button: its event, then the controller's button that does the nearest thing when nothing handled it.
    static void Command(MediaCommand command, bool repeat, TopLevel window, int user)
    {
        var args = new GamePadMediaCommandEventArgs(command, repeat) { UserIndex = user };
        GamePadInput.Raise(window, args);
        if (args.Handled)
            return;
        if (command is MediaCommand.FastForward or MediaCommand.Rewind)
        {
            GamePadSide side = command == MediaCommand.Rewind ? GamePadSide.Left : GamePadSide.Right;
            GamePadInput.Raise(window, new GamePadTriggerMovedEventArgs(side, 1) { UserIndex = user });
            GamePadInput.Raise(window, new GamePadTriggerMovedEventArgs(side, 0) { UserIndex = user });
            return;
        }
        GamePadButton? button = command switch
        {
            MediaCommand.Play or MediaCommand.PlayPause => GamePadButton.A,
            MediaCommand.Previous => GamePadButton.LeftShoulder,
            MediaCommand.Next => GamePadButton.RightShoulder,
            MediaCommand.Info or MediaCommand.Display => GamePadButton.Start,
            MediaCommand.Menu => GamePadButton.Back,
            _ => null,
        };
        // Held, only the two that move along repeat.
        if (button is not GamePadButton pressed || (repeat && command is not (MediaCommand.Previous or MediaCommand.Next)))
            return;
        GamePadInput.Raise(window, new GamePadButtonEventArgs(GamePad.ButtonDownEvent, pressed, false) { UserIndex = user });
        GamePadInput.Raise(window, new GamePadButtonEventArgs(GamePad.ButtonUpEvent, pressed, false) { UserIndex = user });
    }

    // The controller's button a key acts as, as the console's own UI takes it, and the function keys for the buttons
    // it has no key for. ButtonGlyph.KeyOf (Adk360.Controls) names them for the legends.
    static bool Acts(int key, out GamePadState state)
    {
        state = default;
        switch (key)
        {
            case 0x25: state.Buttons = GamePadState.DPadLeft; return true;
            case 0x26: state.Buttons = GamePadState.DPadUp; return true;
            case 0x27: state.Buttons = GamePadState.DPadRight; return true;
            case 0x28: state.Buttons = GamePadState.DPadDown; return true;
            case 0x0D or 0x20: state.Buttons = GamePadState.A; return true;
            case 0x1B or 0x08: state.Buttons = GamePadState.B; return true;
            case 0x21: state.LeftTrigger = 255; return true;
            case 0x22: state.RightTrigger = 255; return true;
            case 0x70: state.Buttons = GamePadState.X; return true;
            case 0x71: state.Buttons = GamePadState.Y; return true;
            case 0x72: state.Buttons = GamePadState.LeftShoulder; return true;
            case 0x73: state.Buttons = GamePadState.RightShoulder; return true;
            case 0x74: state.Buttons = GamePadState.Start; return true;
            // The Menu key too: BACK is mostly an options button.
            case 0x75 or 0x5D: state.Buttons = GamePadState.Back; return true;
            case 0x76: state.Buttons = GamePadState.LeftThumb; return true;
            case 0x77: state.Buttons = GamePadState.RightThumb; return true;
            default: return false;
        }
    }

    // A key's code with the left and right Shift, Ctrl and Alt told apart, and the number pad's keys as the arrows and
    // the others they are with Num Lock off.
    static int Distinct(in Keystroke stroke)
    {
        bool right = stroke.Code is >= 0xE4 and <= 0xE7;
        switch (stroke.Key)
        {
            case 0x10: return right ? 0xA1 : 0xA0;
            case 0x11: return right ? 0xA3 : 0xA2;
            case 0x12: return right ? 0xA5 : 0xA4;
            case >= 0x60 and <= 0x69 when stroke.Character == 0 && (stroke.Flags & Keystroke.NumLock) == 0:
                return numberPad[stroke.Key - 0x60];
            case 0x6E when stroke.Character == 0 && (stroke.Flags & Keystroke.NumLock) == 0: return 0x2E;
            default: return stroke.Key;
        }
    }

    static readonly byte[] numberPad = { 0x2D, 0x23, 0x28, 0x22, 0x25, 0x0C, 0x27, 0x24, 0x26, 0x21 };

    RawInputModifiers Modifiers(in Keystroke stroke)
    {
        RawInputModifiers modifiers = RawInputModifiers.None;
        if ((stroke.Flags & Keystroke.Shift) != 0 || IsDown(0xA0) || IsDown(0xA1))
            modifiers |= RawInputModifiers.Shift;
        if ((stroke.Flags & (Keystroke.Control | Keystroke.AltGr)) != 0 || IsDown(0xA2) || IsDown(0xA3))
            modifiers |= RawInputModifiers.Control;
        if ((stroke.Flags & (Keystroke.Alt | Keystroke.AltGr)) != 0 || IsDown(0xA4) || IsDown(0xA5))
            modifiers |= RawInputModifiers.Alt;
        if (IsDown(0x5B) || IsDown(0x5C))
            modifiers |= RawInputModifiers.Meta;
        return modifiers;
    }

    static bool Send(TopLevel window, RawKeyEventType type, Key key, RawInputModifiers modifiers, PhysicalKey physical, string symbol)
    {
        try
        {
            return window != null && Adk360.Platform.XsdkPlatform.Window is Adk360.Platform.XsdkWindowImpl impl && impl.SendKey(type, key, modifiers, physical, symbol);
        }
        catch (Exception e)
        {
            // Taken as handled: the key isn't to do a second thing too.
            Adk360.Platform.XboxApp.OfferToDispatcher(e);
            return true;
        }
    }

    static bool Send(TopLevel window, string text)
    {
        try
        {
            return window != null && Adk360.Platform.XsdkPlatform.Window is Adk360.Platform.XsdkWindowImpl impl && impl.SendText(text);
        }
        catch (Exception e)
        {
            Adk360.Platform.XboxApp.OfferToDispatcher(e);
            return true;
        }
    }

    // Avalonia's keys by virtual-key code.
    static readonly Key[] keys = MakeKeys();

    static Key[] MakeKeys()
    {
        var made = new Key[0x100];
        void Run(int from, int count, Key first)
        {
            for (int i = 0; i < count; i++)
                made[from + i] = first + i;
        }
        Run(0x30, 10, Avalonia.Input.Key.D0);
        Run(0x41, 26, Avalonia.Input.Key.A);
        Run(0x60, 10, Avalonia.Input.Key.NumPad0);
        Run(0x70, 24, Avalonia.Input.Key.F1);
        foreach ((int code, Key key) in new[]
        {
            (0x08, Avalonia.Input.Key.Back), (0x09, Avalonia.Input.Key.Tab), (0x0C, Avalonia.Input.Key.Clear), (0x0D, Avalonia.Input.Key.Enter),
            (0x13, Avalonia.Input.Key.Pause), (0x14, Avalonia.Input.Key.CapsLock), (0x1B, Avalonia.Input.Key.Escape), (0x20, Avalonia.Input.Key.Space),
            (0x21, Avalonia.Input.Key.PageUp), (0x22, Avalonia.Input.Key.PageDown), (0x23, Avalonia.Input.Key.End), (0x24, Avalonia.Input.Key.Home),
            (0x25, Avalonia.Input.Key.Left), (0x26, Avalonia.Input.Key.Up), (0x27, Avalonia.Input.Key.Right), (0x28, Avalonia.Input.Key.Down),
            // Print Screen comes as 0x2A (Print).
            (0x2A, Avalonia.Input.Key.PrintScreen), (0x2C, Avalonia.Input.Key.PrintScreen), (0x2D, Avalonia.Input.Key.Insert), (0x2E, Avalonia.Input.Key.Delete),
            (0x5B, Avalonia.Input.Key.LWin), (0x5C, Avalonia.Input.Key.RWin), (0x5D, Avalonia.Input.Key.Apps),
            (0x6A, Avalonia.Input.Key.Multiply), (0x6B, Avalonia.Input.Key.Add), (0x6C, Avalonia.Input.Key.Separator), (0x6D, Avalonia.Input.Key.Subtract),
            (0x6E, Avalonia.Input.Key.Decimal), (0x6F, Avalonia.Input.Key.Divide), (0x90, Avalonia.Input.Key.NumLock), (0x91, Avalonia.Input.Key.Scroll),
            (0xA0, Avalonia.Input.Key.LeftShift), (0xA1, Avalonia.Input.Key.RightShift), (0xA2, Avalonia.Input.Key.LeftCtrl), (0xA3, Avalonia.Input.Key.RightCtrl),
            (0xA4, Avalonia.Input.Key.LeftAlt), (0xA5, Avalonia.Input.Key.RightAlt), (0xAD, Avalonia.Input.Key.VolumeMute), (0xAE, Avalonia.Input.Key.VolumeDown),
            (0xAF, Avalonia.Input.Key.VolumeUp), (0xB0, Avalonia.Input.Key.MediaNextTrack), (0xB1, Avalonia.Input.Key.MediaPreviousTrack),
            (0xB2, Avalonia.Input.Key.MediaStop), (0xB3, Avalonia.Input.Key.MediaPlayPause), (0xBA, Avalonia.Input.Key.OemSemicolon), (0xBB, Avalonia.Input.Key.OemPlus),
            (0xBC, Avalonia.Input.Key.OemComma), (0xBD, Avalonia.Input.Key.OemMinus), (0xBE, Avalonia.Input.Key.OemPeriod), (0xBF, Avalonia.Input.Key.Oem2),
            (0xC0, Avalonia.Input.Key.Oem3), (0xDB, Avalonia.Input.Key.Oem4), (0xDC, Avalonia.Input.Key.Oem5), (0xDD, Avalonia.Input.Key.Oem6),
            (0xDE, Avalonia.Input.Key.Oem7), (0xDF, Avalonia.Input.Key.Oem8), (0xE2, Avalonia.Input.Key.Oem102),
        })
            made[code] = key;
        return made;
    }

    // Where a key is on the keyboard, from its USB usage code. A chatpad's codes are its own, and nothing says which of
    // the two a keystroke is from, so a code is believed only where the key is the one a US keyboard has there.
    static PhysicalKey Physical(in Keystroke stroke, int key)
    {
        int code = stroke.Code;
        if ((stroke.Flags & Keystroke.Remote) != 0)
            return PhysicalKey.None;
        if (code is >= 0x04 and <= 0x1D)
            return key == 'A' + code - 0x04 ? PhysicalKey.A + (code - 0x04) : PhysicalKey.None;
        if (code is >= 0x1E and <= 0x27)
            return key == (code == 0x27 ? '0' : '1' + code - 0x1E) ? code == 0x27 ? PhysicalKey.Digit0 : PhysicalKey.Digit1 + (code - 0x1E) : PhysicalKey.None;
        if (code is >= 0x3A and <= 0x45)
            return key == 0x70 + code - 0x3A ? PhysicalKey.F1 + (code - 0x3A) : PhysicalKey.None;
        return (code, key) switch
        {
            (0x28, 0x0D) => PhysicalKey.Enter, (0x58, 0x0D) => PhysicalKey.NumPadEnter, (0x29, 0x1B) => PhysicalKey.Escape,
            (0x2A, 0x08) => PhysicalKey.Backspace, (0x2B, 0x09) => PhysicalKey.Tab, (0x2C, 0x20) => PhysicalKey.Space,
            (0x2D, 0xBD) => PhysicalKey.Minus, (0x2E, 0xBB) => PhysicalKey.Equal, (0x2F, 0xDB) => PhysicalKey.BracketLeft,
            (0x30, 0xDD) => PhysicalKey.BracketRight, (0x31, 0xDC) => PhysicalKey.Backslash, (0x33, 0xBA) => PhysicalKey.Semicolon,
            (0x34, 0xDE) => PhysicalKey.Quote, (0x35, 0xC0) => PhysicalKey.Backquote, (0x36, 0xBC) => PhysicalKey.Comma,
            (0x37, 0xBE) => PhysicalKey.Period, (0x38, 0xBF) => PhysicalKey.Slash, (0x39, 0x14) => PhysicalKey.CapsLock,
            (0x49, 0x2D) => PhysicalKey.Insert, (0x4A, 0x24) => PhysicalKey.Home, (0x4B, 0x21) => PhysicalKey.PageUp,
            (0x4C, 0x2E) => PhysicalKey.Delete, (0x4D, 0x23) => PhysicalKey.End, (0x4E, 0x22) => PhysicalKey.PageDown,
            (0x4F, 0x27) => PhysicalKey.ArrowRight, (0x50, 0x25) => PhysicalKey.ArrowLeft, (0x51, 0x28) => PhysicalKey.ArrowDown,
            (0x52, 0x26) => PhysicalKey.ArrowUp, (0xE0, 0xA2) => PhysicalKey.ControlLeft, (0xE1, 0xA0) => PhysicalKey.ShiftLeft,
            (0xE2, 0xA4) => PhysicalKey.AltLeft, (0xE3, 0x5B) => PhysicalKey.MetaLeft, (0xE4, 0xA3) => PhysicalKey.ControlRight,
            (0xE5, 0xA1) => PhysicalKey.ShiftRight, (0xE6, 0xA5) => PhysicalKey.AltRight, (0xE7, 0x5C) => PhysicalKey.MetaRight,
            _ => PhysicalKey.None,
        };
    }
}
