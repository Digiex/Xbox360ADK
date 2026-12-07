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
    public sealed class Marquee : Border
    {
        // Off for captures that want the text still.
        public static bool Enabled = true;
        // How long the selected text waits before it scrolls, and at its end; and its speed.
        public static TimeSpan Wait = TimeSpan.FromSeconds(2);
        public static TimeSpan Hold = TimeSpan.FromSeconds(1.5);
        // How long the selection stays on the tile before its marquee starts (and then waits Wait). Starting one lays its text
        // out again untrimmed and moves it into the scroll's canvas, and stopping it undoes that: done on every step
        // of a held D-pad that was a third of each step's work on the console (docs/console-runs.md, "Marquees once
        // the selection rests").
        public static TimeSpan Settle = TimeSpan.FromMilliseconds(400);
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

        public Marquee(TextBlock text)
        {
            this.text = text;
            text.TextTrimming = TextTrimming.CharacterEllipsis;
            ClipToBounds = true;
            Child = text;
        }

        // Whether the text is scrolling now, and how far it has moved (0 or less).
        public bool IsScrolling => track != null;
        public double Offset => (text.RenderTransform as TranslateTransform)?.X ?? 0;

        // A marquee for a tile's text, started and stopped with Select(tile, ...).
        public static Marquee On(Control tile, TextBlock text)
        {
            var marquee = new Marquee(text);
            byTile.GetOrCreateValue(tile).Add(marquee);
            return marquee;
        }

        // Starts the tile's marquees when it's selected, and stops them when it isn't.
        public static void Select(Control tile, bool selected)
        {
            if (!byTile.TryGetValue(tile, out var marquees))
                return;
            foreach (var marquee in marquees)
                marquee.SetSelected(selected);
        }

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
