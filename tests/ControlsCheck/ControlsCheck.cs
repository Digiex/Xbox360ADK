// Checks the kit's controls and the console's own dialogs on the console, as an app runs them (XboxApp.Run), and logs
// PASS or FAIL for each check, then "ControlsCheck: N of M passed".
//
// 1. DllImport by ordinal, as Silverlight titles had it: xboxkrnl.exe's XexGetModuleHandle (#405), XAM there
//    (Guide.IsAvailable), a module that isn't there and an ordinal nothing exports (each an exception, not a crash),
//    and a DLL beside the title loaded on first use (https360.dll's #1, its version; unrar360.dll's base is taken).
// 2. ButtonLegend following the focus between two grids with their own texts.
// 3. OverlayDialog answered by scripted controller events: D-pad down then A, and B.
// 4. OnScreenKeyboard: keys pressed, and X deleting.
// 5. Marquee: a long title scrolls once its tile is selected.
// 6. XAM's message box (Guide.ShowMessageBoxAsync), then its keyboard (Guide.ShowKeyboardAsync): each opens (XAM's
//    XN_SYS_UI), XAM draws it and the screen shows its surface, and frames keep presenting under it. A person answers
//    it on the console, or it times out after the seconds given. What was pressed or typed is logged; a time-out is no failure, as no one may be there.
//
// Arguments: the seconds each XAM dialog waits for a person (default 20).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Adk360.Controls;
using Adk360.Input;
using Adk360.Platform;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Themes.Simple;
using Avalonia.Threading;

namespace ControlsCheck;

public class App : Application
{
    public override void Initialize() => Styles.Add(new SimpleTheme());
}

sealed class LabelTiles : ITileTemplate
{
    public Control Create(object item) => new Border
    {
        Background = Palette.Panel,
        Child = Palette.TextBlock((string)item, 20, Palette.Text),
    };

    public void SetSelected(Control tile, bool selected, bool focused) =>
        ((Border)tile).Background = selected && focused ? Palette.Accent : Palette.Panel;
}

public static class Program
{
    [DllImport("xboxkrnl.exe", EntryPoint = "#405", CharSet = CharSet.Ansi)]
    static extern int XexGetModuleHandle(string name, out nint handle);

    [DllImport("nothere360.dll", EntryPoint = "#1")]
    static extern int NotThere();

    [DllImport("xam.xex", EntryPoint = "#65000")]
    static extern int NoSuchExport();

    [DllImport("unrar360.dll", EntryPoint = "#1")]
    static extern uint unrar360_version();

    [DllImport("https360.dll", EntryPoint = "#1")]
    static extern uint https360_version();

    static int passed, checks;
    static double dialogSeconds = 20;
    static readonly StackPanel log = new() { Spacing = 4 };

    public static int Main(string[] args)
    {
        if (args.Length > 0)
            dialogSeconds = double.Parse(args[0], CultureInfo.InvariantCulture);
        return XboxApp.Run<App>(MainView);
    }

    static void Check(string what, bool ok, string detail = "")
    {
        checks++;
        if (ok)
            passed++;
        string line = $"{(ok ? "PASS" : "FAIL")} {what}{(detail.Length > 0 ? ": " + detail : "")}";
        Console.WriteLine("ControlsCheck: " + line);
        log.Children.Add(Palette.TextBlock(line, 16, ok ? Palette.SubText : Brushes.OrangeRed));
    }

    static void Note(string line)
    {
        Console.WriteLine("ControlsCheck: " + line);
        log.Children.Add(Palette.TextBlock(line, 16, Palette.SubText));
    }

    static Task Wait(double ms)
    {
        var done = new TaskCompletionSource();
        DispatcherTimer.RunOnce(() => done.SetResult(), TimeSpan.FromMilliseconds(ms));
        return done.Task;
    }

    static void Press(GamePadButton button) =>
        GamePadInput.Target(XboxApp.Window)?.RaiseEvent(new GamePadButtonEventArgs(GamePad.ButtonDownEvent, button, false));

