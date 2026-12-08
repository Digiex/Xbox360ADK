// InputApp's layout, in code: a key for every button, a pad with a dot for each stick, a bar for each trigger, and the
// last event along the bottom. What the view does is in MainView.cs.
using System;
using System.Collections.Generic;
using Adk360.Controls;
using Adk360.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;

namespace InputApp;

partial class MainView
{
    const double PadSize = 180, DotSize = 28, BarHeight = 180;

    readonly Dictionary<GamePadButton, Border> keys = new();
    readonly Ellipse leftDot = Dot(), rightDot = Dot();
    readonly Rectangle leftBar = Bar(), rightBar = Bar();
    readonly TextBlock lastEvent = Palette.TextBlock("Press a button, move a stick or pull a trigger.", 22, Palette.SubText);

    static Ellipse Dot() => new() { Width = DotSize, Height = DotSize, Fill = Palette.Accent };
    static Rectangle Bar() => new() { Width = 40, Height = 0, Fill = Palette.Accent, VerticalAlignment = VerticalAlignment.Bottom };

    static Control Pad(string name, Ellipse dot)
    {
        Canvas.SetLeft(dot, (PadSize - DotSize) / 2);
        Canvas.SetTop(dot, (PadSize - DotSize) / 2);
        return Labelled(name, new Border
        {
            Width = PadSize,
            Height = PadSize,
            CornerRadius = new CornerRadius(PadSize / 2),
            Background = Palette.Panel,
            Child = new Canvas { Children = { dot } },
        });
    }

    static Control Trigger(string name, Rectangle bar) => Labelled(name, new Border
    {
        Width = 40,
        Height = BarHeight,
        Background = Palette.Panel,
        Child = bar,
    });

    static Control Labelled(string name, Control content) => new StackPanel
    {
        Spacing = 10,
        Children = { content, Palette.TextBlock(name, 18, Palette.SubText) },
    };

    void InitializeLayout()
    {
        var keyRow = new WrapPanel { ItemSpacing = 12, LineSpacing = 12 };
        foreach (GamePadButton button in Enum.GetValues<GamePadButton>())
        {
            var key = new Border
            {
                Width = 130,
                Height = 56,
                Background = Palette.Panel,
                Child = new TextBlock
                {
                    Text = button.ToString(),
                    FontSize = 18,
                    Foreground = Palette.Text,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            };
            keys[button] = key;
            keyRow.Children.Add(key);
        }
        Content = new StackPanel
        {
            Margin = new Thickness(80, 50),
            Spacing = 30,
            Children =
            {
                Palette.TextBlock("The controller", 40, Palette.Text),
                keyRow,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 40,
                    Children =
                    {
                        Trigger("LT", leftBar), Pad("left stick", leftDot), Pad("right stick", rightDot), Trigger("RT", rightBar),
                    },
                },
                lastEvent,
                Palette.TextBlock("Hold BACK and START to leave.", 18, Palette.SubText),
            },
        };
    }
}
