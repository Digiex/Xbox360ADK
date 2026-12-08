// HelloXaml's view: the code behind MainView.axaml, the same as HelloApp's MainView.cs. InitializeComponent, made by
// Avalonia's source generator, builds the tree the XAML compiler compiled and sets the named fields (Tiles, Status).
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

namespace HelloXaml;

// A tile: a coloured square with its number.
public sealed class ColourTiles : ITileTemplate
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

public sealed partial class MainView : UserControl
{
    readonly List<object> items = new();

    // For the XAML previewer and the compiler, which want a constructor without arguments.
    public MainView() : this(0)
    {
    }

    public MainView(double seconds)
    {
        XboxApp.Mark("MainView: InitializeComponent");
        InitializeComponent();
        XboxApp.Mark("MainView: InitializeComponent done");
        for (int i = 0; i < 30; i++)
            items.Add(i);
        Tiles.Items = items;
        Tiles.ItemInvoked += (_, e) => Status.Text = $"Picked tile {(int)e.Item + 1}.";
        Tiles.SelectionChanged += (_, _) => Status.Text = $"Tile {Tiles.SelectedIndex + 1} of {items.Count}.";
        AddHandler(GamePad.ButtonDownEvent, (object _, GamePadButtonEventArgs e) =>
            Console.WriteLine($"button {e.Button}{(e.IsRepeat ? " (repeat)" : "")}"), handledEventsToo: true);
        FocusHelper.Focus(Tiles);
        // Ready once the view is laid out (background jobs run after layout).
        Dispatcher.UIThread.Post(SplashScreen.Dismiss, DispatcherPriority.Background);
        XboxApp.FirstPresented += () => XboxApp.Mark("HelloXaml: first frame presented");

        if (seconds > 0)
            DispatcherTimer.RunOnce(() =>
            {
                Console.WriteLine($"HelloXaml: {XboxApp.Frames} frames, {XboxApp.Presented} presented, at tile {Tiles.SelectedIndex + 1}");
                XboxApp.Exit();
            }, TimeSpan.FromSeconds(seconds));
    }
}
