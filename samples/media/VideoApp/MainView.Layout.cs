// VideoApp's layout, in code: the video, what's playing under it, and the buttons. What the view does is in MainView.cs.
using Adk360.Controls;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace VideoApp;

partial class MainView
{
    readonly VideoView video = new() { Width = 854, Height = 480 };
    readonly TextBlock title = Palette.TextBlock("Opening…", 28, Palette.Text);
    readonly TextBlock status = Palette.TextBlock("", 18, Palette.SubText);

    void InitializeLayout()
    {
        Content = new StackPanel
        {
            Margin = new Thickness(0, 40, 0, 0),
            Spacing = 14,
            HorizontalAlignment = HorizontalAlignment.Center,
            Children =
            {
                video,
                title,
                status,
                Palette.TextBlock("A play / pause    LB RB seek 1 s    X start over    BACK and START leave", 18, Palette.SubText),
            },
        };
    }
}
