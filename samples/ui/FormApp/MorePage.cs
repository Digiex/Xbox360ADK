// FormApp's third page: controls XboxTheme has no template of its own for. They take Avalonia's SimpleTheme's, which
// XboxTheme makes when the first of them is shown: this page, not the app's start, pays for it.
using System;
using Adk360.Controls;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace FormApp;

public class MorePage : UserControl
{
    public readonly TreeView Tree = new() { Height = 220 };
    public readonly NumericUpDown Number = new() { Minimum = 0, Maximum = 10, Value = 3, Increment = 1, FormatString = "0" };
    public readonly Calendar Calendar = new() { DisplayDate = new DateTime(2026, 1, 15), SelectedDate = new DateTime(2026, 1, 15) };
    public readonly DatePicker Date = new() { SelectedDate = new DateTimeOffset(2026, 1, 15, 0, 0, 0, TimeSpan.Zero) };
    public readonly Menu Menu = new();

    public MorePage()
    {
        Menu.Items.Add(new MenuItem { Header = "File", Items = { new MenuItem { Header = "Open" }, new MenuItem { Header = "Save" } } });
        Menu.Items.Add(new MenuItem { Header = "View", Items = { new MenuItem { Header = "Large" }, new MenuItem { Header = "Small" } } });
        foreach (string drive in new[] { "Hard drive", "USB drive" })
        {
            var node = new TreeViewItem { Header = drive, IsExpanded = drive == "Hard drive" };
            foreach (string folder in new[] { "Apps", "Music", "Videos" })
                node.Items.Add(new TreeViewItem { Header = folder });
            Tree.Items.Add(node);
        }
        var left = new StackPanel { Spacing = 12, Width = 470, Children = { Menu, Tree, Number, Date } };
        var right = new StackPanel { Spacing = 12, Margin = new Thickness(60, 0, 0, 0), Children = { Calendar } };
        Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { left, right } };
    }
}
