// TextApp's view: the rows of long text, each with a Marquee that the row's selection starts and stops. Its layout is
// in MainView.Layout.cs.
using System.Collections.Generic;
using System.Linq;
using Adk360.Controls;
using Adk360.Input;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace TextApp;

// A row: its text in a Marquee, which scrolls while the row is selected (TileTemplateBase calls OnSelected).
sealed class MarqueeRows : TileTemplateBase
{
    public override Control Create(object item)
    {
        Grid tile = NewTile(Palette.Panel);
        TextBlock text = Palette.TextBlock((string)item, 20, Palette.Text);
        text.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
        Marquee marquee = Marquee.On(tile, text);
        marquee.Margin = new Avalonia.Thickness(16, 0);
        tile.Children.Add(marquee);
        return Finish(tile);
    }

    protected override void OnSelected(Control tile, bool selected) => Marquee.Select(tile, selected);
}

sealed partial class MainView : UserControl
{
    public MainView(double seconds)
    {
        InitializeLayout();
        rows.TileTemplate = new MarqueeRows();
        rows.Items = new List<object>
        {
            "A short line.",
            Long,
            "Another short one.",
            "Names in other scripts need fonts that have them: Ελληνικά, Русский, Čeština.",
            "The last row, long enough to scroll as well, once the selection has rested on it for a moment.",
        };
        FocusHelper.Focus(rows);

        if (seconds > 0)
            Checks.Run(seconds, async () =>
            {
                Checks.Press(GamePadButton.DPadDown);
                await Checks.Wait(Marquee.Settle.TotalMilliseconds + Marquee.Wait.TotalMilliseconds + 1500);
                var marquees = rows.GetVisualDescendants().OfType<Marquee>().ToList();
                var scrolling = marquees.Where(m => m.IsScrolling).ToList();
                Checks.Check("the selected row's long line scrolls, and only it", scrolling.Count == 1 && scrolling[0].Offset < 0,
                    $"{scrolling.Count} of {marquees.Count} scrolling");
            });
    }
}
