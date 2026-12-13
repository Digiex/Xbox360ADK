// ImagesApp's layout, in code: four panels side by side, each a picture with what it is under it. What the view does is
// in MainView.cs.
using Adk360.Controls;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace ImagesApp;

partial class MainView
{
    const double PictureWidth = 256, PictureHeight = 160;

    readonly Image fromFile = new() { Width = PictureWidth, Height = PictureHeight, Stretch = Stretch.UniformToFill };
    readonly Image fromThread = new() { Width = PictureWidth, Height = PictureHeight, Stretch = Stretch.UniformToFill };
    readonly GradientFill gradient = Gradients.VerticalFill(Color.FromRgb(0x3F, 0xA9, 0xF5), Color.FromRgb(0x10, 0x14, 0x1A));
    readonly WrapPanel placeholders = new() { Width = PictureWidth, ItemSpacing = 8, LineSpacing = 8 };
    readonly TextBlock threadNote = Palette.TextBlock("decoding…", 16, Palette.SubText);

    // The title and the note wrap: a panel is only as wide as its picture.
    static Control Panel(string title, Control picture, TextBlock note)
    {
        TextBlock heading = Palette.TextBlock(title, 20, Palette.Text);
        heading.TextWrapping = TextWrapping.Wrap;
        note.TextWrapping = TextWrapping.Wrap;
        return new StackPanel
        {
            Spacing = 10,
            Width = PictureWidth,
            Children =
            {
                new Border { Width = PictureWidth, Height = PictureHeight, Background = Palette.Panel, ClipToBounds = true, Child = picture },
                heading,
                note,
            },
        };
    }

    void InitializeLayout()
    {
        gradient.Width = PictureWidth;
        gradient.Height = PictureHeight;
        Content = new StackPanel
        {
            Margin = new Thickness(80, 50),
            Spacing = 30,
            Children =
            {
                Palette.TextBlock("Pictures", 40, Palette.Text),
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 24,
                    Children =
                    {
                        Panel("A PNG from Assets", fromFile, Palette.TextBlock("new Bitmap(path), on the UI thread", 16, Palette.SubText)),
                        Panel("The same, decoded on a thread", fromThread, threadNote),
                        Panel("A gradient made in code", gradient, Palette.TextBlock("Gradients.VerticalFill", 16, Palette.SubText)),
                        Panel("Placeholder colours", placeholders, Palette.TextBlock("Palette.PlaceholderBrush(seed)", 16, Palette.SubText)),
                    },
                },
                Palette.TextBlock("Hold BACK and START to leave.", 18, Palette.SubText),
            },
        };
    }
}
