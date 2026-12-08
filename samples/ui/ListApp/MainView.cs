// ListApp's view: a thousand items in the kit's TileGrid. The grid makes only the rows near the screen and reuses
// them as it scrolls, so a long list costs no more to show than a short one. Its layout is in MainView.Layout.cs.
using System.Collections.Generic;
using Adk360.Controls;
using Adk360.Input;
using Avalonia.Controls;

namespace ListApp;

// An item of the list.
sealed class Entry
{
    public int Number;
    public bool Marked;
}

sealed partial class MainView : UserControl
{
    const int Count = 1000;
    static readonly string[] Words = { "amber", "birch", "cedar", "dune", "ember", "fjord", "glade", "heath", "inlet", "juniper" };

    readonly List<object> entries = new();

    public MainView(double seconds)
    {
        InitializeLayout();
        for (int i = 0; i < Count; i++)
            entries.Add(new Entry { Number = i + 1 });
        list.TileTemplate = new RowTemplate(item =>
        {
            var entry = (Entry)item;
            return new RowData
            {
                Title = $"Row {entry.Number}: {Words[entry.Number % Words.Length]} {Words[entry.Number / 10 % Words.Length]}",
                Subtitle = entry.Number % 7 == 0 ? "a row with a much longer subtitle, which scrolls while the row is selected and stays cut short when it isn't" : "an ordinary row",
                Detail = entry.Marked ? "marked" : "",
                ArtSeed = (uint)entry.Number,
            };
        });
        list.Items = entries;
        list.SelectionChanged += (_, _) => ShowCount();
        list.ItemInvoked += (_, e) =>
        {
            var entry = (Entry)e.Item;
            entry.Marked = !entry.Marked;
            // Shows the items again, the selection where it was: the row is made again with its new detail.
            list.ShowItems(new List<object>(entries), list.SelectedIndex, 0);
        };
        // LB and RB a page of rows (the grid's own Page).
        list.AddHandler(GamePad.ButtonDownEvent, (object _, GamePadButtonEventArgs e) =>
        {
            if (e.Button == GamePadButton.LeftShoulder || e.Button == GamePadButton.RightShoulder)
            {
                list.Page(e.Button == GamePadButton.RightShoulder ? 1 : -1);
                e.Handled = true;
            }
        });
        ShowCount();
        FocusHelper.Focus(list);

        if (seconds > 0)
            Checks.Run(seconds, async () =>
            {
                Checks.Check("the list has the focus", list.IsKeyboardFocusWithin);
                for (int i = 0; i < 5; i++)
                    Checks.Press(GamePadButton.DPadDown);
                await Checks.Wait(600);
                Checks.Check("the D-pad moves down the rows", list.SelectedIndex == 5, count.Text);
                Checks.Press(GamePadButton.RightShoulder);
                await Checks.Wait(600);
                Checks.Check("RB moves a page", list.SelectedIndex > 5, count.Text);
                int at = list.SelectedIndex;
                Checks.Press(GamePadButton.A);
                await Checks.Wait(400);
                Checks.Check("A marks the row", ((Entry)entries[at]).Marked && list.SelectedIndex == at, count.Text);
                Checks.Check("only the rows near the screen were made", TileGrid.TilesMade < 100, TileGrid.TilesMade + " rows made");
            });
    }

    void ShowCount() => count.Text = $"Row {list.SelectedIndex + 1} of {Count}";
}
