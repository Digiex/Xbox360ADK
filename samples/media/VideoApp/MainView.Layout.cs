// VideoApp's layout, in code: the video, the sound's spectrum, what's playing under it, and the buttons. What the view does is in MainView.cs.
using Adk360.Controls;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace VideoApp;

partial class MainView
{
    readonly VideoView video = new() { Width = 854, Height = 480 };
    const int BarCount = 32, BarsHeight = 56;
    readonly ScaleTransform[] bars = new ScaleTransform[BarCount];
    readonly StackPanel spectrum = new() { Orientation = Orientation.Horizontal, Spacing = 6, Height = BarsHeight, HorizontalAlignment = HorizontalAlignment.Center };
    readonly TextBlock title = Palette.TextBlock("Opening…", 28, Palette.Text);
    readonly TextBlock status = Palette.TextBlock("", 18, Palette.SubText);

    void InitializeLayout()
    {
        for (int i = 0; i < BarCount; i++)
        {
            bars[i] = new ScaleTransform(1, 0.03);
            spectrum.Children.Add(new Border
            {
                Width = 20,
                Height = BarsHeight,
                Background = Palette.Accent,
                RenderTransform = bars[i],
                RenderTransformOrigin = RelativePoint.Parse("50%,100%"),
            });
        }
        Content = new StackPanel
        {
            Margin = new Thickness(0, 24, 0, 0),
            Spacing = 14,
            HorizontalAlignment = HorizontalAlignment.Center,
            Children =
            {
                video,
                spectrum,
                title,
                status,
                Palette.TextBlock("A play / pause    LB RB seek 1 s    X start over    Y subtitles    BACK and START leave", 18, Palette.SubText),
            },
        };
    }
}
