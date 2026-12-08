// HubApp: a dashboard-shaped app on the kit's controls. A hub of three sections (LB and RB, or the D-pad past a
// section's edge, move between them), pages by address with B for back, a dialog drawn over the app, the on-screen
// keyboard, and the button legend following the focus.
//
//   colours   a grid of tiles, two lines; A opens a page about the tile (/tile?n=7)
//   list      rows with an icon, two lines of text and a detail; A asks, in a dialog, whether to mark the row done
//   type      the on-screen keyboard; what's typed shows above it
//
// The pages are HomePage.cs and TilePage.cs, each with its layout beside it (HomePage.Layout.cs, TilePage.Layout.cs).
//
// An argument, a number of seconds, runs a short script through all of that instead (the controller's events raised
// in code), writes what it saw to the log, and ends: tools\Build-XboxApp.ps1 -Arguments 40, then
// tools\Run-OnDevkit.ps1.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using Adk360.Controls;
using Adk360.Input;
using Adk360.Platform;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace HubApp;

public class App : Application
{
    // The kit's theme: everything here is the kit's controls, panels and text (docs\getting-started.md).
    public override void Initialize() => Styles.Add(new XboxTheme());
}

public static class Program
{
    static AppFrame frame;

    public static int Main(string[] args)
    {
        double seconds = args.Length > 0 ? double.Parse(args[0], CultureInfo.InvariantCulture) : 0;
        return XboxApp.Run<App>(() =>
        {
            frame = new AppFrame { Background = new SolidColorBrush(Color.FromRgb(0x10, 0x14, 0x1A)) };
            frame.Register(HomePage.Path, () => new HomePage());
            frame.Register(TilePage.Path, () => new TilePage());
            frame.Navigate(HomePage.Path);
            if (seconds > 0)
                Dispatcher.UIThread.Post(async () => await Script(seconds), DispatcherPriority.Background);
            return frame;
        });
    }

    // The tour the argument asks for: each step a controller event, as a person would press it.
    static async Task Script(double seconds)
    {
        int passed = 0, checks = 0;
        void Check(string what, bool ok, string detail = "")
        {
            checks++;
            passed += ok ? 1 : 0;
            Console.WriteLine($"HubApp: {(ok ? "PASS" : "FAIL")} {what}{(detail.Length > 0 ? ": " + detail : "")}");
        }
        static void Press(GamePadButton button) =>
            GamePadInput.Target(XboxApp.Window)?.RaiseEvent(new GamePadButtonEventArgs(GamePad.ButtonDownEvent, button, false));
        static Task Wait(double ms)
        {
            var done = new TaskCompletionSource();
            DispatcherTimer.RunOnce(() => done.SetResult(), TimeSpan.FromMilliseconds(ms));
            return done.Task;
        }

        var start = DateTime.UtcNow;
        try
        {
            await Wait(1500);
            var home = (HomePage)frame.Page;
            Check("the hub shows its first section", home.Hub.Current == 0 && home.Colours.IsKeyboardFocusWithin);
            Check("the legend says what A does on a tile", home.Legend.Text == "A open   LB RB  sections", home.Legend.Text);

            Press(GamePadButton.DPadRight);
            Press(GamePadButton.DPadDown);
            await Wait(400);
            Check("the D-pad moves through the tiles", home.Colours.SelectedIndex > 0, "tile " + (home.Colours.SelectedIndex + 1));
            int picked = home.Colours.SelectedIndex;
            Press(GamePadButton.A);
            await Wait(800);
            Check("A opens the tile's page", frame.Page is TilePage tile && tile.Number == picked, frame.Page?.Address);
            Press(GamePadButton.B);
            await Wait(800);
            Check("B comes back to the hub", frame.Page is HomePage);
            home = (HomePage)frame.Page;

            Press(GamePadButton.RightShoulder);
            await Wait(1200);
            Check("RB moves to the list", home.Hub.Current == 1 && home.List.IsKeyboardFocusWithin);
            Check("the legend follows the focus to the list", home.Legend.Text == "A done?   LB RB  sections", home.Legend.Text);
            Press(GamePadButton.A);
            await Wait(600);
            Check("A on a row asks in a dialog", OverlayDialog.Current != null);
            Press(GamePadButton.DPadLeft);
            Press(GamePadButton.A);
            await Wait(600);
            Check("Yes marks the row done", OverlayDialog.Current == null && ((Task360)home.List.SelectedItem).Done);

            Press(GamePadButton.RightShoulder);
            await Wait(1200);
            Check("RB moves to the keyboard", home.Hub.Current == 2 && home.Keyboard.IsKeyboardFocusWithin);
            Check("the legend follows the focus to the keyboard", home.Legend.Text == "A type   X delete   Y keyboard   LB RB  sections", home.Legend.Text);
            Press(GamePadButton.A);
            Press(GamePadButton.DPadRight);
            Press(GamePadButton.A);
            await Wait(400);
            Check("A types on the keyboard", home.Keyboard.Text.Length == 2, "'" + home.Keyboard.Text + "'");
        }
        catch (Exception e)
        {
            Check("the script ran", false, e.ToString());
        }
        Console.WriteLine($"HubApp: {passed} of {checks} passed; {XboxApp.Frames} frames, {XboxApp.Presented} presented");
        double left = seconds * 1000 - (DateTime.UtcNow - start).TotalMilliseconds;
        if (left > 0)
            await Wait(left);
        XboxApp.Exit(passed == checks ? 0 : 1);
    }
}