    static Control MainView()
    {
        var first = new TileGrid { Height = 60, TileWidth = 160, TileHeight = 50, Spacing = 8, Lines = 1, Direction = ScrollDirection.Horizontal, TileTemplate = new LabelTiles(), Items = new List<object> { "one", "two", "three" } };
        var second = new TileGrid { Height = 60, TileWidth = 160, TileHeight = 50, Spacing = 8, Lines = 1, Direction = ScrollDirection.Horizontal, TileTemplate = new LabelTiles(), Items = new List<object> { "four", "five" } };
        ButtonLegend.SetAButtonText(first, "play");
        ButtonLegend.SetYButtonText(first, "search");
        ButtonLegend.SetAButtonText(second, "open");
        ButtonLegend.SetBButtonText(second, "back");
        var legend = new ButtonLegend { FollowsFocus = true };

        var keyboard = new OnScreenKeyboard { Height = 180 };
        var typed = Palette.TextBlock("", 22, Palette.Text);
        keyboard.TextChanged += (_, _) => typed.Text = keyboard.Text;

        var name = Palette.TextBlock("A title far too long for its tile, so the marquee has to scroll it", 20, Palette.Text);
        var marqueeTile = new Border { Width = 220, Height = 40, Background = Palette.Panel };
        Marquee marquee = Marquee.On(marqueeTile, name);
        marqueeTile.Child = marquee;

        var root = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,*"),
            Margin = new Thickness(60, 40),
        };
        var left = new StackPanel
        {
            Spacing = 14,
            Children = { Palette.TextBlock("ControlsCheck", 32, Palette.Text), first, second, legend, keyboard, typed, marqueeTile },
        };
        root.Children.Add(left);
        Grid.SetColumn(log, 1);
        root.Children.Add(log);

