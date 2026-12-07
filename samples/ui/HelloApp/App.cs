// HelloApp: the smallest ADK app. A heading, a row of tiles the controller moves through, and a line saying what the
// controller last did. A picks a tile; BACK and START held together for a second end the app (XboxApp.Run's chord).
//
// An argument, a number of seconds, ends it after that long by itself, for a test run (tools\Build-XboxApp.ps1
// -Arguments 30, then tools\Run-OnDevkit.ps1).
using System;
using System.Collections.Generic;
using System.Globalization;
using Adk360.Controls;
using Adk360.Input;
using Adk360.Platform;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace HelloApp;

public class App : Application
{
    // The kit's theme: the app draws its own controls, and it starts sooner than with SimpleTheme (docs\getting-started.md).
    public override void Initialize() => Styles.Add(new XboxTheme());
}

// A tile: a coloured square with its number.
sealed class ColourTiles : ITileTemplate
{
    static readonly IBrush Selected = new SolidColorBrush(Color.FromRgb(0x10, 0x7C, 0x10));

    public Control Create(object item)
    {
        int n = (int)item;
        return new Border
        {
            Background = new SolidColorBrush(new HsvColor(1, n * 37 % 360, 0.55, 0.75).ToRgb()),
            BorderBrush = Brushes.Transparent,
            BorderThickness = new Thickness(6),
            Child = new TextBlock
            {
                Text = (n + 1).ToString(CultureInfo.InvariantCulture),
                FontSize = 40,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
    }

    public void SetSelected(Control tile, bool selected, bool focused) =>
        ((Border)tile).BorderBrush = selected && focused ? Selected : Brushes.Transparent;
}

public static class Program
{
    public static int Main(string[] args)
    {
        double seconds = args.Length > 0 ? double.Parse(args[0], CultureInfo.InvariantCulture) : 0;
        // The splash (SplashScreenImage.png) stays up until MainView is ready, not just until the first frame.
        SplashScreen.Hold(maxSeconds: 60);
        return XboxApp.Run<App>(() => MainView(seconds));
    }

    static Control MainView(double seconds)
    {
        var status = new TextBlock { FontSize = 22, Foreground = Brushes.Gainsboro, Text = "Move with the D-pad or the left stick; A picks a tile." };
        var grid = new TileGrid
        {
            Height = 220,
            TileWidth = 200,
            TileHeight = 200,
            Spacing = 20,
            Lines = 1,
            Direction = ScrollDirection.Horizontal,
            TileTemplate = new ColourTiles(),
        };
        var items = new List<object>();
        for (int i = 0; i < 30; i++)
            items.Add(i);
        grid.Items = items;
        grid.ItemInvoked += (_, e) => status.Text = $"Picked tile {(int)e.Item + 1}.";
        grid.SelectionChanged += (_, _) => status.Text = $"Tile {grid.SelectedIndex + 1} of {items.Count}.";

        var root = new StackPanel
        {
            Margin = new Thickness(80, 60),
            Spacing = 30,
            Children =
            {
                new TextBlock { Text = "Hello from the Xbox 360 Homebrew App Development Kit", FontSize = 40, Foreground = Brushes.White },
                grid,
                status,
                new TextBlock { Text = "Hold BACK and START to leave.", FontSize = 18, Foreground = Brushes.Gray },
            },
        };
        // Every controller event, shown as it comes: the routed events bubble up to the root.
        root.AddHandler(GamePad.ButtonDownEvent, (object _, GamePadButtonEventArgs e) =>
            Console.WriteLine($"button {e.Button}{(e.IsRepeat ? " (repeat)" : "")}"), handledEventsToo: true);
        FocusHelper.Focus(grid);
        // Ready once the view is laid out (background jobs run after layout). An app with data to load dismisses the
        // splash once the data is in, or holds it with SplashScreen.Hold(task).
        Dispatcher.UIThread.Post(SplashScreen.Dismiss, DispatcherPriority.Background);

        if (seconds > 0)
            DispatcherTimer.RunOnce(() =>
            {
                Console.WriteLine($"HelloApp: {XboxApp.Frames} frames, {XboxApp.Presented} presented, at tile {grid.SelectedIndex + 1}");
                XboxApp.Exit();
            }, TimeSpan.FromSeconds(seconds));
        return root;
    }
}
