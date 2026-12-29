// GuideApp's layout, in code: its buttons as a grid of tiles that scrolls sideways, the answer under them, and the legend. What the view
// does is in MainView.cs.
using Adk360.Controls;
using Avalonia;
using Avalonia.Controls;

namespace GuideApp;

partial class MainView
{
    readonly TileGrid actions = new()
    {
        TileWidth = 268,
        TileHeight = 110,
        Spacing = 16,
        Lines = 2,
        Direction = ScrollDirection.Horizontal,
    };
    readonly TextBlock answer = new TextLabel { Text = "Pick one with A.", FontSize = 24, Foreground = Palette.SubText, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
    readonly TextBlock available = Palette.TextBlock("", 18, Palette.SubText);

    void InitializeLayout()
    {
        Content = new StackPanel
        {
            Margin = new Thickness(80, 50),
            Spacing = 26,
            Children =
            {
                Palette.TextBlock("The console's own features", 40, Palette.Text),
                available,
                actions,
                answer,
                new ButtonLegend { Text = "A open" },
            },
        };
    }
}
