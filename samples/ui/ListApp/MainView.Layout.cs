// ListApp's layout, in code: the heading, the count, the list and the legend. What the view does is in MainView.cs.
using Adk360.Controls;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace ListApp;

partial class MainView
{
    readonly TextBlock count = Palette.TextBlock("", 22, Palette.SubText);
    readonly TileGrid list = new()
    {
        TileWidth = 900,
        TileHeight = 76,
        Spacing = 6,
        Lines = 1,
        Direction = ScrollDirection.Vertical,
    };
    readonly ButtonLegend legend = new() { Text = "A mark   LB RB page" };

    void InitializeLayout()
    {
        var root = new Grid { Margin = new Thickness(80, 50), RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto") };
        root.Children.Add(Palette.TextBlock("A thousand rows", 40, Palette.Text));
        count.Margin = new Thickness(0, 8, 0, 20);
        Grid.SetRow(count, 1);
        root.Children.Add(count);
        Grid.SetRow(list, 2);
        root.Children.Add(list);
        legend.Margin = new Thickness(0, 16, 0, 0);
        legend.HorizontalAlignment = HorizontalAlignment.Right;
        Grid.SetRow(legend, 3);
        root.Children.Add(legend);
        Content = root;
    }
}
