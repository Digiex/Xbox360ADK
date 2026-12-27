// The app on a PC (docs/desktop.md): the same content, controls and gamepad events in a window of Avalonia's own desktop
// platform. XboxApp.Run drives the console's GPU and XAM; RunDesktop lets Avalonia's dispatcher and renderer run, and
// once a frame does what Run's loop does for the app: polls the input and raises Frame.
//
// The app's screen stays Width by Height, scaled to the window. Input comes from:
// - Controllers: XInput's, up to four (XInput.cs), as the same GamePad events, and only while the window is the active
//   one. XInput gives a controller's state to every program, so a game started from the app would otherwise drive the
//   app too.
// - The keyboard: Avalonia's own key events. A key nothing handled acts as the controller's button it is on the console
//   (Keystrokes.cs), and types first where the focused control takes text. F11 and Alt+Enter: full screen.
// - The mouse: the kit's controls take clicks, hover and the wheel themselves; the right button, and a mouse's own
//   Back button, are B. The same on the console (MouseInput.cs).
using System;
using System.IO;
using System.Threading;
using Adk360.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;

namespace Adk360.Platform;

/// <summary>
/// How <see cref="XboxApp.RunDesktop{TApp}"/> shows the app on a PC.
/// </summary>
public sealed class DesktopOptions
{
    /// <summary>The window's title.</summary>
    public string Title { get; set; } = "";

    /// <summary>The window's and the taskbar's icon (an .ico or a PNG), or null.</summary>
    public Stream Icon { get; set; }

    /// <summary>Whether the window opens full screen. F11 and Alt+Enter change it.</summary>
    public bool FullScreen { get; set; }

    /// <summary>The splash screen's image, a PNG file, shown until the app's content is (<see cref="SplashScreen"/>);
    /// null for none.</summary>
    public string SplashImage { get; set; }

    /// <summary>Whether the PC's controllers are read; true unless set. False for a run with no window on the screen
    /// (Avalonia's headless platform, for tests): its window always counts as the active one, so a controller in use
    /// for something else on the PC would drive the app.</summary>
    public bool Controllers { get; set; } = true;

    /// <summary>Called with true or false when the user goes to full screen or back to a window.</summary>
    public Action<bool> FullScreenChanged { get; set; }
}

public static partial class XboxApp
{
    /// <summary>
    /// Whether the app runs on a PC, by <see cref="RunDesktop{TApp}"/>.
    /// </summary>
    public static bool IsDesktop { get; private set; }

    static DesktopOptions desktop;
    static long lastTick;

    /// <summary>
    /// Runs the app in a window on a PC until the window closes or <see cref="Exit"/> is called: what
    /// <see cref="Run{TApp}"/> does on the console. Call it from Main, on a thread marked [STAThread].
    /// </summary>
    /// <typeparam name="TApp">The app's <see cref="Application"/>.</typeparam>
    /// <param name="content">Makes the app's content, once Avalonia is set up.</param>
    /// <param name="configure">Chooses Avalonia's platform (UsePlatformDetect, of Avalonia.Desktop, which the kit
    /// doesn't reference) and sets up the app's fonts.</param>
    /// <param name="options">The window's title, icon and size; null for the defaults.</param>
    /// <returns>The code given to <see cref="Exit"/>, or 0 when the window was closed.</returns>
    public static int RunDesktop<TApp>(Func<Control> content, Action<AppBuilder> configure, DesktopOptions options = null)
        where TApp : Application, new()
    {
        ArgumentNullException.ThrowIfNull(configure);
        IsDesktop = true;
        desktop = options ?? new DesktopOptions();
        clock.Start();
        AppBuilder builder = AppBuilder.Configure<TApp>()
            .LogToTextWriter(Console.Out, Avalonia.Logging.LogEventLevel.Warning);
        configure(builder);
        builder.SetupWithoutStarting();
        Mark("Avalonia set up");

        // At a PC until a controller is touched.
        LastInput.Set(InputDevice.Keyboard);
        Overlay = new Panel();
        SplashScreen.DesktopImage = desktop.SplashImage;
        Control appContent = content();
        var screen = new Panel
        {
            Width = Width,
            Height = Height,
            ClipToBounds = true,
            Children = { SplashScreen.Wrap(new Panel { Children = { appContent, Overlay } }, null) },
        };
        Window = new Window
        {
            Title = desktop.Title,
            Icon = desktop.Icon == null ? null : new WindowIcon(desktop.Icon),
            Width = Width,
            Height = Height,
            MinWidth = Width / 4,
            MinHeight = Height / 4,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Background = Brushes.Black,
            Content = new Viewbox { Stretch = Stretch.Uniform, Child = screen },
        };
        if (desktop.FullScreen)
            Window.WindowState = WindowState.FullScreen;

        var pads = GamePads = new GamePadInputs { UserIndex = gamePadUserIndex };
        TakeDesktopInput(Window, pads);
        var poller = pads.Source = new InputPoller(pads);
        poller.Start();
        using var ended = new CancellationTokenSource();
        Window.Closed += (_, _) => ended.Cancel();
        Window.Show();
        Window.Activate();

        void Tick(TimeSpan _)
        {
            Step(pads);
            if (!ended.IsCancellationRequested)
                Window.RequestAnimationFrame(Tick);
        }
        Window.RequestAnimationFrame(Tick);
        // A minimised window may draw no frames: the app's own work (Frame) goes on, slower.
        var fallback = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        fallback.Tick += (_, _) =>
        {
            if (Environment.TickCount64 - lastTick >= 250)
                Step(pads);
        };
        fallback.Start();
        try
        {
            Dispatcher.UIThread.MainLoop(ended.Token);
        }
        finally
        {
            fallback.Stop();
            poller.Stop();
        }
        if (restarting && exitCode == 0)
            StartAgain();
        return exitCode ?? 0;
    }

