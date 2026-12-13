// HelloApp's view, laid out in code: the heading, the row of tiles, the status line and the hint. What the view does is
// in MainView.cs. The same view in XAML is samples\xaml\HelloXaml.
using Adk360.Controls;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace HelloApp;

partial class MainView
{
    readonly TextBlock status = new() { FontSize = 22, Foreground = Brushes.Gainsboro, Text = "Move with the D-pad or the left stick; A picks a tile." };
    readonly TileGrid grid = new()
    {
        Height = 220,
        TileWidth = 200,
        TileHeight = 200,
        Spacing = 20,
        Lines = 1,
        Direction = ScrollDirection.Horizontal,
        TileTemplate = new ColourTiles(),
        // Room past the grid's edge for the selected tile, which grows by 6% from its centre: 6 pixels each side.
        PadOutside = 6,
    };

    void InitializeLayout()
    {
        Content = new StackPanel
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
    }
}
