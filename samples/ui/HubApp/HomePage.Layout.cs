// The hub page's layout, in code: the colour grid, the list, the keyboard with what's typed above it, the hub around
// them with its logo, and the legend in the footer. What the page does is in HomePage.cs.
using System.Collections.Generic;
using Adk360.Controls;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace HubApp;

partial class HomePage
{
    public Hub Hub { get; private set; }
    public readonly TileGrid Colours = new()
    {
        TileWidth = 180,
        TileHeight = 180,
        Spacing = 16,
        Lines = 2,
        Direction = ScrollDirection.Horizontal,
        TileTemplate = new ColourTiles(),
        // Room past the grid's edge for the selected tile, which grows by 6% from its centre: 6 pixels each side.
        PadOutside = 6,
    };
    public readonly TileGrid List = new()
    {
        TileWidth = 620,
        TileHeight = 76,
        Spacing = 6,
        Lines = 1,
        Direction = ScrollDirection.Vertical,
    };
    public readonly OnScreenKeyboard Keyboard = new() { Height = 220 };
    public readonly ButtonLegend Legend = new() { FollowsFocus = true, HorizontalAlignment = HorizontalAlignment.Right };
    readonly TextBlock typed = Palette.TextBlock("", 26, Palette.Text);

    // The sections' contents, which the hub builds when a section first shows.
    static Control Padded(Control content) => new Border { Margin = new Thickness(64, 20, 64, 0), Child = content };
    Control TypeSection() => Padded(new StackPanel { Spacing = 20, Children = { typed, Keyboard } });

    void InitializeLayout(List<HubSection> sections)
    {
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
        Hub.Footer.Children.Clear();
        Hub.Footer.Children.Add(Legend);
        Content = Hub;
    }
}