    /// <summary>
    /// On a PC, goes to full screen, or back to a window.
    /// </summary>
    public static void ToggleFullScreen()
    {
        if (!IsDesktop || Window == null)
            return;
        bool full = Window.WindowState != WindowState.FullScreen;
        Window.WindowState = full ? WindowState.FullScreen : WindowState.Normal;
        desktop.FullScreenChanged?.Invoke(full);
    }

    static void Step(GamePadInputs pads)
    {
        lastTick = Environment.TickCount64;
        double now = Now;
        // Another window's input isn't the app's, as the Guide's isn't on the console: what was held is let go, and
        // nothing comes until everything on the controller has been let go after the window is active again.
        if (pads.Poll(Window, (long)now, !Window.IsActive || !desktop.Controllers) && ExitOnBackAndStart)
            Exit();
        RaiseFrame();
        SplashScreen.Rendering(now);
        Frames++;
        if (!firstPresented && Frames > 1)
        {
            firstPresented = true;
            Mark("first frame presented");
            Raise(FirstPresented);
        }
        if (exitCode != null)
            Window.Close();
    }

    static void TakeDesktopInput(Window window, GamePadInputs pads)
    {
        // Space types where text is taken, and is A where it isn't: which one is known only once its text has come.
        bool spaceDown = false;
        window.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (e.Handled || !(e.Key == Key.F11 || (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.Alt)))
                return;
            ToggleFullScreen();
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
        window.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            // A controller's button given to a control as a key (Adk360.Controls' PadKeys), not a typed one.
            if (e.KeyDeviceType == KeyDeviceType.Gamepad)
                return;
            if (e.Key == Key.Space && !e.Handled && e.KeyModifiers is KeyModifiers.None or KeyModifiers.Shift)
            {
                spaceDown = true;
                return;
            }
            e.Handled |= pads.KeyDown(e.Key, e.KeyModifiers, e.Handled, window, (long)Now);
        }, RoutingStrategies.Bubble, handledEventsToo: true);
        window.AddHandler(InputElement.TextInputEvent, (_, e) =>
        {
            if (e.Text != " " || !spaceDown)
                return;
            spaceDown = false;
            pads.KeyDown(Key.Space, KeyModifiers.None, e.Handled, window, (long)Now);
        }, RoutingStrategies.Bubble, handledEventsToo: true);
        window.AddHandler(InputElement.KeyUpEvent, (_, e) =>
        {
            if (e.KeyDeviceType == KeyDeviceType.Gamepad)
                return;
            if (e.Key == Key.Space)
                spaceDown = false;
            pads.KeyUp(e.Key, window, (long)Now);
        }, RoutingStrategies.Bubble, handledEventsToo: true);
        TakePointer(window);
    }

    // The mouse, on a PC and on the console: the right button, and a mouse's own Back button, are B. The right button
    // is first offered to what's under the pointer, as a request for its menu (PointerMenu): B only when nothing took it.
    internal static void TakePointer(Window window)
    {
        window.AddHandler(InputElement.PointerPressedEvent, (_, e) =>
        {
            LastInput.PointerUsed();
            PointerUpdateKind kind = e.GetCurrentPoint(window).Properties.PointerUpdateKind;
            if (kind is PointerUpdateKind.RightButtonPressed or PointerUpdateKind.XButton1Pressed)
            {
                if (kind != PointerUpdateKind.RightButtonPressed || !PointerMenu.Request(e))
                    PressButton(GamePadButton.B);
                e.Handled = true;
            }
        }, RoutingStrategies.Tunnel);
    }

    /// <summary>
    /// Presses a controller's button in the app and lets go of it, as a click on what stands for the button does: its
    /// events go to the focused control.
    /// </summary>
    /// <param name="button">The button.</param>
    public static void PressButton(GamePadButton button)
    {
        GamePadInput.Raise(Window, new GamePadButtonEventArgs(GamePad.ButtonDownEvent, button, false) { UserIndex = 0 });
        GamePadInput.Raise(Window, new GamePadButtonEventArgs(GamePad.ButtonUpEvent, button, false) { UserIndex = 0 });
    }

    /// <summary>
    /// Pulls a controller's trigger in the app and lets go of it, as <see cref="PressButton"/> presses a button.
    /// </summary>
    /// <param name="side">The left or the right trigger.</param>
    public static void PullTrigger(GamePadSide side)
    {
        GamePadInput.Raise(Window, new GamePadTriggerMovedEventArgs(side, 1) { UserIndex = 0 });
        GamePadInput.Raise(Window, new GamePadTriggerMovedEventArgs(side, 0) { UserIndex = 0 });
    }
}
