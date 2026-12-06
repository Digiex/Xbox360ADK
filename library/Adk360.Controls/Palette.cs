// The kit's colours and text, as Silverdash360's Theme has them for its own controls: a dark panel, white text, grey
// secondary text, and a blue accent for what's selected. Change the brushes' colours to restyle the kit's controls;
// they're read as each control is made.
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
        // What dims the page under a dialog.
        public static readonly SolidColorBrush Scrim = new(Color.FromArgb(0xB0, 0, 0, 0));

        // A TextBlock in the kit's font: one line, cut short with "…" if it doesn't fit.
        public static TextBlock TextBlock(string text, double size, IBrush brush) => new()
        {
            Text = text,
            FontSize = size,
            Foreground = brush,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
    }
}
