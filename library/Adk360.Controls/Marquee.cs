// Text that may not fit (Silverdash360's Marquee): cut short with "…" to the room it has, and while its tile is
// selected, after a moment, scrolled to show the rest, held at its end, and back to the start, again and again. The
// Marquee goes in the layout in the TextBlock's place, with its layout properties (column, margin, alignment), and
// stretches to the room it's given.
//
//     var name = Palette.TextBlock(title, 20, Palette.Text);
//     tile.Children.Add(Marquee.On(tile, name));
//     ...
//     Marquee.Select(tile, selected);   // in the tile template's SetSelected
//
// The scroll is an Avalonia animation of the text's TranslateTransform, cancelled when the tile loses the selection.
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;

namespace Adk360.Controls
{
    /// <summary>
    /// Text that may not fit: cut short with "…" to the room it has, and while its tile is selected, after a moment,
    /// scrolled to show the rest, held at its end, and back to the start, again and again. The marquee goes in the
    /// layout in the <see cref="TextBlock"/>'s place, with its layout properties (column, margin, alignment), and
    /// stretches to the room it's given.
    /// <code>
    /// var name = Palette.TextBlock(title, 20, Palette.Text);
    /// tile.Children.Add(Marquee.On(tile, name));
    /// ...
    /// Marquee.Select(tile, selected);   // in the tile template's SetSelected
    /// </code>
    /// </summary>
    public sealed class Marquee : Border
    {
        /// <summary>
        /// Whether marquees scroll; false keeps every text still and cut short, for captures that want it still.
        /// </summary>
        public static bool Enabled = true;
        /// <summary>
        /// How long the selected text waits at its start before it scrolls, after <see cref="Settle"/>, and again at the
        /// start of each pass.
        /// </summary>
        public static TimeSpan Wait = TimeSpan.FromSeconds(2);
        /// <summary>
        /// How long the text holds at its end before it goes back to the start.
        /// </summary>
        public static TimeSpan Hold = TimeSpan.FromSeconds(1.5);
        /// <summary>
        /// How long the selection stays on the tile before its marquee starts (and then waits <see cref="Wait"/>), so a
        /// held D-pad moving the selection along doesn't start and stop a marquee on every tile it passes.
        /// </summary>
        public static TimeSpan Settle = TimeSpan.FromMilliseconds(400);
        /// <summary>
        /// How fast the text scrolls, in pixels a second.
        /// </summary>
        public static double PixelsPerSecond = 55;

        static readonly ConditionalWeakTable<Control, List<Marquee>> byTile = new();

        readonly TextBlock text;
        readonly TranslateTransform move = new();
        Canvas track;
        CancellationTokenSource scrolling;
        bool selected;
        IDisposable settling;
        // The text and width last found to fit, which need no scroll: not measured again while they're the same.
        string fitted;
        double fittedWidth;

        /// <summary>
        /// Makes a marquee for <paramref name="text"/>, which it sets to cut short with "…". Start and stop it with
        /// <see cref="SetSelected"/>; <see cref="On"/> makes one that <see cref="Select"/> starts and stops with its tile.
        /// </summary>
        public Marquee(TextBlock text)
        {
            this.text = text;
            text.TextTrimming = TextTrimming.CharacterEllipsis;
            ClipToBounds = true;
            Child = text;
        }

        /// <summary>
        /// Whether the text is scrolling now: the marquee is selected, settled, and its text doesn't fit.
        /// </summary>
        public bool IsScrolling => track != null;
        /// <summary>
        /// How far the text has moved left, in pixels: 0 or less.
        /// </summary>
        public double Offset => (text.RenderTransform as TranslateTransform)?.X ?? 0;

        /// <summary>
        /// Makes a marquee for a tile's text, which <see cref="Select"/> starts and stops with <paramref name="tile"/>.
        /// </summary>
        /// <param name="tile">The tile whose selection starts and stops the marquee.</param>
        /// <param name="text">The text, which goes in the marquee: add the marquee to the layout in its place.</param>
        public static Marquee On(Control tile, TextBlock text)
        {
            var marquee = new Marquee(text);
            byTile.GetOrCreateValue(tile).Add(marquee);
            return marquee;
        }

