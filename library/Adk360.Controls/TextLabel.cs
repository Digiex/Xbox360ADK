// A TextBlock that lays its text out once a change rather than twice. Avalonia's TextBlock makes its TextLayout in
// MeasureOverride and then throws it away and makes it again in ArrangeOverride, every time it's arranged; on the
// console a layout of a title's name is a millisecond or two (Unicode line breaking, HarfBuzz shaping), and a shelf
// scrolling a step a frame changes the text of a tile or two and the status line each step (docs/console-runs.md,
// "Text laid out once").
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;

namespace Adk360.Controls
{
    public class TextLabel : TextBlock
    {
        // Styled as a TextBlock: themes and styles that select TextBlock apply.
        protected override System.Type StyleKeyOverride => typeof(TextBlock);

        // Time spent in TextLabels' measures and arranges since the start, in Stopwatch ticks, for profiling.
        public static long MeasureTicks, ArrangeTicks;
        public static int Measures, Arranges;
        public static long CreateTicks, SlowestTicks;
        public static int Creates;
        public static string Slowest;

        protected override TextLayout CreateTextLayout(string text)
        {
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            TextLayout layout = base.CreateTextLayout(text);
            long ticks = System.Diagnostics.Stopwatch.GetTimestamp() - start;
            CreateTicks += ticks;
            Creates++;
            if (ticks > SlowestTicks)
            {
                SlowestTicks = ticks;
                Slowest = $"{text} | {FontFamily} {FontWeight} {FontSize} | {TextTrimming} {_constraint} | {ticks * 1000.0 / System.Diagnostics.Stopwatch.Frequency:F2} ms";
            }
            return layout;
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            Size size = base.MeasureOverride(availableSize);
            MeasureTicks += System.Diagnostics.Stopwatch.GetTimestamp() - start;
            Measures++;
            return size;
        }

        // The arrange keeps the layout measure made where making it again could give nothing else: plain text on one
        // line, laid out from the left (as measure lays text out whatever the alignment), that fit in the size it's
        // arranged in, which is no wider than the size it was measured in (so measure's trimming, if any, is the
        // arrange's). Otherwise TextBlock's own arrange.
        protected override Size ArrangeOverride(Size finalSize)
        {
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            Size size = Arrange1(finalSize);
            ArrangeTicks += System.Diagnostics.Stopwatch.GetTimestamp() - start;
            Arranges++;
            return size;
        }

        Size Arrange1(Size finalSize)
        {
            if ((Inlines == null || Inlines.Count == 0) && TextWrapping == TextWrapping.NoWrap && LeftAligned())
            {
                Thickness padding = Padding;
                if (UseLayoutRounding)
                    padding = LayoutHelper.RoundLayoutThickness(padding, LayoutHelper.GetLayoutScale(this));
                Size size = finalSize.Deflate(padding);
                double measuredWidth = double.IsNaN(_constraint.Width) ? double.PositiveInfinity : _constraint.Width;
                if (size.Width <= measuredWidth)
                {
                    TextLayout layout = TextLayout;
                    if (layout.WidthIncludingTrailingWhitespace <= size.Width + 0.01 && layout.Height <= size.Height + 0.01)
                        return finalSize;
                }
            }
            return base.ArrangeOverride(finalSize);
        }

        bool LeftAligned()
        {
            TextAlignment alignment = TextAlignment;
            if (alignment == TextAlignment.Left)
                return true;
            bool leftToRight = FlowDirection == FlowDirection.LeftToRight;
            return leftToRight ? alignment == TextAlignment.Start
                               : alignment == TextAlignment.End;
        }
    }
}
