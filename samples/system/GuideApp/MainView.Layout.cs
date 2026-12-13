// GuideApp's layout, in code: three buttons as a row of tiles, the answer under them, and the legend. What the view
// does is in MainView.cs.
using Adk360.Controls;
using Avalonia;
using Avalonia.Controls;

namespace GuideApp;

partial class MainView
{
    readonly TileGrid actions = new()
    {
        TileWidth = 300,
        TileHeight = 110,
        Spacing = 20,
        Lines = 1,
        Height = 130,
        Direction = ScrollDirection.Horizontal,
        // Room past the grid's edge for the selected tile, which grows by 6% from its centre: 9 pixels each side.
        PadOutside = 10,
    };
    readonly TextBlock answer = Palette.TextBlock("Pick one with A.", 24, Palette.SubText);
    readonly TextBlock available = Palette.TextBlock("", 18, Palette.SubText);

    void InitializeLayout()
    {
        Content = new StackPanel
        {
            Margin = new Thickness(80, 50),
            Spacing = 26,
            Children =
            {
                Palette.TextBlock("The console's dialogs", 40, Palette.Text),
                available,
                actions,
                answer,
                new ButtonLegend { Text = "A open" },
            },
        };
    }
}