        Dispatcher.UIThread.Post(async () =>
        {
            try
            {
                await Script(first, second, legend, keyboard, marquee);
            }
            catch (Exception e)
            {
                Check("the script ran to its end", false, e.ToString());
            }
            Console.WriteLine($"ControlsCheck: {passed} of {checks} passed; {XboxApp.Frames} frames, {XboxApp.Presented} presented");
            await Wait(1500);
            XboxApp.Exit(passed == checks ? 0 : 1);
        }, DispatcherPriority.Background);
        return root;
    }

    static async Task Script(TileGrid first, TileGrid second, ButtonLegend legend, OnScreenKeyboard keyboard, Marquee marquee)
    {
        await Wait(500);

        // 1. DllImport by ordinal.
        int status = XexGetModuleHandle("xam.xex", out nint handle);
        Check("xboxkrnl.exe #405 XexGetModuleHandle(xam.xex)", status == 0 && handle != 0, $"status 0x{status:X8}, handle 0x{handle:X8}");
        Check("Guide.IsAvailable (xam.xex by ordinal)", Guide.IsAvailable);
        Check("a module that isn't there throws", Throws<DllNotFoundException>(() => NotThere()));
        Check("an ordinal nothing exports throws", Throws<EntryPointNotFoundException>(() => NoSuchExport()));
        try
        {
            uint version = https360_version();
            Check("https360.dll loaded beside the title, #1", version != 0, $"version 0x{version:X8}");
        }
        catch (Exception e)
        {
            Check("https360.dll loaded beside the title, #1", false, e.GetType().Name + ": " + e.Message);
        }
        // Unrar360 is built at 0x8C000000, which the console has taken in a title's process (the kernel refuses it
        // with STATUS_CONFLICTING_ADDRESSES, as it did under Silverlight): a DllNotFoundException, not a crash.
        try
        {
            Note($"unrar360.dll #1: version 0x{unrar360_version():X8}");
        }
        catch (DllNotFoundException)
        {
            Note("unrar360.dll: not loaded (its base address, 0x8C000000, is taken)");
        }

        // 2. ButtonLegend follows the focus.
        FocusHelper.Focus(first);
        await Wait(400);
        string text = legend.Text;
        Check("the legend shows the first grid's buttons", text.Contains("A play") && text.Contains("Y search") && !text.Contains("open"), text);
        FocusHelper.Focus(second);
        await Wait(400);
        text = legend.Text;
        Check("the legend follows the focus to the second grid", text.Contains("A open") && text.Contains("B back") && !text.Contains("play"), text);

        // 3. OverlayDialog by the controller.
        Task<int?> answer = OverlayDialog.ShowAsync("Overlay", "Scripted: down, then A.", new[] { "First", "Second", "Third" });
        await Wait(400);
        Press(GamePadButton.DPadDown);
        await Wait(100);
        Press(GamePadButton.A);
        await Wait(200);
        Check("an overlay dialog answers D-pad down then A with 1", answer.IsCompleted && answer.Result == 1, answer.IsCompleted ? $"{answer.Result}" : "no answer");
        answer = OverlayDialog.ShowAsync("Overlay", "Scripted: B.", new[] { "OK" });
        await Wait(400);
        Press(GamePadButton.B);
        await Wait(200);
        Check("an overlay dialog answers B with nothing", answer.IsCompleted && answer.Result == null, answer.IsCompleted ? $"{answer.Result}" : "no answer");
        Check("the focus came back to the grid", GamePadInput.Target(XboxApp.Window) == second);

        // 4. OnScreenKeyboard.
        foreach (string key in new[] { "X", "B", "O", "X", OnScreenKeyboard.Space, "3" })
            keyboard.Press(key);
        FocusHelper.Focus(keyboard);
        await Wait(400);
        Press(GamePadButton.X);
        await Wait(100);
        Check("the keyboard typed and X deleted", keyboard.Text == "XBOX ", $"'{keyboard.Text}'");

        // 5. Marquee.
        marquee.SetSelected(true);
        await Wait(Marquee.Wait.TotalMilliseconds + 1500);
        Check("the marquee scrolls its long title", marquee.IsScrolling && marquee.Offset < -10, $"offset {marquee.Offset:0.0}");
        marquee.SetSelected(false);

        // 6. XAM's message box, then its keyboard: each opens (XAM says its UI is up), XAM draws it and the screen
        // shows XAM's surface, and frames keep presenting; then a person answers it or it times out.
        bool boxDone = await XamDialog("XAM's message box",
            () => Guide.ShowMessageBoxAsync("ControlsCheck", $"XAM's message box. Press any of its buttons within {dialogSeconds:0} seconds.",
                new[] { "First", "Second", "Third" }, focusButton: 1),
            dialog => dialog.IsCompleted ? (dialog.Result == null ? "cancelled" : $"button {dialog.Result}") : "");
        if (!boxDone)
            return;
        await XamDialog("XAM's keyboard",
            () => Guide.ShowKeyboardAsync("ControlsCheck", $"XAM's keyboard. Type something and accept it within {dialogSeconds:0} seconds.", "xbox"),
            dialog => dialog.IsCompleted ? (dialog.Result == null ? "cancelled" : $"'{dialog.Result}'") : "");
    }

    // Opens a dialog of XAM's and checks it showed; false if it's still up at the end (nothing more can open).
    static async Task<bool> XamDialog<T>(string name, Func<Task<T>> open, Func<Task<T>, string> answer)
    {
        // XAM refuses a dialog for a moment after one closes.
        for (int i = 0; i < 40 && Guide.IsVisible; i++)
            await Wait(100);
        await Wait(600);
        var (_, flips0, _, frames0, draws0) = XboxApp.Gpu.DisplayStats();
        int presentedBefore = XboxApp.Presented;
        Task<T> dialog = open();
        await Wait(2500);
        var (_, flips, _, frames, draws) = XboxApp.Gpu.DisplayStats();
        int presented = XboxApp.Presented - presentedBefore;
        Check($"{name}: XAM says its UI is up", Guide.IsSystemUiOpen && !dialog.IsCompleted, dialog.IsCompleted ? "already answered: " + answer(dialog) : "");
        Check($"{name}: frames kept presenting", presented >= 75, $"{presented} in 2.5 s");
        Check($"{name}: XAM drew it and the screen showed it", draws > draws0 && frames > frames0,
            $"{flips - flips0} flips, {frames - frames0} showed XAM's surface, XAM drew in {draws - draws0}");
        if (name.Contains("message"))
            Check($"{name}: a second dialog while one is up throws", ThrowsAsync<GuideAlreadyVisibleException>(() => Guide.ShowKeyboardAsync("x", "x")));
        double waited = 0;
        while (!dialog.IsCompleted && waited < dialogSeconds * 1000)
        {
            await Wait(250);
            waited += 250;
        }
        Note($"{name}: {(dialog.IsCompleted ? answer(dialog) : "no answer in time (no one pressed; left up)")}");
        return dialog.IsCompleted;
    }
    static bool Throws<T>(Action action) where T : Exception
    {
        try
        {
            action();
            return false;
        }
        catch (T)
        {
            return true;
        }
        catch (Exception e)
        {
            Note($"threw {e.GetType().Name} instead: {e.Message}");
            return false;
        }
    }

    static bool ThrowsAsync<T>(Func<Task> start) where T : Exception => Throws<T>(() => _ = start());
}
