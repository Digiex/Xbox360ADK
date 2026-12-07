// HubApp: a dashboard-shaped app on the kit's controls. A hub of three sections (LB and RB, or the D-pad past a
// section's edge, move between them), pages by address with B for back, a dialog drawn over the app, the on-screen
// keyboard, and the button legend following the focus.
//
//   colours   a grid of tiles, two lines; A opens a page about the tile (/tile?n=7)
//   list      rows with an icon, two lines of text and a detail; A asks, in a dialog, whether to mark the row done
//   type      the on-screen keyboard; what's typed shows above it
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

// A colour tile: a square of its own colour with its number. The selection (an accent frame, the tile a little
// larger) is the kit's: TileTemplateBase, a tile made with NewTile and closed with Finish.
sealed class ColourTiles : TileTemplateBase
{
    public override Control Create(object item)
    {
        int n = (int)item;
        Grid tile = NewTile(new SolidColorBrush(Palette.FromHsv(n * 23 % 360, 0.55, 0.8)));
        TextBlock number = Palette.TextBlock((n + 1).ToString(CultureInfo.InvariantCulture), 34, Palette.Text);
        number.HorizontalAlignment = HorizontalAlignment.Center;
        number.VerticalAlignment = VerticalAlignment.Center;
        tile.Children.Add(number);
        return Finish(tile);
    }
}

// A row of the list section.
sealed class Task360
{
    public string Name;
    public string Where;
    public bool Done;
}

// The hub: one page, the app's first.
sealed class HomePage : AppPage
{
    public const string Path = "/";

    public readonly Hub Hub;
    public readonly TileGrid Colours, List;
    public readonly OnScreenKeyboard Keyboard = new() { Height = 220 };
    public readonly ButtonLegend Legend = new() { FollowsFocus = true, HorizontalAlignment = HorizontalAlignment.Right };
    readonly TextBlock typed = Palette.TextBlock("", 26, Palette.Text);
    readonly List<object> tasks = new();

    public HomePage()
    {
        Colours = new TileGrid
        {
            TileWidth = 180,
            TileHeight = 180,
            Spacing = 16,
            Lines = 2,
            Direction = ScrollDirection.Horizontal,
            TileTemplate = new ColourTiles(),
            Items = Numbers(40),
        };
        ButtonLegend.SetAButtonText(Colours, "open");
        Colours.ItemInvoked += (_, e) => Frame.Navigate(TilePage.Path + "?n=" + (int)e.Item);

        string[] names = { "Water the plants", "Back up saves", "Clear the cache", "Update the dashboard", "Sort the games",
            "Charge the controllers", "Call the shop", "Read the manual" };
        foreach (string name in names)
            tasks.Add(new Task360 { Name = name, Where = "added today" });
        List = new TileGrid
        {
            TileWidth = 620,
            TileHeight = 76,
            Spacing = 6,
            Lines = 1,
            Direction = ScrollDirection.Vertical,
            TileTemplate = new RowTemplate(item =>
            {
                var task = (Task360)item;
                return new RowData { Title = task.Name, Subtitle = task.Where, Detail = task.Done ? "done" : "", Dimmed = task.Done, ArtSeed = (uint)task.Name.GetHashCode() };
            }),
            Items = tasks,
        };
        ButtonLegend.SetAButtonText(List, "done?");
        List.ItemInvoked += async (_, e) => await AskDone((Task360)e.Item);

        Keyboard.TextChanged += (_, _) => typed.Text = Keyboard.Text;

        var sections = new List<HubSection>
        {
            new() { Id = "colours", Header = "colours", Build = section => { section.Grid = Colours; return Padded(Colours); } },
            new() { Id = "list", Header = "list", Build = section => { section.Grid = List; return Padded(List); } },
            new()
            {
                Id = "type",
                Header = "type",
                Build = section => Padded(new StackPanel { Spacing = 20, Children = { typed, Keyboard } }),
                Activate = () => FocusHelper.Focus(Keyboard),
            },
        };
        Hub = new Hub(sections, null)
        {
            Logo = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    Palette.TextBlock("hub", 30, Palette.Text),
                    Palette.TextBlock("app", 30, Palette.Accent),
                },
            },
        };
        // The footer's legend says what the focused control does: each control's A, B, X and Y texts, and the
        // hub's own MoreText, inherited by every section.
        ButtonLegend.SetMoreText(Hub, "LB RB  sections");
        ButtonLegend.SetAButtonText(Keyboard, "type");
        ButtonLegend.SetXButtonText(Keyboard, "delete");
        Hub.Footer.Children.Clear();
        Hub.Footer.Children.Add(Legend);
        Content = Hub;
    }

    static List<object> Numbers(int count)
    {
        var items = new List<object>();
        for (int i = 0; i < count; i++)
            items.Add(i);
        return items;
    }

    static Control Padded(Control content) => new Border { Margin = new Thickness(64, 20, 64, 0), Child = content };

    async Task AskDone(Task360 task)
    {
        int? answer = await OverlayDialog.ShowAsync(task.Name, task.Done ? "Mark it as not done?" : "Mark it as done?",
            new[] { "Yes", "No" }, focusButton: 1);
        if (answer == 0)
        {
            task.Done = !task.Done;
            int at = List.SelectedIndex;
            List.ShowItems(new List<object>(tasks), at, 0);
        }
        FocusHelper.Focus(List);
    }
}

// A tile's page: its colour, large. B goes back (the frame takes it).
sealed class TilePage : AppPage
{
    public const string Path = "/tile";
    public int Number { get; private set; }

    protected override void OnNavigatedTo(NavigationArgs e)
    {
        Number = e.Query.TryGetValue("n", out string n) ? int.Parse(n, CultureInfo.InvariantCulture) : 0;
        var swatch = new Border
        {
            Width = 360,
            Height = 360,
            Background = new SolidColorBrush(Palette.FromHsv(Number * 23 % 360, 0.55, 0.8)),
            Child = Palette.TextBlock((Number + 1).ToString(CultureInfo.InvariantCulture), 120, Palette.Text),
        };
        var legend = new ButtonLegend();
        ButtonLegend.SetBButtonText(this, "back");
        Content = new StackPanel
        {
            Margin = new Thickness(64, 48),
            Spacing = 24,
            Children = { Palette.TextBlock("tile " + (Number + 1), 40, Palette.Text), swatch, legend },
        };
        Focusable = true;
        FocusHelper.Focus(this);
    }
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
