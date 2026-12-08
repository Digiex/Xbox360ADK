// HelloApp's view: the tiles' items, what the controller did, and the timed end of a test run. Its layout is in
// MainView.Layout.cs.
using System;
using System.Collections.Generic;
using Adk360.Controls;
using Adk360.Input;
using Adk360.Platform;
using Avalonia.Controls;
using Avalonia.Threading;

namespace HelloApp;

sealed partial class MainView : UserControl
{
    readonly List<object> items = new();

    public MainView(double seconds)
    {
        InitializeLayout();
        for (int i = 0; i < 30; i++)
            items.Add(i);
        grid.Items = items;
        grid.ItemInvoked += (_, e) => status.Text = $"Picked tile {(int)e.Item + 1}.";
        grid.SelectionChanged += (_, _) => status.Text = $"Tile {grid.SelectedIndex + 1} of {items.Count}.";

        // Every controller event, shown as it comes: the routed events bubble up to the view.
        AddHandler(GamePad.ButtonDownEvent, (object _, GamePadButtonEventArgs e) =>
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
    }
}
