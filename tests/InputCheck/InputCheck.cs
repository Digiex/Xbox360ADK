// The kit's input on a PC, with the controllers' states and the keystrokes scripted: the dead zones, the presses kept
// between frames, the Guide's hold, the remote, a keyboard typing into text boxes and driving a grid, the on-screen keyboard's cases and symbols, a ScrollViewer, the animations'
// pause, the clock's time server, the languages, the crash box's texts and the fonts. No console, no Guide: what XAM itself does is checked there
// (docs/console-runs.md).
//
//     dotnet run --project tests/InputCheck [-- <a folder of fonts>]
//
// Prints a line a check, and returns the number that failed. The fonts' checks need a folder with a .ttf in it; the
// Windows fonts are used when none is given.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Adk360.Controls;
using Adk360.Input;
using Adk360.Platform;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

static class Check
{
    static int failed, passed;
    static readonly StringBuilder events = new();
    static Window window;
    static GamePadInputs pads;
    static long now;

    sealed class App : Application
    {
        public override void Initialize() => Styles.Add(new Avalonia.Themes.Simple.SimpleTheme());
    }

    // The console's input, scripted.
    sealed class Script : InputPoller.IReader
    {
        public readonly GamePadState[] States = new GamePadState[4];
        public readonly bool[] Connected = { true, true, false, false };
        public readonly Queue<Keystroke> Strokes = new();
        public int AskedFor;
        public bool ReadController(int user, out GamePadState state)
        {
            state = Connected[user] ? States[user] : default;
            return Connected[user];
        }
        public bool ReadKeystroke(int user, out Keystroke stroke)
        {
            AskedFor = user;
            return Strokes.TryDequeue(out stroke);
        }
    }

    static void Is(string what, object got, object wanted)
    {
        bool good = Equals(got, wanted);
        if (good)
            passed++;
        else
            failed++;
        Console.WriteLine($"{(good ? "ok  " : "FAIL")} {what}{(good ? "" : $": got [{got}], wanted [{wanted}]")}");
    }

    static string Events()
    {
        string text = events.ToString().Trim();
        events.Clear();
        return text;
    }

    static void Jobs()
    {
        XsdkPlatform.RunJobs();
    }

    static void Key(int vk, char c = '\0', int flags = Keystroke.Down, int code = 0)
    {
        pads.Update(new Keystroke(vk, c, flags, code), window, now, false);
    }

    static void Tap(int vk, char c = '\0', int flags = 0)
    {
        Key(vk, c, Keystroke.Down | flags);
        Key(vk, c, Keystroke.Up | flags);
    }

    static void Type(string text)
    {
        foreach (char c in text)
            Tap(char.IsLetterOrDigit(c) ? char.ToUpperInvariant(c) : c == ' ' ? 0x20 : 0xBE, c);
    }

    static int Main(string[] args)
    {
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        string fonts = args.Length > 0 ? args[0] : Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
        var later = new Dictionary<string, string>();
        string folder = PrepareFonts(fonts, later);
        AppBuilder builder = AppBuilder.Configure<App>().UseSkia().UseHarfBuzz().UseXsdk(1280, 720).LogToTextWriter(Console.Out, Avalonia.Logging.LogEventLevel.Warning);
        if (folder != null)
        {
            AppFonts.Use(builder, "Check", folder, File.Exists(Path.Combine(AppContext.BaseDirectory, folder, "arial.ttf")) && args.Length == 0 ? "Arial" : "Noto Sans", later.Keys.ToArray(), later);
            AppFonts.Preload(later.Keys.First());
        }
        builder.SetupWithoutStarting();
        window = new Window { Width = 1280, Height = 720 };
        window.AddHandler(GamePad.ButtonDownEvent, (_, e) => events.Append($"{(e.IsRepeat ? "~" : "+")}{e.Button}{(e.UserIndex >= 0 ? e.UserIndex : "")} "));
        window.AddHandler(GamePad.ButtonUpEvent, (_, e) => events.Append($"-{e.Button} "));
        window.AddHandler(GamePad.TriggerMovedEvent, (_, e) => events.Append($"{e.Side}T{e.Position:0.00} "));
        window.AddHandler(GamePad.ThumbStickMovedEvent, (_, e) => events.Append($"{e.Side}S{e.XPosition:0.00},{e.YPosition:0.00} "));
        window.AddHandler(GamePad.MediaCommandEvent, (_, e) => events.Append($"{(e.IsRepeat ? "~" : "")}{e.Command} "));
        window.Show();
        Jobs();
        pads = new GamePadInputs();

        DeadZones();
        Latch();
        GuideHold();
        Remote();
        Keyboard();
        Legends();
        Boxes();
        Grid();
        Mouse();
        FullKeyboard();
        Scrolling();
        Directions();
        Pause();
        Clock();
        Languages();
        Crash();
        Fonts(later);
        Console.WriteLine($"{passed} passed, {failed} failed");
        return failed;
    }

    static void DeadZones()
    {
        (double x, double y) = GamePadInput.StickPosition(15000, 0);
        Is("a stick at 15000 is at rest", (x, y), (0.0, 0.0));
        (x, y) = GamePadInput.StickPosition(32767, 0);
        Is("a stick all the way is 1", Math.Round(x, 6), 1.0);
        (x, y) = GamePadInput.StickPosition(-32768, -32768);
        Is("a stick in the corner is 1 long", Math.Round(Math.Sqrt(x * x + y * y), 6), 1.0);
        (x, y) = GamePadInput.StickPosition(12000, 12000);
        Is("the dead zone is round", x > 0 && Math.Abs(x - y) < 1e-9, true);
        (x, y) = GamePadInput.StickPosition((15000 + 32767) / 2, 0);
        Is("half way past it is 0.5", Math.Round(x, 2), 0.5);
        Is("a trigger at 30", GamePadInput.TriggerPosition(30), 0.0);
        Is("a trigger at 255", GamePadInput.TriggerPosition(255), 1.0);
        Is("a trigger at 143", Math.Round(GamePadInput.TriggerPosition(143), 2), 0.5);
    }

    static Script script;
    static InputPoller poller;

    static void Frame(bool guide = false, int ms = 16)
    {
        now += ms;
        pads.Poll(window, now, guide);
        Jobs();
    }

