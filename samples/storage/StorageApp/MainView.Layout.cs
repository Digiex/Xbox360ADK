// StorageApp's layout, in code: where the app's files are, the other drives, the launch count, and the notes file's last lines. What the
// view does is in MainView.cs.
using Adk360.Controls;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace StorageApp;

partial class MainView
{
    readonly TextBlock folder = Palette.TextBlock("", 18, Palette.SubText);
    readonly TextBlock drives = Palette.TextBlock("", 18, Palette.SubText);
    readonly TextBlock launches = Palette.TextBlock("", 30, Palette.Text);
    readonly TextBlock notes = new TextLabel { FontSize = 20, Foreground = Palette.Text, TextWrapping = TextWrapping.Wrap };

    void InitializeLayout()
    {
        Content = new StackPanel
        {
            Margin = new Thickness(80, 50),
            Spacing = 22,
            Children =
            {
                Palette.TextBlock("Files", 40, Palette.Text),
                folder,
                drives,
                launches,
                Palette.TextBlock("notes.txt, the latest last:", 20, Palette.SubText),
                new Border { Background = Palette.Panel, Padding = new Thickness(18), MinHeight = 220, Child = notes },
                new ButtonLegend { Text = "A add a note   X clear the notes" },
            },
        };
    }
}
