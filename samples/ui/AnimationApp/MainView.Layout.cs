// AnimationApp's layout, in code: a track with the square that slides, the bar that pulses and the spinner, each with
// what moves it. What the view does is in MainView.cs.
using Adk360.Controls;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace AnimationApp;

partial class MainView
{
    const double TrackWidth = 900, SquareSize = 90;

    readonly TranslateTransform slide = new();
    readonly Border square = new() { Width = SquareSize, Height = SquareSize, Background = Palette.Accent, HorizontalAlignment = HorizontalAlignment.Left };
    readonly Border bar = new() { Width = TrackWidth, Height = 24, Background = Palette.Accent };
    readonly RotateTransform turn = new();
    readonly Border spinner = new() { Width = 90, Height = 90, Background = Palette.Panel, BorderBrush = Palette.Accent, BorderThickness = new Thickness(0, 10, 0, 0), CornerRadius = new CornerRadius(45) };
    readonly TextBlock frameRate = Palette.TextBlock("", 18, Palette.SubText);

    static Control Row(string title, string how, Control content) => new StackPanel
    {
        Spacing = 10,
        Children =
        {
            Palette.TextBlock(title, 24, Palette.Text),
            Palette.TextBlock(how, 16, Palette.SubText),
            content,
        },
    };

    void InitializeLayout()
    {
        square.RenderTransform = slide;
        spinner.RenderTransform = turn;
        Content = new StackPanel
        {
            Margin = new Thickness(80, 50),
            Spacing = 34,
            Children =
            {
                Palette.TextBlock("Animation", 40, Palette.Text),
                Row("A slides the square", "a DoubleTransition on its TranslateTransform's X", new Border { Width = TrackWidth, HorizontalAlignment = HorizontalAlignment.Left, Background = Palette.Panel, Child = square }),
                Row("A pulsing bar", "an Animation of keyframes on Opacity, repeated for ever", bar),
                Row("A spinner", "its angle set from XboxApp.Frame, once a frame, by the time", new StackPanel { Orientation = Orientation.Horizontal, Spacing = 30, Children = { spinner, frameRate } }),
            },
        };
    }
}
