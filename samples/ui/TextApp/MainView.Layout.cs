// TextApp's layout, in code: a column of sizes and weights, a paragraph that wraps, a line cut short, and a list of
// rows whose long lines scroll in a Marquee. What the view does is in MainView.cs.
using Adk360.Controls;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace TextApp;

partial class MainView
{
    const string Long = "A line far too long for the room it has, so it's cut short with an ellipsis and, while its row is selected, scrolls to show the rest.";

    readonly TileGrid rows = new()
    {
        TileWidth = 520,
        TileHeight = 64,
        Spacing = 6,
        Lines = 1,
        Height = 290,
        Direction = ScrollDirection.Vertical,
        // Room past the grid's edge for the selected row, which grows by 6% from its centre: 16 pixels each side.
        PadOutside = 16,
    };

    static TextBlock Sample(string text, double size, FontWeight weight) =>
        new TextLabel { Text = text, FontSize = size, FontWeight = weight, Foreground = Palette.Text };

    void InitializeLayout()
    {
        var sizes = new StackPanel
        {
            Spacing = 6,
            Children =
            {
                Sample("Light, 18", 18, FontWeight.Light),
                Sample("Regular, 22", 22, FontWeight.Normal),
                Sample("Semibold, 28", 28, FontWeight.SemiBold),
                Sample("Bold, 36", 36, FontWeight.Bold),
                Sample("Black, 48", 48, FontWeight.Black),
            },
        };
        var paragraph = new TextLabel
        {
            Text = "Text wraps at the width it's given. TextLabel is the kit's TextBlock: it measures text once and keeps " +
                   "the result while the text and its width stay the same, which the console's slower processor notices.",
            FontSize = 20,
            Foreground = Palette.SubText,
            TextWrapping = TextWrapping.Wrap,
            Width = 520,
        };
        var trimmed = new TextLabel
        {
            Text = Long,
            FontSize = 20,
            Foreground = Palette.SubText,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Width = 520,
        };
        var right = new StackPanel { Spacing = 18, Children = { paragraph, trimmed, rows } };
        Content = new StackPanel
        {
            Margin = new Thickness(80, 50),
            Spacing = 24,
            Children =
            {
                Palette.TextBlock("Text", 40, Palette.Text),
                new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 80, Children = { sizes, right } },
            },
        };
    }
}