        /// <summary>
        /// Starts the marquees made with <see cref="On"/> for <paramref name="tile"/> when it's selected, and stops them
        /// when it isn't. Does nothing for a tile with none.
        /// </summary>
        public static void Select(Control tile, bool selected)
        {
            if (!byTile.TryGetValue(tile, out var marquees))
                return;
            foreach (var marquee in marquees)
                marquee.SetSelected(selected);
        }

        /// <summary>
        /// Starts the marquee, after <see cref="Settle"/>, when <paramref name="value"/> is true and the text doesn't
        /// fit; stops it, the text back at its start and cut short, when false.
        /// </summary>
        public void SetSelected(bool value)
        {
            selected = value;
            settling?.Dispose();
            settling = null;
            if (selected && Enabled)
                settling = Avalonia.Threading.DispatcherTimer.RunOnce(() =>
                {
                    settling = null;
                    if (selected && Enabled)
                        Start();
                }, Settle);
            else
                Stop();
        }

        /// <inheritdoc/>
        protected override Size ArrangeOverride(Size finalSize)
        {
            Size arranged = base.ArrangeOverride(finalSize);
            // Selected before it was laid out: start once it has its room.
            if (selected && Enabled && settling == null && track == null && finalSize.Width > 0 && !Fits(finalSize.Width))
                Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    if (selected && Enabled)
                        Start();
                });
            return arranged;
        }

        void Start()
        {
            double width = Bounds.Width, height = Bounds.Height;
            if (track != null || width <= 0 || height <= 0 || Fits(width))
                return;
            text.TextTrimming = TextTrimming.None;
            text.Measure(Size.Infinity);
            double distance = text.DesiredSize.Width - text.Margin.Left - text.Margin.Right - width;
            if (distance <= 0.5)
            {
                text.TextTrimming = TextTrimming.CharacterEllipsis;
                fitted = text.Text;
                fittedWidth = width;
                return;
            }
            // The whole text on a canvas the marquee's clip shows its room of: the marquee keeps its size, and the
            // text moves under it.
            Width = width;
            Height = height;
            Child = null;
            text.RenderTransform = move;
            move.X = 0;
            track = new Canvas();
            track.Children.Add(text);
            Child = track;

            TimeSpan scroll = TimeSpan.FromSeconds(distance / PixelsPerSecond);
            TimeSpan total = Wait + scroll + Hold;
            double Cue(TimeSpan at) => at.TotalMilliseconds / total.TotalMilliseconds;
            scrolling = new CancellationTokenSource();
            new Animation
            {
                Duration = total,
                IterationCount = IterationCount.Infinite,
                Children =
                {
                    new KeyFrame { Cue = new Cue(0), Setters = { new Setter(TranslateTransform.XProperty, 0d) } },
                    new KeyFrame { Cue = new Cue(Cue(Wait)), Setters = { new Setter(TranslateTransform.XProperty, 0d) } },
                    new KeyFrame { Cue = new Cue(Cue(Wait + scroll)), Setters = { new Setter(TranslateTransform.XProperty, -distance) } },
                    new KeyFrame { Cue = new Cue(1), Setters = { new Setter(TranslateTransform.XProperty, -distance) } },
                },
            }.RunAsync(text, scrolling.Token);   // on the text: Avalonia's transform animator moves its RenderTransform
        }

        bool Fits(double width) => fitted != null && fitted == text.Text && fittedWidth == width;

        void Stop()
        {
            if (track == null)
                return;
            scrolling.Cancel();
            scrolling = null;
            track.Children.Clear();
            track = null;
            text.RenderTransform = null;
            move.X = 0;
            Child = text;
            ClearValue(WidthProperty);
            ClearValue(HeightProperty);
            text.TextTrimming = TextTrimming.CharacterEllipsis;
        }
    }
}
