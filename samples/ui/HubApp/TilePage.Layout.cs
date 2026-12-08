// A tile's page, laid out in code: its name, its colour as a large swatch with its number, and the legend. What the
// page does is in TilePage.cs.
using System.Globalization;
using Adk360.Controls;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace HubApp;

partial class TilePage
{
    void InitializeLayout()
    {
        var swatch = new Border
        {
            Width = 360,
            Height = 360,
            Background = new SolidColorBrush(Palette.FromHsv(Number * 23 % 360, 0.55, 0.8)),
            Child = Palette.TextBlock((Number + 1).ToString(CultureInfo.InvariantCulture), 120, Palette.Text),
        };
        Content = new StackPanel
        {
            Margin = new Thickness(64, 48),
            Spacing = 24,
            Children = { Palette.TextBlock("tile " + (Number + 1), 40, Palette.Text), swatch, new ButtonLegend() },
        };
    }
}
