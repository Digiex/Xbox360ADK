// A TextBlock that lays its text out once a change rather than twice. Avalonia's TextBlock makes its TextLayout in
// MeasureOverride and then throws it away and makes it again in ArrangeOverride, every time it's arranged; on the
// console a layout of a title's name is a millisecond or two (Unicode line breaking, HarfBuzz shaping), and a shelf
// scrolling a step a frame changes the text of a tile or two and the status line each step (docs/console-runs.md,
// "Text laid out once"). Unlike a TextBlock it cuts text short with "…" unless told otherwise, as Palette.TextBlock does.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;

namespace Adk360.Controls
{
    /// <summary>
    /// A <see cref="TextBlock"/> that lays its text out once per change rather than twice. Use it in place of
    /// <see cref="TextBlock"/> for text that changes often, such as the text of tiles in a scrolling grid: plain text on
    /// one line, aligned to the left, keeps the layout made when measured instead of making it again when arranged.
    /// </summary>
    /// <remarks>
    /// It is styled as a <see cref="TextBlock"/>, so themes and styles that select <see cref="TextBlock"/> apply to it.
    /// Text too long for its room is cut short with "…": <see cref="TextBlock.TextTrimming"/> defaults to
    /// <see cref="TextTrimming.CharacterEllipsis"/>, where a <see cref="TextBlock"/>'s is <c>None</c>. Wrapped
    /// text with a height too small for it ends its last line shown with "…". <c>TextTrimming="None"</c> brings back
    /// the <see cref="TextBlock"/>'s behaviour.
    /// </remarks>
    public class TextLabel : TextBlock
    {
        // Styled as a TextBlock: themes and styles that select TextBlock apply.
        /// <inheritdoc/>
        protected override System.Type StyleKeyOverride => typeof(TextBlock);

        // Cut short with "…" unless set otherwise, as Palette.TextBlock makes text: an ancestor's TextTrimming, a style
        // or a local value still wins.
        static TextLabel() => TextTrimmingProperty.OverrideDefaultValue<TextLabel>(TextTrimming.CharacterEllipsis);

        /// <summary>
        /// The time spent in all text labels' measures (<c>MeasureTicks</c>) and arranges (<c>ArrangeTicks</c>) since
        /// the app started, in <see cref="System.Diagnostics.Stopwatch"/> ticks, for profiling.
        /// </summary>
        public static long MeasureTicks, ArrangeTicks;
        /// <summary>
        /// The number of measures (<c>Measures</c>) and arranges (<c>Arranges</c>) of all text labels since the app
        /// started, for profiling.
        /// </summary>
        public static int Measures, Arranges;
        /// <summary>
        /// The time spent making text layouts in all text labels since the app started (<c>CreateTicks</c>), and the
        /// longest a single layout took (<c>SlowestTicks</c>), in <see cref="System.Diagnostics.Stopwatch"/> ticks, for
        /// profiling.
        /// </summary>
        public static long CreateTicks, SlowestTicks;
        /// <summary>
        /// The number of text layouts made by all text labels since the app started, for profiling.
        /// </summary>
        public static int Creates;
        /// <summary>
        /// A description of the slowest text layout made so far: the text, its font, trimming, the width it was laid
        /// out in and the time it took in milliseconds; <c>null</c> until a layout is made. For profiling.
        /// </summary>
        public static string Slowest;

        /// <inheritdoc/>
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

        /// <inheritdoc/>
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
        /// <inheritdoc/>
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
