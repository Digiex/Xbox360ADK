// The kit's colours and text, as Silverdash360's Theme has them for its own controls: a dark panel, white text, grey
// secondary text, and a blue accent for what's selected. Change the brushes' colours to restyle the kit's controls;
// a control made already takes the new colour at once, as it holds the brush.
using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Adk360.Controls
{
    public static class Palette
    {
        public static readonly SolidColorBrush Accent = new(Color.FromRgb(0x3F, 0xA9, 0xF5));
        public static readonly SolidColorBrush Text = new(Colors.White);
        public static readonly SolidColorBrush SubText = new(Color.FromRgb(0x9A, 0xA8, 0xB6));
        public static readonly SolidColorBrush Panel = new(Color.FromRgb(0x1A, 0x22, 0x2C));
        public static readonly SolidColorBrush PanelHighlight = new(Color.FromRgb(0x24, 0x30, 0x3E));
        // Done, earned, on: a progress bar's fill.
        public static readonly SolidColorBrush Success = new(Color.FromRgb(0x6C, 0xC0, 0x4A));
        // What dims the page under a dialog.
        public static readonly SolidColorBrush Scrim = new(Color.FromArgb(0xB0, 0, 0, 0));

        // A TextBlock in the kit's font: one line, cut short with "…" if it doesn't fit.
        public static TextBlock TextBlock(string text, double size, IBrush brush) => new TextLabel
        {
            Text = text ?? "",
            FontSize = size,
            Foreground = brush,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };

        // A colour of its own for each seed (an item's ID), for art it doesn't have: a diagonal gradient.
        public static IBrush PlaceholderBrush(uint seed)
        {
            double hue = (seed * 2654435761u) % 360;
            return new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                GradientStops =
                {
                    new GradientStop(FromHsv(hue, 0.55, 0.55), 0),
                    new GradientStop(FromHsv((hue + 40) % 360, 0.65, 0.28), 1),
                },
            };
        }

        // Up to two initials of a name, for placeholder art.
        public static string Initials(string name)
        {
            string initials = "";
            foreach (string word in (name ?? "").Split(new[] { ' ', '-', ':', '.' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (char.IsLetterOrDigit(word[0]))
                    initials += char.ToUpperInvariant(word[0]);
                if (initials.Length == 2)
                    break;
            }
            return initials;
        }

        // A colour from hue (0 to 360), saturation and value (0 to 1).
        public static Color FromHsv(double h, double s, double v)
        {
            double c = v * s;
            double x = c * (1 - Math.Abs(h / 60 % 2 - 1));
            double m = v - c;
            double r = 0, g = 0, b = 0;
            if (h < 60) { r = c; g = x; }
            else if (h < 120) { r = x; g = c; }
            else if (h < 180) { g = c; b = x; }
            else if (h < 240) { g = x; b = c; }
            else if (h < 300) { r = x; b = c; }
            else { r = c; b = x; }
            return Color.FromArgb(0xFF, (byte)((r + m) * 255), (byte)((g + m) * 255), (byte)((b + m) * 255));
        }
    }
}
