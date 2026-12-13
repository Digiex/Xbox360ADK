// The kit's colours and text, as Silverdash360's Theme has them for its own controls: a dark panel, white text, grey
// secondary text, and a blue accent for what's selected. Change the brushes' colours to restyle the kit's controls;
// a control made already takes the new colour at once, as it holds the brush.
using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Adk360.Controls
{
    /// <summary>
    /// The kit's colours and text: a dark panel, white text, grey secondary text, and a blue accent for what's
    /// selected. Change the brushes' colours to restyle the kit's controls; a control made already takes the new colour
    /// at once, as it holds the brush.
    /// </summary>
    public static class Palette
    {
        /// <summary>
        /// What's selected: the focused tile's frame, a dialog's selected button. Blue, #3FA9F5.
        /// </summary>
        public static readonly SolidColorBrush Accent = new(Color.FromRgb(0x3F, 0xA9, 0xF5));
        /// <summary>
        /// Text: white.
        /// </summary>
        public static readonly SolidColorBrush Text = new(Colors.White);
        /// <summary>
        /// Secondary text, such as a dialog's message: grey, #9AA8B6.
        /// </summary>
        public static readonly SolidColorBrush SubText = new(Color.FromRgb(0x9A, 0xA8, 0xB6));
        /// <summary>
        /// A panel's or a tile's background, such as a dialog's: dark blue-grey, #1A222C.
        /// </summary>
        public static readonly SolidColorBrush Panel = new(Color.FromRgb(0x1A, 0x22, 0x2C));
        /// <summary>
        /// A lighter panel: a selected tile, a dialog's buttons that aren't selected, a progress bar's track. Blue-grey,
        /// #24303E.
        /// </summary>
        public static readonly SolidColorBrush PanelHighlight = new(Color.FromRgb(0x24, 0x30, 0x3E));
        /// <summary>
        /// Done, earned, on: a progress bar's fill. Green, #6CC04A.
        /// </summary>
        public static readonly SolidColorBrush Success = new(Color.FromRgb(0x6C, 0xC0, 0x4A));
        /// <summary>
        /// What dims the page under a dialog: black, 69% opaque.
        /// </summary>
        public static readonly SolidColorBrush Scrim = new(Color.FromArgb(0xB0, 0, 0, 0));

        /// <summary>
        /// A <see cref="Avalonia.Controls.TextBlock"/> in the kit's font: one line, cut short with "…" if it doesn't fit.
        /// </summary>
        /// <param name="text">The text; null is empty.</param>
        /// <param name="size">The font size, in Avalonia's units.</param>
        /// <param name="brush">The text's colour, such as <see cref="Text"/> or <see cref="SubText"/>.</param>
        public static TextBlock TextBlock(string text, double size, IBrush brush) => new TextLabel
        {
            Text = text ?? "",
            FontSize = size,
            Foreground = brush,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };

        /// <summary>
        /// A brush for an item's missing art: a diagonal gradient, its hue from <paramref name="seed"/> (such as the
        /// item's ID), so each item keeps a colour of its own. Skia makes a gradient shader each time it draws the
        /// brush, so for art that's drawn often, such as a list's rows, <see cref="PlaceholderFill"/> is quicker.
        /// </summary>
        public static IBrush PlaceholderBrush(uint seed)
        {
            double hue = PlaceholderHue(seed);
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

        /// <summary>
        /// A background for an item's missing art, to put first in its panel: <see cref="PlaceholderBrush"/>'s colours
        /// for the same <paramref name="seed"/>, but top to bottom rather than corner to corner, drawn as a bitmap made
        /// once (<see cref="Gradients.VerticalFill"/>), so drawing it needs no new gradient shader.
        /// </summary>
        public static GradientFill PlaceholderFill(uint seed)
        {
            double hue = PlaceholderHue(seed);
            return Gradients.VerticalFill(FromHsv(hue, 0.55, 0.55), FromHsv((hue + 40) % 360, 0.65, 0.28));
        }

        // 360 hues at most, so at most 360 bitmaps for PlaceholderFill.
        static double PlaceholderHue(uint seed) => (seed * 2654435761u) % 360;

        /// <summary>
        /// Up to two initials of a name, upper case, for placeholder art: the first letter or digit of each of its
        /// first words, split at spaces, hyphens, colons and full stops. Empty for a null or empty name.
        /// </summary>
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

        /// <summary>
        /// An opaque colour from a hue, saturation and value.
        /// </summary>
        /// <param name="h">The hue, in degrees: 0 (red) up to 360.</param>
        /// <param name="s">The saturation, 0 to 1.</param>
        /// <param name="v">The value (brightness), 0 to 1.</param>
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
