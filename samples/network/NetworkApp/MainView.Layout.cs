// NetworkApp's layout, in code: the address, the answer's status and timing, and its first headers. What the view does
// is in MainView.cs.
using Adk360.Controls;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace NetworkApp;

partial class MainView
{
    readonly TextBlock address = Palette.TextBlock("", 22, Palette.Accent);
    readonly TextBlock status = Palette.TextBlock("", 30, Palette.Text);
    readonly TextBlock headers = new TextLabel { FontSize = 18, Foreground = Palette.SubText, TextWrapping = TextWrapping.Wrap };

    void InitializeLayout()
    {
        Content = new StackPanel
        {
            Margin = new Thickness(80, 50),
            Spacing = 22,
            Children =
            {
                Palette.TextBlock("The network", 40, Palette.Text),
                address,
                status,
                new Border { Background = Palette.Panel, Padding = new Thickness(18), MinHeight = 260, Child = headers },
                new ButtonLegend { Text = "A fetch over HTTPS   X over HTTP" },
            },
        };
    }
}