    static void Latch()
    {
        script = new Script();
        poller = new InputPoller(pads, script) { Running = true };
        pads.Source = poller;
        poller.PollOnce();
        Frame();
        script.States[1].Buttons = GamePadState.A;
        poller.PollOnce();
        script.States[1].Buttons = 0;
        poller.PollOnce();
        script.States[0].Buttons = GamePadState.X;
        poller.PollOnce();
        script.States[0].Buttons = 0;
        poller.PollOnce();
        Frame();
        Is("presses between two frames, in order", Events(), "+A1 -A +X0 -X");
        Is("the controller that pressed last", pads.LastUserIndex, 0);
        script.States[0].LeftX = 32767;
        poller.PollOnce();
        script.States[0].LeftX = 0;
        poller.PollOnce();
        Frame();
        Is("a stick's flick between two frames", Events(), "LeftS1.00,0.00 LeftS0.00,0.00");
        script.States[0].Buttons = GamePadState.Guide;
        poller.PollOnce();
        Frame();
        script.States[0].Buttons = 0;
        poller.PollOnce();
        Frame();
        Is("the Guide button raises nothing", Events(), "");
        script.States[0].Buttons = GamePadState.DPadDown;
        poller.PollOnce();
        Frame();
        for (int i = 0; i < 26; i++)
            Frame();
        script.States[0].Buttons = 0;
        poller.PollOnce();
        Frame();
        Is("a held D-pad repeats after 375 ms", Events(), "+DPadDown0 ~DPadDown0 ~DPadDown0 -DPadDown");
        for (int i = 0; i < 400; i++)
        {
            script.States[0].Buttons ^= GamePadState.B;
            poller.PollOnce();
        }
        script.States[0].Buttons = 0;
        poller.PollOnce();
        Frame();
        Events();
        Frame();
        Is("a full ring ends at the state as it is", pads[0].LastButtons, 0);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++)
        {
            poller.PollOnce();
            pads.Poll(window, now += 16, false);
        }
        Is("bytes allocated in 1000 polls and frames at rest", GC.GetAllocatedBytesForCurrentThread() - before, 0L);
        var live = new InputPoller(pads, script);
        live.Start();
        Thread.Sleep(50);
        Is("the thread runs", live.Running, true);
        live.Stop();
        Is("the thread stops", live.Running, false);
    }

    static void GuideHold()
    {
        script.States[0] = new GamePadState { Buttons = GamePadState.A, LeftX = 32767, RightTrigger = 255 };
        poller.PollOnce();
        Frame();
        Events();
        script.States[0] = default;
        Frame(guide: true);
        Is("the Guide lets go of all that's held at once", Events(), "-A LeftS0.00,0.00 RightT0.00");
        Frame(guide: true);
        Is("and only once", Events(), "");
        script.States[0] = new GamePadState { Buttons = GamePadState.B };
        poller.PollOnce();
        Frame();
        Is("the press that closed it isn't given", Events(), "");
        script.States[0] = new GamePadState { LeftX = 32767 };
        poller.PollOnce();
        Frame();
        Is("nor a stick still pushed", Events(), "");
        script.States[0] = new GamePadState { RightTrigger = 200 };
        poller.PollOnce();
        Frame();
        Is("nor a trigger still pulled", Events(), "");
        script.States[0] = default;
        poller.PollOnce();
        Frame();
        script.States[0] = new GamePadState { Buttons = GamePadState.B };
        poller.PollOnce();
        Frame();
        script.States[0] = default;
        poller.PollOnce();
        Frame();
        Is("after a rest it's back", Events(), "+B0 -B");
        // The rest of before the Guide closed, and the press that closed it, in one frame's queue.
        Frame(guide: true);
        poller.PollOnce();
        script.States[0].Buttons = GamePadState.A;
        poller.PollOnce();
        Frame();
        Is("a queued rest doesn't let the closing press in", Events(), "");
        script.States[0] = default;
        poller.PollOnce();
        Frame();
        pads.UserIndex = 1;
        script.States[0].Buttons = GamePadState.A;
        poller.PollOnce();
        Frame();
        pads.UserIndex = -1;
        script.States[0] = default;
        Frame();
        Is("a controller not picked isn't read, nor its old state after", Events(), "");
        poller.PollOnce();
        Frame();
    }

    static void Remote()
    {
        const int down = Keystroke.Down | Keystroke.Remote, up = Keystroke.Up | Keystroke.Remote, repeat = down | Keystroke.Repeat;
        script.Strokes.Enqueue(new Keystroke(0x5814, '\0', down, 0x22));
        script.Strokes.Enqueue(new Keystroke(0x5814, '\0', up, 0x22));
        script.Strokes.Enqueue(new Keystroke(0x5815, '\0', down, 0x23));
        script.Strokes.Enqueue(new Keystroke(0x5815, '\0', up, 0x23));
        poller.PollOnce();
        Is("strokes are asked for as the last controller", script.AskedFor, pads.LastUserIndex);
        Frame();
        Is("OK and Back", Events(), "+A0 -A +B0 -B");
        Key(0x5811, flags: down);
        Key(0x5811, flags: repeat);
        Key(0x5811, flags: up);
        Is("the remote's arrow, held", Events(), "+DPadDown0 ~DPadDown0 -DPadDown");
        Key(0x5800, flags: down);
        Key(0x5800, flags: repeat);
        Key(0x5800, flags: up);
        Is("A doesn't repeat", Events(), "+A0 -A");
        Key(0x5806, flags: down);
        Key(0x5807, flags: down);
        Is("channel up and down", Events(), "LeftT1.00 LeftT0.00 RightT1.00 RightT0.00");
        foreach (int vk in new[] { 0xFA, 0x13, 0x5876, 0x5878, 0x5879, 0x587A, 0x587B, 0x587C, 0x5875, 0x5887, 0x5870 })
            Key(vk, flags: down);
        Key(0x5878, flags: repeat);
        Is("media buttons", Events(), "Play +A0 -A Pause Stop FastForward RightT1.00 RightT0.00 Rewind LeftT1.00 LeftT0.00 " +
            "Next +RightShoulder0 -RightShoulder Previous +LeftShoulder0 -LeftShoulder Info +Start0 -Start Display +Start0 -Start " +
            "Title Menu +Back0 -Back ~FastForward RightT1.00 RightT0.00");
        EventHandler<GamePadMediaCommandEventArgs> takes = (_, e) => e.Handled = true;
        window.AddHandler(GamePad.MediaCommandEvent, takes);
        Key(0x587A, flags: down);
        window.RemoveHandler(GamePad.MediaCommandEvent, takes);
        Is("one the app handles is no button", Events(), "Next");
        Key(0x5800);
        Is("a controller's button as a keystroke is passed over", Events(), "");
        pads.Update(new Keystroke(0x5810, '\0', down), window, now, false);
        pads.Update(new Keystroke(0x5810, '\0', repeat), window, now, true);
        Is("the Guide lets go of the remote's button", Events(), "+DPadUp0 -DPadUp");
    }

    static void Keyboard()
    {
        var button = new Button { Content = "x" };
        int clicks = 0;
        button.Click += (_, _) => clicks++;
        var plain = new Border { Focusable = true, Width = 10, Height = 10 };
        plain.KeyDown += (_, e) => events.Append($"{(e.KeyModifiers == 0 ? "" : e.KeyModifiers + "+")}{e.Key}/{e.PhysicalKey} ");
        plain.KeyUp += (_, e) => events.Append($"^{e.Key} ");
        plain.TextInput += (_, e) => events.Append($"'{e.Text}' ");
        window.Content = new StackPanel { Children = { plain, button } };
        Jobs();
        plain.Focus();
        Jobs();
        Key(0x41, 'a', Keystroke.Down, 0x04);
        Key(0x41, 'a', Keystroke.Up, 0x04);
        Is("a letter", Events(), "A/A 'a' ^A");
        Key(0x51, 'Q', Keystroke.Down, 0x37);
        Key(0x51, 'Q', Keystroke.Up, 0x37);
        Is("a chatpad's code isn't taken for a place", Events(), "Q/None 'Q' ^Q");
        Key(0x10, '\0', Keystroke.Down, 0xE5);
        Key(0x41, 'A', Keystroke.Down | Keystroke.Shift, 0x04);
        Key(0x41, 'A', Keystroke.Up | Keystroke.Shift, 0x04);
        Key(0x10, '\0', Keystroke.Up, 0xE5);
        Is("Shift", Events(), "Shift+RightShift/ShiftRight Shift+A/A 'A' ^A ^RightShift");
        Key(0x43, 'c', Keystroke.Down | Keystroke.Control);
        Key(0x43, 'c', Keystroke.Up | Keystroke.Control);
        Is("Ctrl+C is no text", Events(), "Control+C/None ^C");
        Key(0x32, '@', Keystroke.Down | Keystroke.AltGr);
        Key(0x32, '@', Keystroke.Up | Keystroke.AltGr);
        Is("AltGr types", Events(), "Alt, Control+D2/None '@' ^D2");
        Key(0x25, '\0', Keystroke.Down, 0x50);
        for (int i = 0; i < 26; i++)
            Frame();
        Key(0x25, '\0', Keystroke.Up, 0x50);
        Is("an arrow nothing handled is the D-pad, with its repeats", Events(), "Left/ArrowLeft +DPadLeft0 ~DPadLeft0 ~DPadLeft0 ^Left -DPadLeft");
        Tap(0x0D, '\r');
        Tap(0x20, ' ');
        Tap(0x1B, (char)27);
        Tap(0x08, (char)8);
        Is("Enter, Space, Esc and Backspace", Events(), "Return/None +A0 ^Return -A Space/None ' ' +A0 ^Space -A Escape/None +B0 ^Escape -B Back/None +B0 ^Back -B");
        Tap(0x21);
        Tap(0x22);
        Is("Page Up and Page Down", Events(), "PageUp/None LeftT1.00 ^PageUp LeftT0.00 PageDown/None RightT1.00 ^PageDown RightT0.00");
        Tap(0x41, 'a');
        Tap(0x58, 'x');
        Is("A and X are letters, not buttons", Events(), "A/None 'a' ^A X/None 'x' ^X");
        Tap(0xB3);
        Is("a media key", Events(), "MediaPlayPause/None PlayPause +A0 -A ^MediaPlayPause");
        for (int vk = 0x70; vk <= 0x77; vk++)
            Tap(vk);
        Is("F1 to F8", Events(), "F1/None +X0 ^F1 -X F2/None +Y0 ^F2 -Y F3/None +LeftShoulder0 ^F3 -LeftShoulder F4/None +RightShoulder0 ^F4 -RightShoulder " +
            "F5/None +Start0 ^F5 -Start F6/None +Back0 ^F6 -Back F7/None +LeftStick0 ^F7 -LeftStick F8/None +RightStick0 ^F8 -RightStick");
        Tap(0x64);
        Is("the number pad with Num Lock off", Events(), "Left/None +DPadLeft0 ^Left -DPadLeft");
        Tap(0x64, '4', Keystroke.NumLock);
        Is("and on", Events(), "NumPad4/None '4' ^NumPad4");
        Key(0x41, 'a', Keystroke.Up);
        Key(0x41, 'a', Keystroke.Down | Keystroke.Repeat);
        Is("an up and a repeat with no down are passed over", Events(), "");
        Key(0x27);
        for (int i = 0; i < 80; i++)
            Frame();
        Is("a key lost while held is let go of", Events().EndsWith("-DPadRight"), true);
        pads.Update(new Keystroke(0x27, '\0', Keystroke.Up), window, now, false);
        Events();
        Key(0x27);
        Frame(guide: true);
        Key(0x27, '\0', Keystroke.Up);
        Is("the Guide lets go of a key", Events(), "Right/None +DPadRight0 -DPadRight");
        int last = pads.LastUserIndex;
        pads.Update(new Keystroke(0x41, 'a', Keystroke.Down, 0, 1, true), window, now, false);
        pads.Update(new Keystroke(0x41, 'a', Keystroke.Up, 0, 1, true), window, now, false);
        Is("a chatpad's controller is the last", (last, pads.LastUserIndex), (0, 1));
        Events();

        Tap(0x09, '\t');
        Jobs();
        Is("Tab moves the focus", button.IsFocused, true);
        Events();
        Tap(0x0D, '\r');
        Tap(0x20, ' ');
        Is("Enter and Space click a button, and are no A", (clicks, Events()), (2, ""));
        Tap(0x09, '\t', Keystroke.Shift);
        Jobs();
        Is("Shift+Tab moves it back", plain.IsFocused, true);
        Events();
        window.KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Avalonia.Input.Key.F5), Command = new Run(() => events.Append("F5! ")) });
        Tap(0x74);
        Is("a window's key binding", Events(), "F5! ^F5");
        window.KeyBindings.Clear();
    }

    // What a legend shows: its glyphs' texts in brackets, an arrow or a mark as [*], and its labels.
    static string Shown(ButtonLegend legend)
    {
        var shown = new StringBuilder();
        void Walk(Control c)
        {
            if (!c.IsVisible)
                return;
            if (c is TextBlock text)
                shown.Append(c.Parent is StackPanel ? text.Text + "; " : "[" + text.Text + "] ");
            else if (c is Avalonia.Controls.Shapes.Path)
                shown.Append("[*] ");
            else if (c is Panel panel)
                foreach (Control child in panel.Children)
                    Walk(child);
            else if (c is Border { Child: Control inside })
                Walk(inside);
        }
        Walk(legend);
        return shown.ToString().Trim();
    }

    static void Legends()
    {
        const int remote = Keystroke.Down | Keystroke.Remote;
        script.States[0] = script.States[1] = default;
        poller.PollOnce();
        Frame();
        var legend = new ButtonLegend { Text = "A play   LB RB sections   START details   X search" };
        var follower = new ButtonLegend { FollowsFocus = true };
        var typed = new OnScreenKeyboard { Height = 200 };
        var plain = new Border { Focusable = true, Width = 10, Height = 10 };
        ButtonLegend.SetAButtonText(plain, "open");
        ButtonLegend.SetMoreText(plain, "LEFT RIGHT next");
        window.Content = new StackPanel { Children = { legend, follower, plain, typed } };
        Jobs();
        plain.Focus();
        Jobs();
        script.States[0] = new GamePadState { Buttons = GamePadState.RightThumb };
        poller.PollOnce();
        Frame();
        script.States[0] = default;
        poller.PollOnce();
        Frame();
        Is("a controller's press", LastInput.Device, InputDevice.Controller);
        Is("its legend", Shown(legend), "[A] play; [LB] [RB] sections; [START] details; [X] search;");
        Is("its legend following the focus", Shown(follower), "[A] open; [*] [*] next;");
        int changes = 0;
        InputDevice during = default;
        Action changed = () => changes++;
        EventHandler<KeyEventArgs> sees = (_, _) => during = LastInput.Device;
        LastInput.DeviceChanged += changed;
        plain.KeyDown += sees;
        Tap(0x41, 'a');
        Tap(0x42, 'b');
        plain.KeyDown -= sees;
        Is("a key: the device changes once, before the key's event", (LastInput.Device, changes, during), (InputDevice.Keyboard, 1, InputDevice.Keyboard));
        Is("the keyboard's legend", Shown(legend), "[Enter] play; [F3] [F4] sections; [F5] details; [F1] search;");
        Is("following the focus", Shown(follower), "[Enter] open; [*] [*] next;");
        typed.Focus();
        Jobs();
        Is("the on-screen keyboard's own keys", Shown(follower), "[Backspace] delete; [F2] keyboard;");
        Key(0x5814, flags: remote);
        Key(0x5814, flags: Keystroke.Up | Keystroke.Remote);
        Is("the remote's legend", (LastInput.Device, Shown(legend)), (InputDevice.Remote, "[OK] play; [*] [*] sections; [Info] details; [X] [CH -] search;"));
        Is("and the on-screen keyboard's", Shown(follower), "[OK] type; [X] [CH -] delete; [Y] [Guide] keyboard;");
        plain.Focus();
        Jobs();
        Events();
        Key(0x5802, '\0', remote, 0x13);
        Key(0x5802, '\0', Keystroke.Up | Keystroke.Remote, 0x13);
        Is("a Media Center remote's channel down is X", (Events(), LastInput.Device), ("+X0 -X", InputDevice.MediaCenterRemote));
        typed.Focus();
        Jobs();
        Is("its legend", Shown(follower), "[OK] type; [CH -] delete; [Guide] keyboard;");
        Tap(0x41, 'a');
        Events();
        Key(0x5814, '\0', remote, 0x22);
        Key(0x5814, '\0', Keystroke.Up | Keystroke.Remote, 0x22);
        Is("which remote it is is remembered", LastInput.Device, InputDevice.MediaCenterRemote);
        plain.Focus();
        Jobs();
        Events();
        foreach (int colour in new[] { 0x588B, 0x588C, 0x588D, 0x588E })
        {
            Key(colour, '\0', remote, colour - 0x5830);
            Key(colour, '\0', Keystroke.Up | Keystroke.Remote, colour - 0x5830);
        }
        Is("red, green, yellow and blue", Events(), "+B0 -B +A0 -A +Y0 -Y +X0 -X");
        typed.Focus();
        Jobs();
        Key(0x5802, '\0', remote, 0x68);
        Key(0x5802, '\0', Keystroke.Up | Keystroke.Remote, 0x68);
        Is("the Xbox remote's X", (LastInput.Device, Shown(follower)), (InputDevice.XboxRemote, "[OK] type; [X] delete; [Y] keyboard;"));
        legend.Text = "B back";
        Is("a text set since", Shown(legend), "[Back] back;");
        ((Panel)window.Content).Children.Remove(legend);
        script.States[0] = new GamePadState { LeftX = 32767 };
        poller.PollOnce();
        Frame();
        Is("a stick pushed", LastInput.Device, InputDevice.Controller);
        Tap(0x41, 'a');
        Frame();
        Is("one still held doesn't take it back", LastInput.Device, InputDevice.Keyboard);
        ((Panel)window.Content).Children.Add(legend);
        Jobs();
        Is("a legend put back", Shown(legend), "[Esc] back;");
        pads.Update(new Keystroke(0x41, 'a', Keystroke.Down, 0, 1, true), window, now, false);
        Is("another controller's chatpad is a controller", LastInput.Device, InputDevice.Controller);
        pads.Update(new Keystroke(0x41, 'a', Keystroke.Down), window, now, true);
        Is("nothing changes under the Guide", LastInput.Device, InputDevice.Controller);
        Is("names for a sentence", (ButtonGlyph.NameOf(GamePadButton.A, InputDevice.Keyboard), ButtonGlyph.NameOf(GamePadButton.A, InputDevice.Remote),
            ButtonGlyph.NameOf(GamePadButton.A, InputDevice.Controller)), ("Enter", "OK", "A"));
        Is("Y's on the remotes", (ButtonGlyph.NameOf(GamePadButton.Y, InputDevice.Remote), ButtonGlyph.NameOf(GamePadButton.Y, InputDevice.XboxRemote),
            ButtonGlyph.NameOf(GamePadButton.Y, InputDevice.MediaCenterRemote)), ("Y / Guide", "Y", "Guide"));
        LastInput.DeviceChanged -= changed;
        script.States[0] = default;
        poller.PollOnce();
        Frame();
        Events();
    }

    sealed class Run(Action action) : System.Windows.Input.ICommand
    {
        public event EventHandler CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object parameter) => true;
        public void Execute(object parameter) => action();
    }

    static void Boxes()
    {
        var box = new TextBox();
        window.Content = new StackPanel { Children = { box } };
        Jobs();
        box.Focus();
        Jobs();
        Events();
        Type("Hello you");
        Is("a text box types", box.Text, "Hello you");
        Tap(0x08, (char)8);
        Tap(0x25);
        Tap(0x25);
        Tap(0x2E, (char)127);
        Is("Backspace, arrows and Delete", (box.Text, Events()), ("Hello o", ""));
        Tap(0x41, 'a', Keystroke.Control);
        Tap(0x43, 'c', Keystroke.Control);
        Jobs();
        Tap(0x23);
        Tap(0x56, 'v', Keystroke.Control);
        Jobs();
        Is("Ctrl+A, Ctrl+C, End, Ctrl+V", box.Text, "Hello oHello o");
        Tap(0x41, 'a', Keystroke.Control);
        Tap(0x58, 'x', Keystroke.Control);
        Jobs();
        Tap(0x56, 'v', Keystroke.Control);
        Tap(0x56, 'v', Keystroke.Control);
        Jobs();
        Is("Ctrl+X, Ctrl+V twice", box.Text, "Hello oHello oHello oHello o");
        Tap(0x1B, (char)27);
        Is("Esc is B", Events(), "+B0 -B".Replace("0", pads.LastUserIndex.ToString()));
        box.Text = "ab";
        box.CaretIndex = 1;
        Key(0x25);
        Key(0x25, '\0', Keystroke.Down | Keystroke.Repeat);
        Frame();
        Key(0x25, '\0', Keystroke.Down | Keystroke.Repeat);
        Key(0x25, '\0', Keystroke.Up);
        Is("an arrow held to the text's start doesn't leave the box", Events(), "");
    }

    static void Grid()
    {
        var keyboard = new OnScreenKeyboard { Width = 600, Height = 400 };
        int done = 0;
        keyboard.Submitted += (_, _) => done++;
        window.Content = keyboard;
        Jobs();
        keyboard.Focus();
        Jobs();
        Events();
        Type("Ab 1ä");
        Is("the on-screen keyboard types", keyboard.Text, "Ab 1ä");
        Tap(0x08, (char)8);
        Tap(0x2E, (char)127);
        Is("and deletes", keyboard.Text, "Ab ");
        Tap(0x0D, '\r');
        Is("Enter submits, and types nothing", (done, keyboard.Text), (1, "Ab "));
        int at = keyboard.SelectedIndex;
        Tap(0x27);
        Is("an arrow moves over the keys", keyboard.SelectedIndex, at + 1);
        Events();
        keyboard.Text = "";
        script.States[0] = new GamePadState { Buttons = GamePadState.A };
        poller.PollOnce();
        Frame();
        script.States[0] = default;
        poller.PollOnce();
        Frame();
        Is("A types the selected key", keyboard.Text, "B");
        window.Content = null;
        Jobs();
        Events();
    }

    static void Press(int buttons)
    {
        script.States[0] = new GamePadState { Buttons = buttons };
        poller.PollOnce();
        Frame();
        script.States[0] = default;
        poller.PollOnce();
        Frame();
        Jobs();
    }

    static void FullKeyboard()
    {
        var keyboard = new OnScreenKeyboard { Width = 600, Height = 400, IsFull = true };
        window.Content = keyboard;
        Jobs();
        keyboard.Focus();
        Jobs();
        string Keys() => string.Concat(keyboard.Items.Where(k => ((string)k).Length == 1));
        Is("a full keyboard has small letters", Keys(), OnScreenKeyboard.FullLetters);
        keyboard.SelectItem("q");
        Press(GamePadState.LeftThumb);
        Is("shift keeps the place", keyboard.SelectedItem, "Q");
        Press(GamePadState.A);
        Press(GamePadState.A);
        Is("shift is for one letter", keyboard.Text, "Qq");
        keyboard.SelectItem(OnScreenKeyboard.Shift);
        Press(GamePadState.A);
        Press(GamePadState.A);
        Is("the shift key stays selected", keyboard.SelectedItem, OnScreenKeyboard.Shift);
        keyboard.Press("A");
        Is("twice is for all", Keys().Contains("QWERTY"), true);
        keyboard.Press(OnScreenKeyboard.Shift);
        Is("and a third time for none", Keys(), OnScreenKeyboard.FullLetters);
        Press(GamePadState.RightThumb);
        Is("the symbols", Keys(), OnScreenKeyboard.DefaultSymbols);
        Is("as many as the letters, each once", (OnScreenKeyboard.DefaultSymbols.Distinct().Count(), OnScreenKeyboard.FullLetters.Distinct().Count()), (40, 40));
        keyboard.Press("@");
        Press(GamePadState.RightThumb);
        Is("and back", (keyboard.Text, Keys()), ("QqA@", OnScreenKeyboard.FullLetters));
        keyboard.Text = "a\U0001F600";
        keyboard.Press(OnScreenKeyboard.Delete);
        Is("an emoji typed is deleted whole", keyboard.Text, "a");
        keyboard.Letters = "ABC\u0130I\u0131";
        Is("Turkish's two i's", Keys(), "abci\u0131");
        keyboard.Press(OnScreenKeyboard.Shift);
        Is("and their capitals", Keys(), "ABC\u0130I");
        keyboard.Press(OnScreenKeyboard.Shift);
        keyboard.Press(OnScreenKeyboard.Shift);
        keyboard.Letters = "ABCI\u0130";
        Is("and given as capitals alone", Keys(), "abc\u0131i");
        keyboard.Text = new string('x', 30);
        script.States[0] = new GamePadState { Buttons = GamePadState.X };
        poller.PollOnce();
        Frame();
        int once = keyboard.Text.Length;
        for (long until = Environment.TickCount64 + 800; Environment.TickCount64 < until; Thread.Sleep(5))
            Jobs();
        int held = keyboard.Text.Length;
        script.States[0] = default;
        poller.PollOnce();
        Frame();
        for (long until = Environment.TickCount64 + 200; Environment.TickCount64 < until; Thread.Sleep(5))
            Jobs();
        Is("X deletes one, more while it's held, and stops", (once, held < 27 && held > 10, keyboard.Text.Length), (29, true, held));
        // Lower than its keys: rows scroll out of view and back, and each key in view still shows what it types.
        keyboard = new OnScreenKeyboard { Width = 600, Height = 180, IsFull = true };
        window.Content = keyboard;
        Jobs();
        keyboard.Focus();
        string wrong = "";
        void Look(string after)
        {
            for (int i = 0; i < 40; i++)
            {
                Frame();
                Jobs();
                XsdkPlatform.Render();
                Thread.Sleep(10);
            }
            string[] shown = keyboard.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && t.Text?.Length == 1).Select(t => t.Text).ToArray();
            string stray = string.Concat(shown.Where(t => !keyboard.Items.Contains(t)));
            if (stray != "" || shown.Length < 20 || shown.Distinct().Count() != shown.Length)
                wrong += $"{after}: {string.Concat(shown)}; ";
        }
        Look("at first");
        keyboard.Press(OnScreenKeyboard.Shift);
        Look("shift");
        keyboard.SelectItem(OnScreenKeyboard.Clear);
        Look("the last row");
        keyboard.Press(OnScreenKeyboard.SymbolsKey);
        Look("symbols there");
        keyboard.SelectedIndex = 0;
        Look("the first row");
        keyboard.Press(OnScreenKeyboard.SymbolsKey);
        Look("letters again");
        keyboard.SelectItem(OnScreenKeyboard.Clear);
        Look("the last row again");
        Is("keys that scroll show what they type", wrong, "");
        keyboard.Text = "xxxxxx";
        keyboard.RaiseEvent(new GamePadButtonEventArgs(GamePad.ButtonDownEvent, GamePadButton.X, false));
        for (long until = Environment.TickCount64 + 700; Environment.TickCount64 < until; Thread.Sleep(5))
            Jobs();
        Is("an app's own X with no release deletes one", keyboard.Text, "xxxxx");
        var search = new OnScreenKeyboard();
        Is("one that isn't full is as it was", string.Concat(search.Items), OnScreenKeyboard.DefaultLetters + "spacedelclear");
        window.Content = null;
        Jobs();
        Events();
    }

    // The left stick as a D-pad: in a TileGrid, by itself, and in a page that asks for it.
    static void Directions()
    {
        void Hold(double x, double y, int ms, Interactive on)
        {
            for (long until = Environment.TickCount64 + ms; Environment.TickCount64 < until; Thread.Sleep(5))
            {
                on.RaiseEvent(new GamePadThumbStickMovedEventArgs(GamePadSide.Left, x, y) { UserIndex = 1 });
                Jobs();
            }
        }
        var grid = new TileGrid { Width = 1000, Height = 100, Lines = 1, TileWidth = 50, TileHeight = 50, Direction = ScrollDirection.Horizontal, Items = Enumerable.Range(0, 500).Cast<object>().ToList() };
        window.Content = grid;
        Jobs();
        grid.Focus();
        Hold(0.4, 0, 30, grid);
        Is("a stick pushed a little moves no grid", grid.SelectedIndex, 0);
        Hold(0.8, 0, 100, grid);
        Hold(0.4, 0, 30, grid);
        Hold(0.8, 0, 100, grid);
        Is("a push moves it one, wavering or not", grid.SelectedIndex, 1);
        Hold(0, 0, 10, grid);
        Hold(1, 0, 300, grid);
        Is("another push another", grid.SelectedIndex, 2);
        Hold(1, 0, 150, grid);
        int first = grid.SelectedIndex;
        Hold(1, 0, 500, grid);
        Is("held it goes on, faster", (first is >= 3 and <= 5, grid.SelectedIndex > first + 2), (true, true));
        Hold(0, 0, 10, grid);
        int at = grid.SelectedIndex;
        Hold(-0.8, 0.2, 30, grid);
        Is("and back", grid.SelectedIndex, at - 1);
        Hold(0, 0, 10, grid);
        // At its end, a held stick is still held after a second without a frame: a hub stays on its section.
        grid.SelectedIndex = 499;
        var edges = new List<bool>();
        grid.EdgeReached += (_, e) => edges.Add(e.Held);
        Hold(1, 0, 30, grid);
        Thread.Sleep(1100);
        Hold(1, 0, 30, grid);
        Is("a slow frame isn't a new push", (edges.Count > 1, edges.Count(r => !r)), (true, 1));
        Hold(0, 0, 10, grid);

        var button = new Border { Focusable = true, Width = 100, Height = 40 };
        var page = new StackPanel { Children = { button, new Border { Child = grid2 = new TileGrid { Width = 300, Height = 60, Items = new List<object> { "a", "b" } } } } };
        window.Content = page;
        Jobs();
        button.Focus();
        Events();
        Hold(0, 1, 30, button);
        Is("a page that hasn't asked gets the stick alone", Events().Contains("DPad"), false);
        Hold(0, 0, 10, button);
        StickDirections.SetIsEnabled(page, true);
        Events();
        string Buttons() => string.Join(" ", Events().Split(' ').Where(s => s.Contains("DPad")));
        Hold(0, 1, 200, button);
        Is("one that has gets the D-pad's button", Buttons(), "+DPadUp1");
        Hold(0, 1, 230, button);
        string held = Buttons();
        Is("held, again", held.StartsWith("~DPadUp1") && !held.Contains('+'), true);
        Hold(0, 1, 400, button);
        int fast = Buttons().Split(' ').Length;
        Is("as often as it's pushed far", fast is >= 8 and <= 14, true);
        Hold(1, 0.1, 30, button);
        Is("another way lets go of the first", Buttons(), "-DPadUp +DPadRight1");
        Hold(0, 0, 10, button);
        Is("let go", Buttons(), "-DPadRight");
        grid2.Focus();
        Hold(1, 0, 30, grid2);
        Is("a grid in it isn't moved twice", (Buttons(), grid2.SelectedIndex), ("", 1));
        Hold(0, 0, 10, grid2);

        // The focus going from one to the other in the middle of a push: raised where the focus is, as the kit does.
        void Push(double x, double y, int ms)
        {
            for (long until = Environment.TickCount64 + ms; Environment.TickCount64 < until; Thread.Sleep(5))
            {
                GamePadInput.Target(window).RaiseEvent(new GamePadThumbStickMovedEventArgs(GamePadSide.Left, x, y) { UserIndex = 1 });
                Jobs();
            }
        }
        var list = new TileGrid { Width = 300, Height = 200, Lines = 1, TileWidth = 300, TileHeight = 40, Direction = ScrollDirection.Vertical, Items = Enumerable.Range(0, 50).Cast<object>().ToList() };
        var top = new Border { Focusable = true, Width = 100, Height = 40 };
        page.Children.Clear();
        page.Children.Add(top);
        page.Children.Add(button);
        page.Children.Add(list);
        page.AddHandler(GamePad.ButtonDownEvent, (_, e) =>
        {
            if (e.Source == button && e.Button is GamePadButton.DPadDown or GamePadButton.DPadUp && !list.IsKeyboardFocusWithin)
                (e.Button == GamePadButton.DPadDown ? (Control)list : top).Focus();
        });
        list.EdgeReached += (_, e) =>
        {
            if (e.Edge == Edge.Top)
                button.Focus();
        };
        Jobs();
        button.Focus();
        Push(0, -1, 150);
        Is("a push that goes from a button into a list stops at its first", (list.IsKeyboardFocusWithin, list.SelectedIndex), (true, 0));
        Push(0, -1, 400);
        Is("and goes on when it's held, slowly at first", list.SelectedIndex is >= 1 and <= 6 ? "1 to 6" : $"{list.SelectedIndex}", "1 to 6");
        Push(0, 0, 10);
        list.SelectedIndex = 0;
        Push(0, 1, 150);
        Is("and out of the list, to the button and no further", button.IsFocused, true);
        Events();
        Push(0, 1, 350);
        Is("and on from there when it's held", top.IsFocused, true);
        Push(0, 0, 10);
        string left = Buttons();
        Is("as a held button, which is then let go", left.StartsWith("~DPadUp1") && left.EndsWith("-DPadUp") && !left.Contains('+'), true);
        // Let go where nothing follows the stick, then pushed the same way.
        Push(0, -1, 50);
        window.Focusable = true;
        window.Focus();
        Push(0, 0, 10);
        list.SelectedIndex = 0;
        list.Focus();
        Push(0, -1, 100);
        Is("a push after one let go elsewhere is a new one", list.SelectedIndex, 1);
        Push(0, 0, 10);
        window.Focusable = false;
        Events();
        button.Focus();
        StickDirections.SetIsEnabled(page, false);
        Hold(0, 1, 30, button);
        Is("and off again", Buttons(), "");
        window.Content = null;
        Jobs();
        Events();
    }

    static TileGrid grid2;

    // The right stick and the wheel in a ScrollViewer, under XboxTheme's template.
    static void Scrolling()
    {
        var theme = new XboxTheme();
        Application.Current.Styles.Add(theme);
        ScrollViewer Page() => new() { Content = new Border { Height = 3000, Background = Brushes.Red }, Height = 400, Width = 600 };
        void Stick(int y, int frames = 5, int x = 0)
        {
            for (int i = 0; i < frames; i++)
            {
                script.States[0] = new GamePadState { RightY = y, RightX = x };
                poller.PollOnce();
                Thread.Sleep(10);
                Frame();
                Jobs();
            }
            script.States[0] = default;
            poller.PollOnce();
            Frame();
            Jobs();
        }
        ScrollViewer viewer = Page(), off = Page();
        StickScroll.SetIsEnabled(off, false);
        var button = new Border { Focusable = true, Width = 100, Height = 40 };
        window.Content = new StackPanel { Children = { off, new StackPanel { Children = { button } }, viewer } };
        Jobs();
        button.Focus();
        Jobs();
        Is("a ScrollViewer has its content under XboxTheme", (viewer.Extent.Height, viewer.Viewport.Height), (3000.0, 400.0));
        Stick(-32768);
        double down = viewer.Offset.Y;
        Is("the right stick scrolls the one near the focus", (down > 40 && down < 400, off.Offset.Y), (true, 0.0));
        Stick(-24000);
        Is("slower pushed less", viewer.Offset.Y > down && viewer.Offset.Y - down < down / 2, true);
        Stick(32767, 30);
        Is("up, and no further than the start", viewer.Offset.Y, 0.0);
        window.Content = viewer = Page();
        Jobs();
        // Drawn first: the pointer finds what's under it in the last frame.
        for (int i = 0; i < 3; i++)
            MouseFrame();
        MouseTo(640, 360);
        MouseTo(640, 361, 0, -1);
        Is("the wheel scrolls it", viewer.Offset.Y > 0, true);
        XsdkPlatform.Render();
        double before = viewer.Offset.Y;
        EventHandler<GamePadThumbStickMovedEventArgs> mine = (_, e) => e.Handled = true;
        viewer.Focusable = true;
        viewer.Focus();
        viewer.AddHandler(GamePad.ThumbStickMovedEvent, mine);
        Stick(-32768);
        Is("an app's own use of the stick comes first", viewer.Offset.Y, before);
        var data = new ScrollViewer { DataContext = "bound", Content = "text", ContentTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<string>((s, _) => new TextBlock { Text = s + "!" }) };
        window.Content = data;
        Jobs();
        Is("its content's template", data.GetVisualDescendants().OfType<TextBlock>().Single().Text, "text!");
        var inside = new Border { Focusable = true, Height = 40, Margin = new Thickness(0, 2000, 0, 0) };
        data.Height = 400;
        data.ContentTemplate = null;
        data.Content = inside;
        Jobs();
        Is("new content, with the data it had", ((string)inside.DataContext, inside.Parent == data), ("bound", true));
        inside.BringIntoView();
        Jobs();
        Is("brought into view", data.Offset.Y > 1500, true);
        window.Content = null;
        Application.Current.Styles.Remove(theme);
        Jobs();
        Events();
    }

    static void MouseFrame(bool guide = false)
    {
        MouseInput.Frame(XsdkPlatform.Window, window, guide);
        Jobs();
        XsdkPlatform.Render();
    }

    // Moves the mouse to a place in the window, with these buttons down.
    static void MouseTo(double x, double y, int buttons = 0, int wheel = 0)
    {
        MouseInput.Send(buttons, x - MouseInput.Position.X, y - MouseInput.Position.Y, wheel);
        MouseFrame();
    }

    static void Click(double x, double y, int button = 1)
    {
        MouseTo(x, y);
        MouseInput.Send(button, 0, 0);
        MouseInput.Send(0, 0, 0);
        MouseFrame();
    }

    static Color PixelAt(int x, int y)
    {
        XsdkWindowImpl to = XsdkPlatform.Window;
        uint value = (uint)System.Runtime.InteropServices.Marshal.ReadInt32(to.Framebuffer, y * to.RowBytes + x * 4);
        return Color.FromUInt32(value);
    }

    // A USB mouse's reports, scripted, as Avalonia's pointer events.
    static void Mouse()
    {
        Is("a slow mouse goes less far a count than a quick one", MouseInput.Gain(1, 0) < 0.5 && MouseInput.Gain(-40, 30) > 1.4, true);
        XboxApp.Window = window;
        XboxApp.TakePointer(window);
        int clicks = 0, dialogs = 0;
        var button = new Button { Content = "x", Width = 200, Height = 60 };
        button.Click += (_, _) => clicks++;
        var typed = new TextBox { Width = 200, Height = 40, Text = "hello world" };
        var slider = new Slider { Width = 200, Minimum = 0, Maximum = 100, Height = 30 };
        var tall = new ScrollViewer { Width = 200, Height = 100, Content = new Border { Height = 1000, Background = Brushes.Navy } };
        var grid = new TileGrid { Width = 400, Height = 200, TileWidth = 90, TileHeight = 90, Spacing = 10, Lines = 4, Direction = ScrollDirection.Vertical };
        grid.TileTemplate = new RowTemplate(o => new RowData { Title = (string)o });
        grid.Items = Enumerable.Range(0, 40).Select(i => (object)("Tile " + i)).ToList();
        int invoked = -1;
        grid.ItemInvoked += (_, e) => invoked = grid.SelectedIndex;
        var canvas = new Canvas { Background = Brushes.Black };
        void Put(Control control, double x, double y)
        {
            Canvas.SetLeft(control, x);
            Canvas.SetTop(control, y);
            canvas.Children.Add(control);
        }
        Put(button, 100, 100);
        Put(typed, 100, 200);
        Put(slider, 100, 300);
        Put(tall, 100, 400);
        Put(grid, 500, 100);
        window.Content = canvas;
        Jobs();
        Events();

        MouseFrame();
        Is("no cursor before the mouse is used", MouseInput.IsCursorVisible, false);
        MouseInput.Send(0, 1, 1);
        MouseFrame();
        Is("nor for a knock", MouseInput.IsCursorVisible, false);
        MouseInput.Send(0, 5, 0);
        MouseFrame();
        Is("moved, it shows", MouseInput.IsCursorVisible, true);
        Is("near the middle", Math.Abs(MouseInput.Position.X - 640) < 8 && Math.Abs(MouseInput.Position.Y - 360) < 8, true);

        MouseTo(200, 130);
        Is("the button is under it", button.IsPointerOver, true);
        Color rim = PixelAt(200 - 15, 130), middle = PixelAt(200, 130);
        Is("the cursor is drawn: a light rim", rim.R > 200 && rim.G > 200, true);
        MouseTo(200, 130, 1);
        Is("the button is pressed", button.IsPressed, true);
        Is("and the cursor fuller", PixelAt(200, 130 - 5).R > 150, true);
        MouseTo(200, 130);
        Is("a click", clicks, 1);
        MouseInput.Send(1, 0, 0);
        MouseInput.Send(0, 0, 0);
        MouseInput.Send(1, 0, 0);
        MouseInput.Send(0, 0, 0);
        MouseFrame();
        Is("two clicks between two frames", clicks, 3);
        MouseTo(200, 130, 1);
        MouseTo(900, 600, 1);
        MouseTo(900, 600);
        Is("let go elsewhere, it's no click", clicks, 3);
        Is("the button isn't under it any more", button.IsPointerOver, false);

        Click(150, 220);
        Is("a click focuses a text box", typed.IsFocused, true);
        MouseTo(107, 220);
        MouseTo(107, 220, 1);
        MouseTo(290, 220, 1);
        MouseTo(290, 220);
        Is("dragging selects its text", typed.SelectedText, "hello world");
        var thumb = slider.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.Thumb>().First();
        Point grip = thumb.TranslatePoint(new Point(thumb.Bounds.Width / 2, thumb.Bounds.Height / 2), window).Value;
        MouseTo(grip.X, grip.Y);
        MouseTo(grip.X, grip.Y, 1);
        MouseTo(grip.X + 60, grip.Y, 1);
        MouseTo(grip.X + 140, grip.Y, 1);
        MouseTo(grip.X + 140, grip.Y);
        Is("dragging moves a slider", slider.Value > 50, true);
        MouseTo(200, 450);
        MouseTo(200, 450, 0, -2);
        Is("the wheel scrolls", tall.Offset.Y > 50, true);

        Events();
        MouseTo(650, 140);
        Is("a tile under it is selected", grid.SelectedIndex, 1);
        Click(750, 140);
        Is("a click is A on the tile", (invoked, Events()), (2, "-A"));
        MouseTo(750, 140, 0, -1);
        Is("the wheel goes a line on", grid.SelectedIndex, 6);
        Click(750, 140, 2);
        Is("the right button is B", Events(), "+B0 -B");
        Click(750, 140, 8);
        Is("so is the mouse's Back button", Events(), "+B0 -B");
        Is("whoever clicks is at the keyboard", LastInput.Device, InputDevice.Keyboard);

        Tap('A', 'a');
        Is("a key hides it", MouseInput.IsCursorVisible, false);
        MouseTo(200, 130);
        Is("moved, it's back", (MouseInput.IsCursorVisible, button.IsPointerOver), (true, true));
        script.States[0] = new GamePadState { Buttons = GamePadState.Y };
        poller.PollOnce();
        Frame();
        Is("a controller hides it", MouseInput.IsCursorVisible, false);
        MouseFrame();
        Is("and nothing is under it", button.IsPointerOver, false);
        Is("nor drawn", PixelAt(900, 600), PixelAt(1000, 650));
        script.States[0] = default;
        poller.PollOnce();
        Frame();
        MouseTo(200, 130);
        pads.Update(new Keystroke(0x5814, '\0', Keystroke.Down | Keystroke.Remote, 0x22), window, now, false);
        pads.Update(new Keystroke(0x5814, '\0', Keystroke.Up | Keystroke.Remote, 0x22), window, now, false);
        Is("so does a remote", MouseInput.IsCursorVisible, false);

        clicks = 0;
        MouseTo(200, 130);
        MouseTo(200, 130, 1);
        MouseFrame(guide: true);
        Is("the Guide lets go of the button and hides the cursor", (button.IsPressed, MouseInput.IsCursorVisible), (false, false));
        clicks = 0;
        MouseInput.Send(1, 20, 0);
        MouseFrame(guide: true);
        MouseInput.Send(1, 8, 0);
        MouseFrame();
        Is("one still held after it isn't a press", (button.IsPressed, clicks), (false, 0));
        MouseInput.Send(0, 0, 0);
        MouseInput.Send(1, 0, 0);
        MouseInput.Send(0, 0, 0);
        MouseFrame();
        Is("the next one is", clicks, 1);
        MouseInput.Send(0, -5000, -5000);
        MouseFrame();
        Is("it stays in the window", MouseInput.Position, new Point(0, 0));

        var combo = new ComboBox { ItemsSource = new[] { "one", "two", "three" }, SelectedIndex = 0, Width = 200, Height = 40 };
        combo.SelectionChanged += (_, _) => dialogs++;
        Put(combo, 500, 400);
        Jobs();
        Click(600, 420);
        Is("a click opens a combo box", combo.IsDropDownOpen, true);
        MouseTo(560, 480);
        Color over = PixelAt(560 - 15, 480);
        Is("the cursor is over its list", over.R > 200, true);
        Click(560, 480);
        Is("and a click picks from it", (dialogs, combo.IsDropDownOpen), (1, false));

        MouseTo(300, 300);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++)
            MouseInput.Frame(XsdkPlatform.Window, window, false);
        Is("no memory allocated in 1000 frames with the mouse still", GC.GetAllocatedBytesForCurrentThread() - before < 100, true);
        pads.Update(new Keystroke(0x0D, '\r', Keystroke.Down), window, now, false);
        pads.Update(new Keystroke(0x0D, '\r', Keystroke.Up), window, now, false);
        window.Content = null;
        Jobs();
        Events();
    }

    static void Pause()
    {
        var moving = new Border { Width = 10, Height = 10, Transitions = new Transitions { new DoubleTransition { Property = Visual.OpacityProperty, Duration = TimeSpan.FromMilliseconds(400) } } };
        window.Content = moving;
        void Run(int ms)
        {
            long end = Environment.TickCount64 + ms;
            while (Environment.TickCount64 < end)
            {
                Jobs();
                XsdkPlatform.Render();
                Thread.Sleep(5);
            }
        }
        Run(50);
        Is("Avalonia's clock is found", AnimationClock.Find() != null, true);
        moving.Opacity = 0;
        Run(100);
        AnimationClock.Pause(true);
        Run(30);
        double stopped = moving.Opacity;
        int frames = XsdkPlatform.Window.Frames;
        Run(600);
        Is("a transition stands still", moving.Opacity, stopped);
        Is("part of the way", stopped is > 0.05 and < 0.95, true);
        moving.Background = Brushes.Red;
        Run(60);
        Is("the frames go on", XsdkPlatform.Window.Frames > frames, true);
        // As the crash box draws: none of the app's jobs run, only the ones that draw.
        frames = XsdkPlatform.Window.Frames;
        bool ran = false;
        Dispatcher.UIThread.Post(() => ran = true);
        IBrush[] colours = { Brushes.Red, Brushes.Green };
        for (int i = 0; i < 300; i++)
        {
            moving.Background = colours[i & 1];
            Dispatcher.UIThread.RunJobs(DispatcherPriority.UiThreadRender);
            XsdkPlatform.Render();
            Thread.Sleep(5);
        }
        Is("the crash box's frames, past the second Avalonia waits for input", (XsdkPlatform.Window.Frames - frames >= 290, ran), (true, false));
        AnimationClock.Pause(false);
        Run(30);
        Is("it goes on from where it was", moving.Opacity < stopped && moving.Opacity > 0, true);
        Run(600);
        Is("to its end", moving.Opacity, 0.0);
        var told = new List<bool>();
        Guide.IsSystemUiOpenChanged += told.Add;
        Guide.SetOpen(true);
        Guide.SetOpen(true);
        Guide.SetOpen(false);
        Is("the Guide's event, once a change", string.Join(",", told), "True,False");
        Is("toasts: a sign-in, not a friend's presence", (Guide.MayToast(0x0A), Guide.MayToast(0x04000001), Guide.MayToast(0x0A000001)), (true, false, false));
    }

    // A time server on this PC, answering a request with a stray datagram first.
    static void Clock()
    {
        var wanted = new DateTime(2027, 3, 4, 5, 6, 7, DateTimeKind.Utc);
        byte[] Answer(byte[] request, uint seconds, byte stratum = 2)
        {
            var reply = new byte[48];
            reply[0] = 0x1C;
            reply[1] = stratum;
            request.AsSpan(40, 8).CopyTo(reply.AsSpan(24));
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(reply.AsSpan(40), seconds);
            reply[44] = 0x80;
            return reply;
        }
        uint Seconds(DateTime utc) => (uint)(long)(utc - new DateTime(1900, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
        using var server = new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 0));
        var serving = System.Threading.Tasks.Task.Run(() =>
        {
            System.Net.IPEndPoint from = null;
            byte[] request = server.Receive(ref from);
            server.Send(Answer(new byte[48], Seconds(wanted.AddYears(-9))), 48, from);
            server.Send(Answer(request, Seconds(wanted)), 48, from);
        });
        DateTime got = ConsoleClock.Ask((System.Net.IPEndPoint)server.Client.LocalEndPoint);
        serving.Wait();
        Is("clock: the server's answer, not a stray one", (got - wanted.AddMilliseconds(500)).TotalSeconds is >= 0 and < 2, true);
        var later = new DateTime(2040, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        Is("clock: after the seconds wrap in 2036", ConsoleClock.Read(Answer(new byte[48], Seconds(later))), later.AddMilliseconds(500));
        string refused = null;
        try { ConsoleClock.Read(Answer(new byte[48], Seconds(wanted), 0)); } catch (InvalidOperationException e) { refused = e.Message; }
        Is("clock: a server that isn't set itself is refused", refused, "not a time server's answer (mode 4, stratum 0)");
        Is("clock: nothing to do on a PC", ConsoleClock.EnsureAsync() is { IsCompletedSuccessfully: true, Result: true }, true);
    }

    static bool Throws<T>(Action call) where T : Exception
    {
        try { call(); return false; }
        catch (T) { return true; }
    }

    static void Languages()
    {
        Is("a notification off the console says it wasn't shown", Guide.ShowNotification("x"), false);
        Is("notifications: no position until the app sets one", Guide.NotificationPosition, null);
        Is("a notification at a position off the console says it wasn't shown", Guide.ShowNotification("x", NotificationPosition.TopRight), false);
        Is("notifications: the position it was given stays", Guide.NotificationPosition, NotificationPosition.TopRight);
        Guide.NotificationPosition = null;
        Is("notifications: null leaves the position", Guide.NotificationPosition, NotificationPosition.TopRight);
        Is("notifications: a delay off the console says it wasn't taken", Guide.DelayNotifications(TimeSpan.FromSeconds(1)), false);
        Is("profiles: nobody off the console", ConsoleProfile.SignedIn.Count, 0);
        Is("profiles: no profile at a controller off the console", ConsoleProfile.Get(0), null);
        Is("profiles: no profile at a controller there isn't", ConsoleProfile.Get(7), null);
        Is("sign-in: one to four profiles", Throws<ArgumentOutOfRangeException>(() => Guide.ShowSigninAsync(5)), true);
        Is("sign-in: the console's own", Throws<PlatformNotSupportedException>(() => Guide.ShowSigninAsync()), true);
        Is("launch: no launch data off the console", XboxApp.LaunchData.Length, 0);
        Is("launch: a title that isn't there", Throws<System.IO.FileNotFoundException>(() => XboxApp.Launch("/game:/nothing-here.xex")), true);
        Is("launch: launch data over 1020 bytes", Throws<ArgumentException>(() => XboxApp.Launch(Environment.ProcessPath, new byte[1021])), true);
        Is("keyboard modes: the console's values", (int)KeyboardMode.Password, 0x80);
        Is("notification icons: the default is the one a plain popup has", (int)NotificationIcon.Default, Guide.StarNotification);
        Is("a notification with an icon off the console says it wasn't shown", Guide.ShowNotification("x", NotificationIcon.Message), false);
        Is("pass code: the digits the box shows", string.Concat(new ushort[] { 0x5806, 0x5805, 0x5804, 0x5807, 0x5812, 0x5810, 0x5811, 0x5813, 0x5802, 0x5803 }.Select(Guide.PasscodeDigit)), "1234567890");
        Is("pass code: A isn't a digit", Guide.PasscodeDigit(0x5800), '\0');
        string Rank(uint language, uint locale) =>
            string.Join(' ', ConsoleLanguage.Rank(ConsoleLanguage.LanguageOf(language), ConsoleLanguage.RegionOf(locale), true));
        Is("languages: English menus in Finland", Rank(1, 11), "fi en-FI en");
        Is("languages: Portuguese in Brazil", Rank(9, 4), "pt-BR pt");
        Is("languages: Swedish in Sweden", Rank(13, 32), "sv sv-SE");
        Is("languages: Traditional Chinese in Taiwan", Rank(8, 34), "zh-Hant zh");
        Is("languages: Russian in Russia", Rank(12, 37), "ru-RU ru");
        Is("languages: neither known", Rank(0, 0) + Rank(99, 99), "");
        Is("languages: a PC in Finland shows English", string.Join(' ', ConsoleLanguage.Rank("en", "FI", false)), "en-FI en");
        Is("languages: a PC's cultures", string.Join(' ', new[] { "fi-FI", "pt-PT", "zh-TW", "zh-Hans-HK", "nn-NO", "es-419", "ru", "" }
            .Select(c => ConsoleLanguage.Parse(c)).Select(c => $"{c.Language}/{c.Region}")),
            "fi/FI pt/PT zh-Hant/TW zh-Hans/HK nb/NO es/ ru/ /");
        // This PC's own language, whatever it is.
        if (ConsoleLanguage.Language is { } own)
            Is("languages: chosen as the app writes it", ConsoleLanguage.Choose(new[] { "xx", own.ToUpperInvariant() }), own.ToUpperInvariant());
        Is("languages: none of the app's suits", ConsoleLanguage.Choose(new[] { "xx", "yy" }), "xx");
    }

    static void Crash()
    {
        string last = Path.Combine(AppContext.BaseDirectory, "last-exit.txt"), count = Path.Combine(AppContext.BaseDirectory, "crash-boxes.txt");
        File.Delete(count);
        File.WriteAllText(last, "status=-1073741819\nreason=A bad memory access\nat 0x82001234\nin adkmedia.dll\n");
        CrashReport.AppName = "Check";
        CrashEventArgs read = CrashReport.TakeLastExit();
        Is("last-exit.txt is read", (read.ExitCode, read.Reason, read.Details, read.WasLastRun), (-1073741819, "A bad memory access", "at 0x82001234\nin adkmedia.dll", true));
        Is("and gone", File.Exists(last), false);
        Is("its text", CrashReport.Texts(read), ("Check has stopped", "Last time, the app ended by itself: A bad memory access\nat 0x82001234\nin adkmedia.dll\nExit code 0xC0000005. Log: game:\\default.log.last"));
        Is("nothing more to read", CrashReport.TakeLastExit(), null);
        CrashEventArgs thrown;
        try
        {
            throw new InvalidOperationException(new string('m', 500) + "\nsecond line");
        }
        catch (Exception e)
        {
            thrown = CrashReport.FromException(e);
        }
        (string title, string text) = CrashReport.Texts(thrown);
        Is("a long message is cut", (text.Length <= CrashReport.MaxText, text.StartsWith("InvalidOperationException: mmm"), text.EndsWith("Exit code 1. Log: game:\\default.log")), (true, true, true));
        XboxApp.CrashText.Title = "{0} {7}";
        Is("a wrong format string loses nothing", CrashReport.Texts(thrown).Title, "Check");
        XboxApp.CrashText.Title = "{0} on pysähtynyt";
        Is("a language's own", CrashReport.Texts(thrown).Title, "Check on pysähtynyt");
        CrashReport.WriteLastExit(thrown);
        Is("written and read back", CrashReport.TakeLastExit().Reason, thrown.Reason);
        for (int i = 0; i < CrashReport.MaxInARow; i++)
        {
            CrashReport.TakeLastExit();
            CrashReport.Count();
        }
        CrashReport.TakeLastExit();
        CrashReport.Announce(thrown, null);
        Is("after three boxes in a row, none", thrown.ShowsBox, false);
        CrashReport.OnUnhandled(null, new UnhandledExceptionEventArgs(thrown.Exception, true));
        Is("nor a file for the next start", File.Exists(last), false);
        CrashReport.Settle(30_000);
        Is("half a minute isn't well yet", File.Exists(count), true);
        CrashReport.Settle(61_000);
        for (int i = 0; i < 100 && File.Exists(count); i++)
            Thread.Sleep(10);
        Is("a minute is", File.Exists(count), false);
        CrashReport.Announce(thrown, (_, e) => e.ShowsBox = false);
        Is("a handler turns the box off", thrown.ShowsBox, false);
    }

    // A folder with a Latin font, and two read later: the CJK font of the folder given with the most characters, and one more.
    static string PrepareFonts(string from, Dictionary<string, string> later)
    {
        string to = Path.Combine(AppContext.BaseDirectory, "Fonts");
        Directory.CreateDirectory(to);
        string Find(params string[] names) => names.Select(name => Path.Combine(from, name)).FirstOrDefault(File.Exists);
        string main = Find("NotoSans-Regular.ttf", "arial.ttf"), sc = Find("NotoSansSC-Avalonia.ttf", "simsunb.ttf"), kr = Find("NotoSansKR-Avalonia.ttf", "seguisym.ttf");
        if (main == null || sc == null || kr == null)
            return null;
        foreach (string file in new[] { main, sc, kr })
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)), true);
        later[FamilyOf(sc)] = Path.GetFileName(sc);
        later[FamilyOf(kr)] = Path.GetFileName(kr);
        return "Fonts";
    }

    static string FamilyOf(string file) => Path.GetFileName(file) switch
    {
        "NotoSansSC-Avalonia.ttf" => "Noto Sans SC", "NotoSansKR-Avalonia.ttf" => "Noto Sans KR", "simsunb.ttf" => "SimSun-ExtB", _ => "Segoe UI Symbol",
    };

    static void Fonts(Dictionary<string, string> later)
    {
        if (later.Count == 0)
        {
            Console.WriteLine("no fonts to check with");
            return;
        }
        string first = later.Keys.First(), second = later.Keys.Last();
        AppFonts fonts = AppFonts.Current;
        List<UnicodeRangeSegment> Of(string family) => FontCoverage.Read(Path.Combine(AppContext.BaseDirectory, "Fonts", later[family]));
        string Match(int c) => FontManager.Current.TryMatchCharacter(c, FontStyle.Normal, FontWeight.Normal, FontStretch.Normal, FontFamily.Default, null, out Typeface match) ? match.FontFamily.Name : "none";
        Match(0x10FFFD);
        Is("a character no font has reads none", (fonts.IsUnread(first), fonts.IsUnread(second)), (true, true));
        Is("a character of the first is found there", Match(Of(first)[^1].End), first);
        Is("without reading the second", (fonts.IsUnread(first), fonts.IsUnread(second)), (false, true));
        var one = new UnicodeRange(Of(first));
        Is("one only the second has", Match(Of(second).First(range => !one.IsInRange(range.End) && range.End > 0x2000).End), second);
        var lookups = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 1000; i++)
            Match(0x10FFFD);
        Console.WriteLine($"     a lookup of a character no font has, both fonts read: {lookups.Elapsed.TotalMilliseconds:0.0} us");
        foreach (string family in later.Keys)
        {
            var range = new UnicodeRange(Of(family));
            lookups.Restart();
            for (int i = 0; i < 1000; i++)
                range.IsInRange(0x10FFFD);
            Console.WriteLine($"     a scan of {family}'s ranges: {lookups.Elapsed.TotalMilliseconds:0.0} us");
        }
        foreach ((string family, string file) in later)
        {
            // The coverage against the font as Avalonia reads it.
            var watch = System.Diagnostics.Stopwatch.StartNew();
            List<UnicodeRangeSegment> ranges = FontCoverage.Read(Path.Combine(AppContext.BaseDirectory, "Fonts", file));
            double ms = watch.Elapsed.TotalMilliseconds;
            FontManager.Current.TryGetGlyphTypeface(new Typeface($"fonts:Check#{family}"), out GlyphTypeface typeface);
            var covered = new UnicodeRange(ranges);
            int wrong = 0, has = 0;
            for (int c = 0x20; c < 0x30000; c++)
            {
                bool glyph = typeface.CharacterToGlyphMap.TryGetGlyph(c, out ushort id) && id != 0;
                if (glyph)
                    has++;
                if (glyph != covered.IsInRange(c))
                    wrong++;
            }
            Is($"{file}'s characters ({has} in {ranges.Count} ranges, read in {ms:0.0} ms)", wrong, 0);
        }
        Console.WriteLine($"     ({first} was read ahead; {second} as it was asked for here)");
    }
}
