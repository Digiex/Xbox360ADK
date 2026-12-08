// The hub: one page, the app's first. Its three sections' items, what A does in each, the dialog, and the legend's
// texts. Its layout is in HomePage.Layout.cs.
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using Adk360.Controls;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace HubApp;

// A colour tile: a square of its own colour with its number. The selection (an accent frame, the tile a little
// larger) is the kit's: TileTemplateBase, a tile made with NewTile and closed with Finish.
sealed class ColourTiles : TileTemplateBase
{
    public override Control Create(object item)
    {
        int n = (int)item;
        Grid tile = NewTile(new SolidColorBrush(Palette.FromHsv(n * 23 % 360, 0.55, 0.8)));
        TextBlock number = Palette.TextBlock((n + 1).ToString(CultureInfo.InvariantCulture), 34, Palette.Text);
        number.HorizontalAlignment = HorizontalAlignment.Center;
        number.VerticalAlignment = VerticalAlignment.Center;
        tile.Children.Add(number);
        return Finish(tile);
    }
}

// A row of the list section.
sealed class Task360
{
    public string Name;
    public string Where;
    public bool Done;
}

sealed partial class HomePage : AppPage
{
    public const string Path = "/";

    readonly List<object> tasks = new();

    public HomePage()
    {
        Colours.Items = Numbers(40);
        ButtonLegend.SetAButtonText(Colours, "open");
        Colours.ItemInvoked += (_, e) => Frame.Navigate(TilePage.Path + "?n=" + (int)e.Item);

        string[] names = { "Water the plants", "Back up saves", "Clear the cache", "Update the dashboard", "Sort the games",
            "Charge the controllers", "Call the shop", "Read the manual" };
        foreach (string name in names)
            tasks.Add(new Task360 { Name = name, Where = "added today" });
        List.TileTemplate = new RowTemplate(item =>
        {
            var task = (Task360)item;
            return new RowData { Title = task.Name, Subtitle = task.Where, Detail = task.Done ? "done" : "", Dimmed = task.Done, ArtSeed = (uint)task.Name.GetHashCode() };
        });
        List.Items = tasks;
        ButtonLegend.SetAButtonText(List, "done?");
        List.ItemInvoked += async (_, e) => await AskDone((Task360)e.Item);

        Keyboard.TextChanged += (_, _) => typed.Text = Keyboard.Text;

        var sections = new List<HubSection>
        {
            new() { Id = "colours", Header = "colours", Build = section => { section.Grid = Colours; return Padded(Colours); } },
            new() { Id = "list", Header = "list", Build = section => { section.Grid = List; return Padded(List); } },
            new() { Id = "type", Header = "type", Build = section => TypeSection(), Activate = () => FocusHelper.Focus(Keyboard) },
        };
        InitializeLayout(sections);
        // The footer's legend says what the focused control does: each control's A, B, X and Y texts, and the
        // hub's own MoreText, inherited by every section.
        ButtonLegend.SetMoreText(Hub, "LB RB  sections");
        ButtonLegend.SetAButtonText(Keyboard, "type");
        ButtonLegend.SetXButtonText(Keyboard, "delete");
    }

    static List<object> Numbers(int count)
    {
        var items = new List<object>();
        for (int i = 0; i < count; i++)
            items.Add(i);
        return items;
    }

    async Task AskDone(Task360 task)
    {
        int? answer = await OverlayDialog.ShowAsync(task.Name, task.Done ? "Mark it as not done?" : "Mark it as done?",
            new[] { "Yes", "No" }, focusButton: 1);
        if (answer == 0)
        {
            task.Done = !task.Done;
            int at = List.SelectedIndex;
            List.ShowItems(new List<object>(tasks), at, 0);
        }
        FocusHelper.Focus(List);
    }
}
