// Silverdash360's TileGrid (Silverdash360/src/Silverdash360/Controls/TileGrid.cs) ported to Avalonia, with the parts of
// Motion and UiIdle it uses. Line for line where Silverlight and Avalonia agree; where they differ:
// - Input comes from GamePad.cs's routed events, taken with AddHandler, in place of the Xbox runtime's Control events.
// - The scroll is an Avalonia Animation of the surface's TranslateTransform, cancelled by the next, in place of one
//   Storyboard begun again.
// - The viewport Canvas is as big as the grid (Bounds), and the surface on it as big as its tiles. A Canvas lays its
//   children out at their Left and Top, so the surface stays at 0,0 however wide it is.
// - Focus is Avalonia's: Focusable, and IsFocused's changes.
// - UiIdle runs on a DispatcherTimer each 16 ms at Background priority, in place of CompositionTarget.Rendering.
// - Tiles are drawn as they are while the grid scrolls; Silverdash kept them as bitmaps, which Motion.CacheWhileScrolling
//   still turns on, but on the console's GPU that is slower and draws torn tiles (docs/console-runs.md).
// - A scroll starts from where the last one is by now, mid-scroll or not, rather than from its target: where its
//   easing puts it by the clock, as the UI thread's animation ticks lag while it's busy.
// The debug server's counters (TilesMade, CachedTiles and the rest) are kept.
using System;
using System.Collections.Generic;
using Adk360.Input;
using Adk360.Platform;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;

namespace Adk360.Controls
{
    /// <summary>
    /// An exponential ease-out, as Silverlight's <c>ExponentialEase</c> with <c>EaseOut</c>: the mirror of
    /// (e^(kt) - 1) / (e^k - 1). Avalonia's own <see cref="Avalonia.Animation.Easings.ExponentialEaseOut"/> is
    /// 1 - 2^(-10t), a different curve. <see cref="Motion.EaseOut"/> makes the kit's.
    /// </summary>
    public sealed class ExponentialEaseOut : Easing
    {
        readonly double k, scale;
        /// <summary>
        /// Creates the easing.
        /// </summary>
        /// <param name="exponent">The curve's k: the larger, the quicker it starts and the longer it settles.</param>
        public ExponentialEaseOut(double exponent = 5)
        {
            k = exponent;
            scale = Math.Exp(k) - 1;
        }

        /// <inheritdoc/>
        public override double Ease(double progress) => 1 - (Math.Exp(k * (1 - progress)) - 1) / scale;
    }

    /// <summary>
    /// The kit's timings and easing, shared by <see cref="TileGrid"/>, <see cref="Hub"/> and the other controls, as
    /// the console's dashboard moves. Set them at startup to change how all the controls move.
    /// </summary>
    public static class Motion
    {
        /// <summary>
        /// How long a grid's scroll to keep the selection in view takes, in milliseconds. The default is 150.
        /// </summary>
        public static int ScrollMs = 150;

        /// <summary>
        /// How long a grid's tiles take to move to their places when it shows other items
        /// (<see cref="TileGrid.ShowItems(IList{object}, int, double, Func{object, object})"/>), in milliseconds. The
        /// default is 350; 0 puts them there at once.
        /// </summary>
        public static int RearrangeMs = 350;

        /// <summary>
        /// How long a hub section takes to slide in, in milliseconds. The default is 160.
        /// </summary>
        public static int SectionMs = 160;
        /// <summary>
        /// How far a hub section slides in, in pixels. The default is 40.
        /// </summary>
        public static double SectionDistance = 40;

        /// <summary>
        /// Whether a hub section fades in as it slides, and when it's first built. On by default.
        /// </summary>
        public static bool SectionFade = true;
        /// <summary>
        /// How long a hub section takes to fade in, in milliseconds. The default is 300.
        /// </summary>
        public static int SectionFadeMs = 300;

        /// <summary>
        /// How long a hub section's wallpaper takes to fade into the next one's, in milliseconds. The default is 300;
        /// 0 swaps at once.
        /// </summary>
        public static int WallpaperFadeMs = 300;

        /// <summary>
        /// Whether a grid keeps its tiles, and the surface they're on, as bitmaps while it scrolls. Off by default: on
        /// the console's GPU it draws slower (48 ms a frame against 33 without, scrolling a shelf of covers) and torn,
        /// tiles showing strips of others.
        /// </summary>
        public static bool CacheWhileScrolling = false;

        /// <summary>
        /// Makes the easing for things coming to rest: quick at first, then settling. An
        /// <see cref="ExponentialEaseOut"/> with an exponent of 5.
        /// </summary>
        public static Easing EaseOut() => new ExponentialEaseOut(5);
    }

    /// <summary>
    /// Runs work on the UI thread that gives way to the user: it runs between frames, up to 30 ms a frame, once the
    /// controller has been left alone a while. The kit's controls call <see cref="Input"/> on each move, and use it to
    /// make tiles ahead of a scroll while the user is still. Call it from the UI thread only, except
    /// <see cref="WaitWhileMoving"/>.
    /// </summary>
    public static class UiIdle
    {
        /// <summary>
        /// How long the user is to be still before <see cref="Post"/>'s work runs, in milliseconds: 250.
        /// </summary>
        public const int QuietMs = 250;
        /// <summary>
        /// A longer quiet time, in milliseconds, for less urgent work, such as work off the UI thread that waits
        /// with <see cref="WaitWhileMoving"/>: 500.
        /// </summary>
        public const int BackgroundQuietMs = 500;
        const int FrameBudgetMs = 30;

        sealed class Job
        {
            public Func<bool> Step;
            public int QuietMs;
        }

        static readonly List<Job> jobs = new();
        static volatile int lastInput;
        static int frameStart;
        static DispatcherTimer timer;

        /// <summary>
        /// Marks that the user has just moved, so idle work waits. Controls that move on input call it.
        /// </summary>
        public static void Input() => lastInput = Environment.TickCount;

        /// <summary>
        /// The time since the last <see cref="Input"/>, in milliseconds.
        /// </summary>
        public static int SinceInput => Environment.TickCount - lastInput;

        /// <summary>
        /// Whether the idle work of this frame is still within its 30 ms. A step that does a little at a time can
        /// check it to do more in the same frame.
        /// </summary>
        public static bool HasTime => Environment.TickCount - frameStart < FrameBudgetMs;

        /// <summary>
        /// Blocks the calling thread until the user has been still for <paramref name="quietMs"/> milliseconds. For
        /// work on another thread; don't call it on the UI thread.
        /// </summary>
        /// <param name="quietMs">How long the user is to have been still, in milliseconds.</param>
        public static void WaitWhileMoving(int quietMs)
        {
            int since;
            while ((since = SinceInput) < quietMs)
                System.Threading.Thread.Sleep(Math.Max(20, quietMs - since));
        }

        /// <summary>
        /// Runs an action once, on the UI thread, once the user has been still for <see cref="QuietMs"/>.
        /// </summary>
        public static void Post(Action action) => Run(() =>
        {
            action();
            return false;
        }, QuietMs);

        /// <summary>
        /// Calls a step once the user has been still for <paramref name="quietMs"/>, and again each frame for as long
        /// as it returns <c>true</c>. A step that throws is logged to the console and not called again.
        /// </summary>
        /// <param name="step">Does a part of the work; returns <c>true</c> while there's more.</param>
        /// <param name="quietMs">How long the user is to have been still before each step, in milliseconds.</param>
        public static void Run(Func<bool> step, int quietMs)
        {
            jobs.Add(new Job { Step = step, QuietMs = quietMs });
            if (timer == null)
            {
                timer = new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Background, (_, _) => OnFrame());
            }
            timer.Start();
        }

        static void OnFrame()
        {
            frameStart = Environment.TickCount;
            foreach (Job job in jobs.ToArray())
            {
                if (!HasTime)
                    break;
                if (SinceInput < job.QuietMs)
                    continue;
                bool more;
                try
                {
                    more = job.Step();
                }
                catch (Exception error)
                {
                    Console.WriteLine($"Idle work failed: {error}");
                    more = false;
                }
                if (!more)
                    jobs.Remove(job);
            }
            if (jobs.Count == 0)
                timer.Stop();
        }
    }

    /// <summary>
    /// Makes the tiles for a <see cref="TileGrid"/>'s items and shows the selection on them. Set a grid's
    /// <see cref="TileGrid.TileTemplate"/> to one. The kit's templates derive from <see cref="TileTemplateBase"/>.
    /// </summary>
    public interface ITileTemplate
    {
        /// <summary>
        /// Makes the tile for an item. The grid sizes and places it.
        /// </summary>
        /// <param name="item">One of the grid's <see cref="TileGrid.Items"/>.</param>
        /// <returns>The tile.</returns>
        Control Create(object item);

        /// <summary>
        /// Shows or hides the selection on a tile made by <see cref="Create"/>.
        /// </summary>
        /// <param name="tile">The tile.</param>
        /// <param name="selected">Whether the tile is the selected one and the selection shows.</param>
        /// <param name="focused">Whether the grid has focus.</param>
        void SetSelected(Control tile, bool selected, bool focused);
    }

    /// <summary>
    /// A tile template whose tiles can show another item: a tile scrolled out of view is kept, hidden, and shown again
    /// for an item scrolled to, in place of a new one. Making a tile is most of a scroll's work on the UI thread, so a
    /// grid of many items scrolls faster with a template that reuses its tiles.
    /// </summary>
    public interface IReusableTileTemplate : ITileTemplate
    {
        /// <summary>
        /// Gets the kind of an item's tile. Tiles of the same kind (by <see cref="object.Equals(object)"/>) can show
        /// each other's items.
        /// </summary>
        /// <param name="item">One of the grid's items.</param>
        /// <returns>The kind, or <c>null</c> for an item whose tile is never reused.</returns>
        object Kind(object item);

        /// <summary>
        /// Makes a tile of the item's kind show the item. Called only with tiles this template made.
        /// </summary>
        /// <param name="tile">A tile made by <see cref="ITileTemplate.Create"/> for an item of the same kind.</param>
        /// <param name="item">The item to show.</param>
        void Reuse(Control tile, object item);
    }

    /// <summary>
    /// The way a <see cref="TileGrid"/> scrolls.
    /// </summary>
    public enum ScrollDirection
    {
        /// <summary>
        /// Rows of tiles that scroll sideways, like a shelf of covers.
        /// </summary>
        Horizontal,
        /// <summary>
        /// Columns of tiles that scroll down, like a list.
        /// </summary>
        Vertical,
    }

    /// <summary>
    /// An edge of a <see cref="TileGrid"/>, reached by moving past its first or last tile.
    /// </summary>
    public enum Edge
    {
        /// <summary>The left edge.</summary>
        Left,
        /// <summary>The right edge.</summary>
        Right,
        /// <summary>The top edge.</summary>
        Top,
        /// <summary>The bottom edge.</summary>
        Bottom,
    }

    /// <summary>
    /// The data of <see cref="TileGrid.EdgeReached"/>: the selection was moved past an edge of the grid.
    /// </summary>
    public class EdgeEventArgs : EventArgs
    {
        /// <summary>
        /// Creates the data for a move past an edge.
        /// </summary>
        /// <param name="edge">The edge moved past.</param>
        /// <param name="sincePreviousMove">The time since the move before this one, in any grid, in milliseconds.</param>
        /// <param name="held">Whether a held D-pad or stick made the move, not a new press.</param>
        public EdgeEventArgs(Edge edge, int sincePreviousMove, bool held = false)
        {
            Edge = edge;
            SincePreviousMove = sincePreviousMove;
            Held = held;
        }

        /// <summary>
        /// Reached by a held D-pad or stick moving on, not a new press: a hub stays on its section.
        /// </summary>
        public bool Held { get; }

        /// <summary>
        /// The edge moved past.
        /// </summary>
        public Edge Edge { get; }

        /// <summary>
        /// The time since the move before this one, in any grid, in milliseconds.
        /// </summary>
        public int SincePreviousMove { get; }

        /// <summary>
        /// Set it to <c>true</c> when the move was taken, such as by moving the focus to another control; the D-pad
        /// or stick event is then marked handled.
        /// </summary>
        public bool Handled { get; set; }
    }

    /// <summary>
    /// The data of <see cref="TileGrid.ItemInvoked"/> and <see cref="TileGrid.ItemButton"/>: a button pressed on the
    /// selected item.
    /// </summary>
    public class ItemEventArgs : EventArgs
    {
        /// <summary>
        /// Creates the data for a button pressed on an item.
        /// </summary>
        /// <param name="item">The selected item, or <c>null</c>.</param>
        /// <param name="button">The button pressed.</param>
        public ItemEventArgs(object item, GamePadButton button)
        {
            Item = item;
            Button = button;
        }

        /// <summary>
        /// The selected item; <c>null</c> for <see cref="TileGrid.ItemButton"/> when the grid has no items.
        /// </summary>
        public object Item { get; }
        /// <summary>
        /// The button pressed.
        /// </summary>
        public GamePadButton Button { get; }
        /// <summary>
        /// Set it to <c>true</c> in <see cref="TileGrid.ItemButton"/> when the button was taken; the button event is
        /// then marked handled. <see cref="TileGrid.ItemInvoked"/> is always taken.
        /// </summary>
        public bool Handled { get; set; }
    }

    /// <summary>
    /// A scrolling grid or list of tiles, moved through with the D-pad or the left stick, paging with the triggers;
    /// one line or many, horizontal or vertical. It takes focus as one control, draws the selection itself, and only
    /// makes tiles for the part on screen, so large libraries stay fast. A opens the selected item
    /// (<see cref="ItemInvoked"/>); other buttons are offered to the page through <see cref="ItemButton"/>. Moving
    /// past an edge raises <see cref="EdgeReached"/>.
    /// </summary>
    /// <remarks>
    /// Set <see cref="TileTemplate"/> to make the tiles, then <see cref="Items"/>. A held D-pad or stick speeds up the
    /// longer it's held; fast enough, the grid quick-scrolls (<see cref="QuickScroll"/>).
    /// <para>
    /// Across the scroll the grid asks for its lines' room: a grid scrolling sideways is as tall as <see cref="Lines"/>
    /// tiles and the spaces between them unless it's given a height, and one scrolling down, with a
    /// <see cref="TileWidth"/>, as wide. Along the scroll it asks for nothing and takes the room it's given, so give it
    /// that: a width or a stretched place sideways, a height or a star row down.
    /// </para>
    /// </remarks>
    public partial class TileGrid : UserControl
    {
        // Past the dead zone, as GamePad's events have them: with the Silverlight runtime's dead zones a stick moves the
        // selection at 76% of its way and is let go at 62%, and a trigger pages at 56% and is let go at 38%.
        const double StickThreshold = 0.55;
        // A trigger pulled past this pages; held, it pages on (TriggerPageMs); let go below the release, it stops.
        const double TriggerPull = 0.5;
        const double TriggerRelease = 0.3;
        // A stick pushed past StickThreshold moves; held, it moves again as often as the runtime repeated a stick, by
        // how far it's pushed past StickFrom.
        const double StickFrom = 0.3;

        readonly Canvas viewport = new Canvas();
        readonly Canvas surface = new Canvas();
        readonly TranslateTransform scroll = new TranslateTransform();
        readonly TextBlock emptyText = new TextLabel();
        readonly Dictionary<int, Control> realized = new();

        /// <summary>
        /// The number of tiles made by all grids since the app started, for profiling.
        /// </summary>
        public static int TilesMade;
        /// <summary>
        /// The time all grids have spent making tiles and showing spare tiles again, in milliseconds, for profiling.
        /// </summary>
        public static int TileMakingMs;
        /// <summary>
        /// The number of spare tiles shown again for another item (<see cref="IReusableTileTemplate.Reuse"/>) by all
        /// grids, for profiling.
        /// </summary>
        public static int TilesReused;
        /// <summary>
        /// The number of spare tiles shown again for the item they showed before, as they were, by all grids, for
        /// profiling.
        /// </summary>
        public static int TilesKept;
        // Tiles scrolled out of view, hidden on the surface, by kind, for IReusableTileTemplate, oldest first, each with
        // the item it showed; each tile's kind; and the spare showing each item of these items. A tile scrolled back to
        // is the spare still showing its item, shown again as it is, without the template's Reuse: text laid out again
        // was most of a step's work on the console (docs/console-runs.md, "Spares kept by item"). Another item takes
        // the oldest spare, so that the ones scrolled out last are still there when the user turns back.
        readonly Dictionary<object, LinkedList<(Control Tile, object Item, int Index)>> spares = new();
        readonly Dictionary<Control, object> kinds = new();
        readonly Dictionary<object, LinkedListNode<(Control Tile, object Item, int Index)>> parked = new();
        int spareCount;
        const int MaxSpares = 128;
        /// <summary>
        /// How far, in items, a spare tile's item is to be from an item for the spare to be reused for it, for all
        /// grids. Nearer spares are kept for their own items, so that a scroll back finds its tiles as they were, and
        /// a new tile is made instead. The default is 64.
        /// </summary>
        public static int KeepDistance = 64;
        /// <summary>
        /// How many lines of tiles a grid makes ahead of the view, on either side, while the user is still, for all
        /// grids: hidden, as spares for their items, ready for the first steps of a scroll. Only for an
        /// <see cref="IReusableTileTemplate"/>. The default is 10; 0 makes none.
        /// </summary>
        public static int AheadLines = 10;
        /// <summary>
        /// The number of tiles made ahead of the view (<see cref="AheadLines"/>) by all grids, for profiling.
        /// </summary>
        public static int TilesMadeAhead;
        bool aheadWaiting;
        // The template the tiles on screen were made with.
        ITileTemplate tilesTemplate;
        // The items' TileKeys, each worked out when first needed.
        string[] keys;
        // While new items are shown, the tiles of the items before by TileKey, for the new items that look the same.
        Dictionary<string, Control> reusable;
        System.Threading.CancellationTokenSource scrolling = new();

        IList<object> items = new List<object>();
        int selectedIndex = -1;
        double offset;

        // The scroll under way: from where, since when (XboxApp.AnimationNow) and for how long; 0 ms when none.
        double scrollFrom;
        double scrollStart;
        int scrollMs;
        bool focused;
        bool marginWaiting;
        double padOutside = double.NaN;
        // The most a selected tile has been seen to reach past its place, grown by its ScaleTransform, since the
        // template was set (Raise): the default PadOutside for templates that aren't a TileTemplateBase.
        double grownReach;
        ITileTemplate tileTemplate;
        double tileWidth, tileHeight, spacing;
        int lineTotal;
        ScrollDirection direction;
        int stickDirection;
        int triggerDirection;
        double triggerPosition;
        readonly DispatcherTimer triggerRepeat = new DispatcherTimer();

        /// <summary>
        /// The number of animated scrolls this grid has begun, for profiling.
        /// </summary>
        public int Scrolls;

        /// <summary>
        /// Creates a grid of one row of 200 by 200 pixel tiles 16 pixels apart, scrolling sideways, keeping one tile
        /// visible past the selection.
        /// </summary>
        public TileGrid()
        {
            dpadGlide = new Glide(this);
            stickGlide = new Glide(this);
            Focusable = true;
            TileWidth = 200;
            TileHeight = 200;
            Spacing = 16;
            Lines = 1;
            Direction = ScrollDirection.Horizontal;
            LeadTiles = 1;
            ShowsSelectionUnfocused = true;

            // The viewport's clip, PadOutside past the grid, is the grid's: a UserControl clips to its bounds, which cut off
            // the selected tile's growth at the grid's edge.
            ClipToBounds = false;
            viewport.Clip = new RectangleGeometry();
            surface.RenderTransform = scroll;
            surface.HorizontalAlignment = HorizontalAlignment.Left;
            surface.VerticalAlignment = VerticalAlignment.Top;
            viewport.Children.Add(surface);
            emptyText.FontSize = 24;
            emptyText.Opacity = 0.7;
            emptyText.Foreground = Palette.Text;
            emptyText.TextWrapping = TextWrapping.Wrap;
            emptyText.IsVisible = false;
            viewport.Children.Add(emptyText);
            viewport.Children.Add(quickFrame);
            Content = viewport;

            SizeChanged += (_, _) =>
            {
                viewport.Width = ActualWidth;
                viewport.Height = ActualHeight;
                UpdateClip();
                emptyText.Width = ActualWidth;
                if (TileWidth <= 0)
                {
                    // Tiles as wide as the grid follow its width.
                    DropTiles();
                }
                // A selection made before the grid had a size is scrolled to now.
                if (selectedIndex >= 0 && selectedIndex < items.Count)
                    ScrollTo(selectedIndex, false);
                Realize();
            };
            AddHandler(GamePad.ButtonDownEvent, OnButtonDown);
            AddHandler(GamePad.ThumbStickMovedEvent, OnThumbStickMoved);
            AddHandler(GamePad.TriggerMovedEvent, OnTriggerMoved);
            TakeMouse();
            triggerRepeat.Interval = TimeSpan.FromMilliseconds(GlideTickMs);
            triggerRepeat.Tick += (_, _) =>
            {
                if (!focused)
                {
                    StopTriggerRepeat();
                    return;
                }
                int now = Environment.TickCount;
                if (now - triggerNextPage < 0)
                    return;
                if (!Page(triggerDirection))
                    StopTriggerRepeat();
                triggerNextPage = now + TriggerPageMs(triggerPosition);
            };
        }

        double ActualWidth => Bounds.Width;
        double ActualHeight => Bounds.Height;

        /// <summary>
        /// Asks for the lines' room across the scroll: <see cref="Lines"/> tiles and the spaces between them, the height
        /// of a grid scrolling sideways, or the width of one scrolling down when <see cref="TileWidth"/> isn't 0 (0
        /// otherwise, for tiles as wide as the room given). Along the scroll it asks for nothing and takes the room it's
        /// given. A Width or Height set on the grid still wins.
        /// </summary>
        protected override Size MeasureOverride(Size availableSize)
        {
            // The content is measured, but its size isn't the grid's: the viewport is sized to the grid's last bounds
            // (SizeChanged), which would keep the grid from ever getting smaller.
            base.MeasureOverride(availableSize);
            int lines = Math.Max(1, Lines);
            Thickness padding = Padding;
            if (Direction == ScrollDirection.Horizontal)
                return new Size(0, lines * TileHeight + (lines - 1) * Spacing + padding.Top + padding.Bottom);
            if (TileWidth > 0)
                return new Size(lines * TileWidth + (lines - 1) * Spacing + padding.Left + padding.Right, 0);
            return default;
        }

        /// <inheritdoc/>
        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);
            if (change.Property == IsFocusedProperty)
            {
                focused = IsFocused;
                RefreshSelection();
                if (!focused)
                    StopTriggerRepeat();
            }
        }

        // LT pages back and RT forward, as on the console's dashboard; held, another page after 375 ms, as a held D-pad,
        // then as often as the Silverlight runtime repeated a trigger pulled that far, but never before the page's
        // scroll has eased in.
        static int TriggerPageMs(double position) =>
            (int)Math.Max(Motion.ScrollMs, GamePadInput.AnalogRepeatMs(position));

        int triggerNextPage;

        void OnTriggerMoved(object sender, GamePadTriggerMovedEventArgs e)
        {
            int direction = e.Side == GamePadSide.Left ? -1 : 1;
            if (direction == triggerDirection)
                triggerPosition = e.Position;
            if (e.Position >= TriggerPull && triggerDirection != direction)
            {
                triggerDirection = direction;
                triggerPosition = e.Position;
                triggerNextPage = Environment.TickCount + StickFirstRepeatMs;
                e.Handled = Page(direction);
                triggerRepeat.Start();
            }
            else if (e.Position < TriggerRelease && triggerDirection == direction)
            {
                StopTriggerRepeat();
            }
        }

        void StopTriggerRepeat()
        {
            triggerDirection = 0;
            triggerRepeat.Stop();
        }

        /// <summary>
        /// About how many tiles a screen of the grid shows: the whole lines that fit, times <see cref="Lines"/>. Before
        /// the grid is laid out, a 1280 by 720 screen's.
        /// </summary>
        public int ItemsOnScreen => LinesOnScreen * Lines;

        // The whole lines of tiles on screen at once; a full screen's before the grid is laid out.
        int LinesOnScreen
        {
            get
            {
                bool horizontal = Direction == ScrollDirection.Horizontal;
                double length = horizontal ? ActualWidth : ActualHeight;
                if (length <= 0)
                    length = horizontal ? 1280 : 720;
                double step = horizontal ? StepX : StepY;
                return Math.Max(1, (int)((length + Spacing) / step));
            }
        }

        /// <summary>
        /// Moves the selection a screen of lines back or forward, staying in its row or column, as LT and RT do.
        /// </summary>
        /// <param name="direction">-1 to page back, 1 to page forward.</param>
        /// <returns><c>false</c> when the selection is at that end already or the grid has no items.</returns>
        public bool Page(int direction)
        {
            UiIdle.Input();
            if (items.Count == 0 || direction == 0)
                return false;
            int line = selectedIndex / Lines;
            int within = selectedIndex % Lines;
            int target = Math.Max(0, Math.Min(LineCount - 1, line + direction * LinesOnScreen));
            if (target == line)
                return false;
            Select(Math.Min(target * Lines + within, items.Count - 1), true);
            return true;
        }

        /// <summary>
        /// How fast a held D-pad direction or stick moves the selection in all grids, in tiles a second (a line of a
        /// grid of two rows is two tiles, so it goes half as many lines). At first a held input repeats at a share of
        /// the console's repeat rate (1000 / (375 - 345 x how far it's pushed) a second, 33 a second pushed all the
        /// way): <c>ShelfSpeed</c> (default 0.5) for a grid scrolling sideways, <c>ListSpeed</c> (default 0.25) for
        /// one scrolling down, read item by item. After <see cref="GlideRampFromMs"/> it speeds up, reaching
        /// <c>TopSpeed</c> (default 40) <see cref="GlideRampMs"/> later, up to the share of <c>TopSpeed</c> the stick
        /// is pushed. <see cref="RepeatSpeed"/> sets the starting share for one grid.
        /// </summary>
        public static double ShelfSpeed = 0.5, ListSpeed = 0.25, TopSpeed = 40;
        /// <summary>
        /// How long a D-pad direction or stick is held in a grid scrolling sideways before it speeds up
        /// (<c>GlideRampFromMs</c>, default 1000), and how long it then takes to reach <see cref="TopSpeed"/>
        /// (<c>GlideRampMs</c>, default 1500), in milliseconds, for all grids.
        /// </summary>
        public static int GlideRampFromMs = 1000, GlideRampMs = 1500;
        /// <summary>
        /// How long a D-pad direction or stick is held in a grid scrolling down before it speeds up, in milliseconds,
        /// for all grids: a list starts slower, so it speeds up sooner. The default is 500.
        /// </summary>
        public static int ListRampFromMs = 500;
        const int GlideTickMs = 30;

        /// <summary>
        /// The share of the console's repeat rate a held input starts at in this grid; <see cref="double.NaN"/> (the
        /// default) for <see cref="ShelfSpeed"/> scrolling sideways and <see cref="ListSpeed"/> scrolling down.
        /// </summary>
        public double RepeatSpeed { get; set; } = double.NaN;

        double TilesPerSecond(double push, int heldMs)
        {
            double share = double.IsNaN(RepeatSpeed) ? (Direction == ScrollDirection.Horizontal ? ShelfSpeed : ListSpeed) : RepeatSpeed;
            push = Math.Clamp(push, 0, 1);
            double start = 1000 / GamePadInput.AnalogRepeatMs(push) * share;
            int rampFrom = Direction == ScrollDirection.Horizontal ? GlideRampFromMs : ListRampFromMs;
            if (heldMs <= rampFrom)
                return start;
            double full = 1000 / GamePadInput.AnalogRepeatMs(1) * share;
            double ramped = full + (TopSpeed - full) * (heldMs - rampFrom) / GlideRampMs;
            return Math.Max(start, Math.Min(ramped, TopSpeed * push));
        }

        // A held input's moves: when it was first pressed, when lines were last worked out, and the part of a line
        // gone and not yet moved.
        sealed class Glide
        {
            readonly TileGrid grid;
            int start, last;

            public Glide(TileGrid grid) => this.grid = grid;
            double owed;

            /// <summary>
            /// Lines moved since pressed, and how many it had moved when the selection came to the page's edge (-1:
            /// not yet).
            /// </summary>
            public int Moved, EdgeAt;

            public void Start()
            {
                start = last = Environment.TickCount;
                owed = 0;
                Moved = 0;
                EdgeAt = -1;
            }

            /// <summary>
            /// Counts on from now, keeping when it was first pressed.
            /// </summary>
            public void Restart()
            {
                last = Environment.TickCount;
                owed = 0;
            }

            /// <summary>
            /// Lines a second, pushed this far, by now.
            /// </summary>
            public double LinesPerSecond(double push) =>
                grid.TilesPerSecond(push, Environment.TickCount - start) / Math.Max(1, grid.Lines);

            /// <summary>
            /// The whole lines to move by now, pushed this far.
            /// </summary>
            public int Lines(double push)
            {
                int now = Environment.TickCount;
                double elapsed = Math.Min(100, now - last);
                last = now;
                owed += grid.TilesPerSecond(push, now - start) / Math.Max(1, grid.Lines) * elapsed / 1000;
                int lines = (int)owed;
                owed -= lines;
                return lines;
            }
        }

        readonly Glide dpadGlide, stickGlide;
        bool dpadRepeating;
        // When the stick was pushed into its direction, and whether it has moved again since, held.
        int stickPushed;
        bool stickRepeating;
        const int StickFirstRepeatMs = 375;

        /// <summary>
        /// How fast a held input is to move, in lines a second, before a grid quick-scrolls (see
        /// <see cref="QuickScroll"/>), for all grids. The default is 8.
        /// </summary>
        public static double QuickLinesPerSecond = 8;
        /// <summary>
        /// When a held input starts a quick scroll, for all grids: once it has made <c>QuickMovesTimes</c> (default 2)
        /// times the moves it took the selection to reach the edge of the page, and at least a page of moves; in a
        /// grid scrolling sideways, <c>QuickShelfMovesTimes</c> (default 3) times, and at least
        /// <c>QuickShelfPages</c> (default 2) pages.
        /// </summary>
        public static int QuickMovesTimes = 2, QuickShelfMovesTimes = 3, QuickShelfPages = 2;
        /// <summary>
        /// Whether grids quick-scroll, for all grids; on by default. A D-pad or stick held long enough, fast enough
        /// (<see cref="QuickLinesPerSecond"/>), with the selection at the edge of the page and at least a page still to
        /// go, quick-scrolls: a frame takes the selection's place at that edge and the tiles glide under it at the
        /// held input's speed. Let go, or at the end, the frame slows into the tile ahead, which is then selected.
        /// </summary>
        public static bool QuickScroll = true;
        const int QuickIdleMs = 120;

        bool quick;
        // Where the frame is, in lines (a fraction while gliding), which way it goes, how fast, and when the input
        // last said to keep going.
        double quickLine;
        int quickDirection;
        double quickSpeed;
        int quickInput;
        double quickLast;
        // Let go: the frame goes on to the next tile, slowing into it, and that's the selection.
        bool quickSettling;
        // How fast the frame slows into where it stops, a second: as the scroll's EaseOut (5 over ScrollMs).
        static double QuickSettleRate => 5000.0 / Math.Max(1, Motion.ScrollMs);
        readonly Border quickFrame = new Border
        {
            BorderThickness = new Thickness(4), IsVisible = false, IsHitTestVisible = false, RenderTransform = new ScaleTransform(),
        };

        // A held input's say, along the scroll: true when it's quick scrolling, and the input's steps are left out.
        bool Quick(int direction, double push, Glide glide)
        {
            if (!QuickScroll || items.Count == 0 || direction == 0)
                return false;
            double speed = glide.LinesPerSecond(push);
            if (quick && direction != quickDirection)
            {
                EndQuick();
                return false;
            }
            if (!quick)
            {
                int line = selectedIndex / Lines;
                // A page at least still to go: less is over as soon as it starts.
                int ahead = direction > 0 ? LineCount - 1 - line : line;
                if (speed < QuickLinesPerSecond || ahead < LinesOnScreen || !AtPageEdge(line, direction))
                    return false;
                // Twice the moves it took to get to the edge (three times in a shelf), and at least a page of them (two
                // in a shelf).
                if (glide.EdgeAt < 0)
                    glide.EdgeAt = glide.Moved;
                bool shelf = Direction == ScrollDirection.Horizontal;
                int times = shelf ? QuickShelfMovesTimes : QuickMovesTimes;
                int pages = shelf ? QuickShelfPages : 1;
                if (glide.Moved < Math.Max(times * glide.EdgeAt, pages * LinesOnScreen))
                    return false;
                StartQuick(direction);
            }
            quickSpeed = Math.Max(QuickLinesPerSecond, speed);
            quickInput = Environment.TickCount;
            quickSettling = false;
            return true;
        }

        // Whether a step from the line the way it's going scrolls the grid: the selection's at the edge of the page,
        // where the grid moves under it. Before that it moves over the page as any held move does.
        bool AtPageEdge(int line, int direction)
        {
            bool horizontal = Direction == ScrollDirection.Horizontal;
            double step = horizontal ? StepX : StepY;
            double size = horizontal ? Width0 : TileHeight;
            double view = horizontal ? ActualWidth : ActualHeight;
            double lead = LeadTiles * step;
            double next = (line + direction) * step;
            return direction > 0 ? next + size + lead > offset + view + 0.5 : next - lead < offset - 0.5;
        }

        // Which way along the scroll a D-pad button or a stick direction (1 left, 2 right, 3 up, 4 down) goes; 0 across.
        int Along(GamePadButton button) => Along(button switch
        {
            GamePadButton.DPadLeft => 1, GamePadButton.DPadRight => 2, GamePadButton.DPadUp => 3, GamePadButton.DPadDown => 4, _ => 0,
        });

        int Along(int stick)
        {
            bool horizontal = Direction == ScrollDirection.Horizontal;
            return stick switch
            {
                1 when horizontal => -1, 2 when horizontal => 1, 3 when !horizontal => -1, 4 when !horizontal => 1, _ => 0,
            };
        }

        void StartQuick(int direction)
        {
            FinishRearrange();
            quick = true;
            quickSettling = false;
            quickDirection = direction;
            quickLine = selectedIndex / Lines;
            quickLast = XboxApp.AnimationNow;
            // From where the scroll is by now, without its animation.
            double now = ScrollNow();
            StopScroll();
            scrollMs = 0;
            offset = now;
            SetScroll(now);
            if (realized.TryGetValue(selectedIndex, out Control tile))
            {
                TileTemplate.SetSelected(tile, false, focused);
                Raise(tile, false);
            }
            quickFrame.BorderBrush = Palette.Accent;
            // As the selected tile shows it (TileTemplateBase): an accent frame on the tile, grown as the tile grows.
            quickFrame.Width = Width0;
            quickFrame.Height = TileHeight;
            var grow = (ScaleTransform)quickFrame.RenderTransform;
            if (TileTemplate is TileTemplateBase selection)
            {
                grow.ScaleX = grow.ScaleY = selection.SelectedGrow;
                quickFrame.RenderTransformOrigin = selection.SelectedGrowOrigin;
            }
            else
            {
                grow.ScaleX = grow.ScaleY = 1;
            }
            quickFrame.IsVisible = true;
            PlaceQuickFrame();
            XboxApp.Frame += QuickFrame;
        }

        void QuickFrame()
        {
            double now = XboxApp.AnimationNow;
            double elapsed = Math.Min(50, now - quickLast);
            quickLast = now;
            if (!focused)
            {
                EndQuick();
                return;
            }
            if (!quickSettling && Environment.TickCount - quickInput > QuickIdleMs)
                quickSettling = true;
            UiIdle.Input();
            double last = LineCount - 1;
            // Where it's going: on to the next tile when let go, else the end. It slows into it as the scroll eases into
            // a selection, from the held speed.
            double stop = quickSettling ? AheadLine() : quickDirection > 0 ? last : 0;
            double left = Math.Abs(stop - quickLine);
            double speed = Math.Min(quickSpeed, left * QuickSettleRate);
            double moved = speed * elapsed / 1000;
            bool there = moved >= left || (left - moved) * (Direction == ScrollDirection.Horizontal ? StepX : StepY) < 0.5;
            quickLine = there ? stop : quickLine + quickDirection * moved;
            // The scroll follows once the frame is at its edge, and never goes back the other way.
            bool horizontal = Direction == ScrollDirection.Horizontal;
            double step = horizontal ? StepX : StepY;
            double size = horizontal ? Width0 : TileHeight;
            double view = horizontal ? ActualWidth : ActualHeight;
            double lead = LeadTiles * step;
            double position = quickLine * step;
            double target = offset;
            if (quickDirection > 0)
                target = Math.Max(offset, position + size + lead - view);
            else
                target = Math.Min(offset, position - lead);
            target = Math.Max(0, Math.Min(target, Math.Max(0, LineCount * step - Spacing - view)));
            if (target != offset)
            {
                Realize(Math.Min(offset, target), Math.Max(offset, target), false);
                offset = target;
                SetScroll(target);
            }
            int index = Math.Min(items.Count - 1, (int)Math.Round(quickLine) * Lines + selectedIndex % Lines);
            selectedIndex = index;
            PlaceQuickFrame();
            if (there)
                EndQuick((int)stop);
        }

        // The line the frame is at or next comes to, the way it's going: never back.
        int AheadLine()
        {
            int line = quickDirection > 0 ? (int)Math.Ceiling(quickLine - 0.001) : (int)Math.Floor(quickLine + 0.001);
            return Math.Max(0, Math.Min(LineCount - 1, line));
        }

        // The frame over where quickLine is, in the selection's row or column.
        void PlaceQuickFrame()
        {
            bool horizontal = Direction == ScrollDirection.Horizontal;
            double along = quickLine * (horizontal ? StepX : StepY) - offset;
            double across = (selectedIndex % Lines) * (horizontal ? StepY : StepX);
            Canvas.SetLeft(quickFrame, Math.Round(horizontal ? along : across));
            Canvas.SetTop(quickFrame, Math.Round(horizontal ? across : along));
        }

        // Whole pixels, as ScrollTo's (WholePixels).
        void SetScroll(double at)
        {
            bool horizontal = Direction == ScrollDirection.Horizontal;
            scroll.X = horizontal ? -Math.Round(at) : 0;
            scroll.Y = horizontal ? 0 : -Math.Round(at);
        }

        void EndQuick() => EndQuick(AheadLine());

        void EndQuick(int line)
        {
            if (!quick)
                return;
            quick = false;
            XboxApp.Frame -= QuickFrame;
            quickFrame.IsVisible = false;
            int index = Math.Min(items.Count - 1, line * Lines + selectedIndex % Lines);
            // The selection shows again on the tile under the frame, and the grid settles with it at the frame's edge.
            selectedIndex = -1;
            Select(index, true, false);
            bool horizontal = Direction == ScrollDirection.Horizontal;
            double step = horizontal ? StepX : StepY;
            double size = horizontal ? Width0 : TileHeight;
            double view = horizontal ? ActualWidth : ActualHeight;
            double lead = LeadTiles * step;
            double position = (index / Lines) * step;
            double target = quickDirection > 0 ? position + size + lead - view : position - lead;
            if (position - lead >= offset && position + size + lead <= offset + view)
                target = quickDirection > 0 ? Math.Max(offset, target) : Math.Min(offset, target);
            target = Math.Round(Math.Max(0, Math.Min(target, Math.Max(0, LineCount * step - Spacing - view))));
            if (target != offset)
                ScrollToOffset(target, true);
            else
                Realize();
        }

        /// <summary>
        /// Room around the grid, in pixels, that tiles are drawn into rather than clipped at the grid's edge, for a
        /// selected tile to grow into. By default it's what the selected tile grows past its place: with a
        /// <see cref="TileTemplateBase"/>, the most its <see cref="TileTemplateBase.SelectedGrow"/> takes it past any
        /// edge, from its <see cref="TileTemplateBase.SelectedGrowOrigin"/> (6 pixels for a 200-pixel tile grown by
        /// 1.06 from its centre), from the start. With any other template, such as a <see cref="MixedTileTemplate"/>,
        /// it's the most a selected tile's <see cref="ScaleTransform"/> has taken it past its place, from its
        /// <see cref="Visual.RenderTransformOrigin"/>, since the template was set: 0 until a tile grows. Setting it gives
        /// that room instead; <c>double.NaN</c> goes back to the default. Tiles part scrolled out of the grid show this
        /// far past its edge too.
        /// </summary>
        public double PadOutside
        {
            get => double.IsNaN(padOutside) ? GrowRoom : padOutside;
            set
            {
                padOutside = value;
                UpdateClip();
            }
        }

        // How far the selected tile, grown by its template, reaches past its place on its farthest side, rounded up:
        // worked out from a TileTemplateBase's growth; for any other template, the most seen on a selected tile (Raise).
        double GrowRoom
        {
            get
            {
                if (tileTemplate is not TileTemplateBase look)
                    return grownReach;
                if (!(look.SelectedGrow > 1))
                    return 0;
                var size = new Size(Width0, TileHeight);
                return Reach(size, look.SelectedGrowOrigin.ToPixels(size), look.SelectedGrow - 1, look.SelectedGrow - 1);
            }
        }

        // How far a tile of this size, grown by 1 + x across and 1 + y down from origin, reaches past its place on its
        // farthest side, rounded up.
        static double Reach(Size size, Point origin, double x, double y) =>
            Math.Ceiling(Math.Max(Math.Max(origin.X, size.Width - origin.X) * Math.Max(0, x),
                                  Math.Max(origin.Y, size.Height - origin.Y) * Math.Max(0, y)));

        void UpdateClip()
        {
            if (viewport.Clip is not RectangleGeometry clip)
                return;
            double pad = PadOutside;
            clip.Rect = new Rect(-pad, -pad, ActualWidth + 2 * pad, ActualHeight + 2 * pad);
        }

        /// <summary>
        /// The tiles' width, in pixels; 0 makes tiles as wide as the grid, for a one-column list. The default is 200.
        /// </summary>
        public double TileWidth
        {
            get => tileWidth;
            set
            {
                tileWidth = value;
                UpdateClip();
                InvalidateMeasure();
            }
        }

        double Width0 => TileWidth > 0 ? TileWidth : Math.Max(1, ActualWidth);
        /// <summary>
        /// The tiles' height, in pixels. The default is 200.
        /// </summary>
        public double TileHeight
        {
            get => tileHeight;
            set
            {
                tileHeight = value;
                UpdateClip();
                InvalidateMeasure();
            }
        }
        /// <summary>
        /// The space between tiles, in pixels. The default is 16.
        /// </summary>
        public double Spacing
        {
            get => spacing;
            set
            {
                spacing = value;
                InvalidateMeasure();
            }
        }

        /// <summary>
        /// The number of rows when scrolling sideways, or columns when scrolling down. The default is 1.
        /// </summary>
        public int Lines
        {
            get => lineTotal;
            set
            {
                lineTotal = value;
                InvalidateMeasure();
            }
        }

        /// <summary>
        /// The way the grid scrolls. The default is <see cref="ScrollDirection.Horizontal"/>.
        /// </summary>
        public ScrollDirection Direction
        {
            get => direction;
            set
            {
                direction = value;
                InvalidateMeasure();
            }
        }

        /// <summary>
        /// How many lines of tiles to keep visible past the selection when scrolling. The default is 1.
        /// </summary>
        public int LeadTiles { get; set; }

        /// <summary>
        /// Whether the selection shows, dimmed, while the grid doesn't have focus; on by default.
        /// </summary>
        public bool ShowsSelectionUnfocused { get; set; }

        /// <summary>
        /// Whether the grid has focus.
        /// </summary>
        public bool HasFocus => focused;

        bool ShowsSelection => focused || ShowsSelectionUnfocused;

        /// <summary>
        /// The template that makes the tiles and shows the selection on them. Set it before <see cref="Items"/>.
        /// </summary>
        public ITileTemplate TileTemplate
        {
            get => tileTemplate;
            set
            {
                tileTemplate = value;
                // The default PadOutside follows the template's growth: the growth seen with the last one is forgotten.
                grownReach = 0;
                UpdateClip();
            }
        }

        /// <summary>
        /// What an item's tile shows, as text. When it's set, new items whose tiles would look the same as ones on
        /// screen keep those tiles, so a refresh makes only the tiles that changed, and the selection stays on its item.
        /// </summary>
        public Func<object, string> TileKey { get; set; }

        /// <summary>
        /// The text the grid shows, wrapped, while it has no items: 24 pixels, in <see cref="Palette.Text"/> at 70%
        /// opacity.
        /// </summary>
        public string EmptyText
        {
            get => emptyText.Text;
            set => emptyText.Text = value;
        }

        /// <summary>
        /// Raised when another item is selected.
        /// </summary>
        public event EventHandler SelectionChanged;
        /// <summary>
        /// Raised when A is pressed on the selected item.
        /// </summary>
        public event EventHandler<ItemEventArgs> ItemInvoked;
        /// <summary>
        /// Raised when a button other than A or the D-pad is pressed on the grid, with the selected item. Set
        /// <see cref="ItemEventArgs.Handled"/> when the button was taken.
        /// </summary>
        public event EventHandler<ItemEventArgs> ItemButton;
        /// <summary>
        /// Raised when the mouse's right button is pressed on a tile, with its item, which is selected first: for
        /// opening the item's menu or details. Set <see cref="ItemEventArgs.Handled"/> when it was taken; otherwise,
        /// and anywhere but on a tile, the right button is B. <see cref="ItemEventArgs.Button"/> is B.
        /// </summary>
        public event EventHandler<ItemEventArgs> ItemMenu;
        /// <summary>
        /// Raised when the D-pad or the stick moves the selection past an edge, for moving to another control. Set
        /// <see cref="EdgeEventArgs.Handled"/> when the move was taken.
        /// </summary>
        public event EventHandler<EdgeEventArgs> EdgeReached;

        /// <summary>
        /// The items the grid shows, a tile each; never <c>null</c> (setting <c>null</c> shows none). Setting it selects
        /// the first item and scrolls to the start, unless <see cref="TileKey"/> finds the selected item among the new
        /// ones, which stays selected where it was. Replace the list to show changes; the grid doesn't watch it.
        /// </summary>
        public IList<object> Items
        {
            get => items;
            set
            {
                if (tilesTemplate != TileTemplate)
                    keys = null;
                string selectedKey = TileKey != null && SelectedItem != null ? KeyAt(selectedIndex) : null;
                KeepTiles();
                parked.Clear();
                items = value ?? new List<object>();
                keys = null;
                emptyText.IsVisible = items.Count == 0;
                selectedIndex = -1;
                StopScroll();
                int select = selectedKey != null ? IndexOfKey(selectedKey) : -1;
                if (select < 0)
                {
                    select = 0;
                    offset = 0;
                }
                else
                {
                    // Where it was, as far as the new items' length allows.
                    bool horizontal = Direction == ScrollDirection.Horizontal;
                    double view = horizontal ? ActualWidth : ActualHeight;
                    offset = Math.Max(0, Math.Min(offset, Math.Max(0, LineCount * Step - Spacing - view)));
                }
                scrollMs = 0;
                scroll.X = Direction == ScrollDirection.Horizontal ? -offset : 0;
                scroll.Y = Direction == ScrollDirection.Horizontal ? 0 : -offset;
                if (items.Count > 0)
                    Select(select, false);
                Realize();
                DropReusable();
            }
        }

        string KeyAt(int index)
        {
            if (keys == null || keys.Length != items.Count)
                keys = new string[items.Count];
            return keys[index] ??= TileKey(items[index]);
        }

        int IndexOfKey(string key)
        {
            for (int i = 0; i < items.Count; i++)
                if (KeyAt(i) == key)
                    return i;
            return -1;
        }

        // Keeps the tiles on screen, by the keys of the items they show, for new items that look the same; or drops
        // them all.
        void KeepTiles()
        {
            if (TileKey == null || tilesTemplate != TileTemplate)
            {
                DropTiles();
                return;
            }
            reusable = new Dictionary<string, Control>();
            foreach (KeyValuePair<int, Control> tile in realized)
            {
                string key = tile.Key < items.Count ? KeyAt(tile.Key) : null;
                if (key != null && !reusable.ContainsKey(key))
                    reusable.Add(key, tile.Value);
                else
                    Park(tile.Value);
            }
            realized.Clear();
        }

        void DropReusable()
        {
            if (reusable == null)
                return;
            foreach (Control tile in reusable.Values)
                Park(tile);
            reusable = null;
        }

        void DropTiles()
        {
            FinishRearrange();
            foreach (Control tile in realized.Values)
                Remove(tile);
            realized.Clear();
            foreach (LinkedList<(Control Tile, object Item, int Index)> list in spares.Values)
                foreach ((Control tile, object _, int _) in list)
                    Remove(tile);
            spares.Clear();
            parked.Clear();
            spareCount = 0;
        }

        void Remove(Control tile)
        {
            surface.Children.Remove(tile);
            kinds.Remove(tile);
        }

        // Hides a tile out of view for another item to use, or drops it; item is the one it showed, at index, if it's
        // one of these items.
        void Park(Control tile, object item = null, int index = -1)
        {
            if (spareCount >= MaxSpares || tilesTemplate != TileTemplate || !kinds.TryGetValue(tile, out object kind))
            {
                Remove(tile);
                return;
            }
            tile.IsVisible = false;
            if (!spares.TryGetValue(kind, out LinkedList<(Control Tile, object Item, int Index)> list))
                spares.Add(kind, list = new LinkedList<(Control Tile, object Item, int Index)>());
            var node = list.AddLast((tile, item, item != null ? index : -1));
            if (item != null)
                parked[item] = node;
            spareCount++;
        }

        // A hidden tile of the item's kind showing it: the one that showed it last, as it is, or the one showing the
        // item farthest from it, made to show it, if that's KeepDistance away; null when there's none.
        Control Unpark(object item, int index)
        {
            if (spareCount == 0 || tilesTemplate != TileTemplate || TileTemplate is not IReusableTileTemplate reusing)
                return null;
            object kind = reusing.Kind(item);
            if (kind == null || !spares.TryGetValue(kind, out LinkedList<(Control Tile, object Item, int Index)> list) || list.Count == 0)
                return null;
            bool same = parked.TryGetValue(item, out var node) && node.List == list;
            if (!same)
            {
                int farthest = -1;
                for (var n = list.First; n != null; n = n.Next)
                {
                    int distance = n.Value.Index < 0 ? int.MaxValue : Math.Abs(n.Value.Index - index);
                    if (distance > farthest)
                    {
                        farthest = distance;
                        node = n;
                    }
                }
                if (farthest < KeepDistance && spareCount < MaxSpares)
                    return null;
            }
            list.Remove(node);
            if (node.Value.Item != null && parked.TryGetValue(node.Value.Item, out var mine) && mine == node)
                parked.Remove(node.Value.Item);
            spareCount--;
            Control tile = node.Value.Tile;
            if (same)
                TilesKept++;
            else
            {
                reusing.Reuse(tile, item);
                TilesReused++;
            }
            tile.IsVisible = true;
            return tile;
        }

        // Makes a tile for an item, on the surface.
        Control Make(object item)
        {
            Control tile = TileTemplate.Create(item);
            TilesMade++;
            tilesTemplate = TileTemplate;
            surface.Children.Add(tile);
            if (TileTemplate is IReusableTileTemplate reusing && reusing.Kind(item) is object kind)
                kinds[tile] = kind;
            return tile;
        }

        // While the user is idle, makes the tiles AheadLines past the view on either side that are neither on screen
        // nor spares, one a frame, hidden as spares for their items.
        void MakeAheadWhenIdle()
        {
            if (aheadWaiting || AheadLines <= 0 || TileTemplate is not IReusableTileTemplate)
                return;
            aheadWaiting = true;
            UiIdle.Run(() =>
            {
                int next = NextAhead();
                if (next < 0 || spareCount >= MaxSpares - Lines || TileTemplate is not IReusableTileTemplate)
                {
                    aheadWaiting = false;
                    return false;
                }
                int making = Environment.TickCount;
                Control tile = Make(items[next]);
                tile.Width = Width0;
                tile.Height = TileHeight;
                // Laid out now, its text with it, while there's time: a hidden control isn't measured, and would be
                // in the step that shows it.
                tile.Measure(new Size(Width0, TileHeight));
                tile.Arrange(new Rect(0, 0, Width0, TileHeight));
                Park(tile, items[next], next);
                TilesMadeAhead++;
                TileMakingMs += Environment.TickCount - making;
                return true;
            }, UiIdle.QuietMs);
        }

        // The nearest item to the view, within AheadLines lines of it, with no tile; -1 when there's none.
        int NextAhead()
        {
            if (items.Count == 0 || realized.Count == 0)
                return -1;
            int low = int.MaxValue, high = -1;
            foreach (int index in realized.Keys)
            {
                low = Math.Min(low, index);
                high = Math.Max(high, index);
            }
            int reach = AheadLines * Lines;
            for (int d = 1; d <= reach; d++)
            {
                foreach (int index in new[] { high + d, low - d })
                {
                    if (index < 0 || index >= items.Count || realized.ContainsKey(index))
                        continue;
                    if (!parked.TryGetValue(items[index], out var node) || node.List == null)
                        return index;
                }
            }
            return -1;
        }

        /// <summary>
        /// The index of the selected item, or -1 when there are no items. Setting it selects the item without
        /// animating the scroll; an index past either end selects the first or last item.
        /// </summary>
        public int SelectedIndex
        {
            get => selectedIndex;
            set => Select(value, false);
        }

        /// <summary>
        /// The selected item, or <c>null</c> when there is none.
        /// </summary>
        public object SelectedItem => selectedIndex >= 0 && selectedIndex < items.Count ? items[selectedIndex] : null;

        /// <summary>
        /// Selects an item without animating the scroll, such as when coming back to a page. Does nothing when the item
        /// isn't one of <see cref="Items"/>.
        /// </summary>
        public void SelectItem(object item)
        {
            int index = items.IndexOf(item);
            if (index >= 0)
                Select(index, false);
        }

        /// <summary>
        /// Gets how far an item's line is from the start of the view, along the scroll, in pixels.
        /// </summary>
        /// <param name="index">The item's index.</param>
        public double PlaceOf(int index) => (index / Lines) * Step - offset;

        /// <summary>
        /// Shows other items with one selected, scrolled so its line is <paramref name="place"/> pixels from the start
        /// of the view, as far as the ends allow. All the tiles are made again.
        /// </summary>
        /// <param name="value">The new items.</param>
        /// <param name="select">The index of the item to select.</param>
        /// <param name="place">
        /// How far the selected item's line is to be from the start of the view, in pixels, as <see cref="PlaceOf"/>
        /// gives it.
        /// </param>
        public void ShowItems(IList<object> value, int select, double place)
        {
            FinishRearrange();
            items = value ?? new List<object>();
            keys = null;
            DropTiles();
            emptyText.IsVisible = items.Count == 0;
            selectedIndex = -1;
            StopScroll();
            bool horizontal = Direction == ScrollDirection.Horizontal;
            double view = horizontal ? ActualWidth : ActualHeight;
            double total = LineCount * Step - Spacing;
            select = Math.Max(0, Math.Min(items.Count - 1, select));
            offset = Math.Max(0, Math.Min((select / Lines) * Step - place, Math.Max(0, total - view)));
            scrollMs = 0;
            scroll.X = horizontal ? -offset : 0;
            scroll.Y = horizontal ? 0 : -offset;
            if (items.Count > 0)
                Select(select, false);
            Realize();
        }

        /// <summary>
        /// Shows other items as <see cref="ShowItems(IList{object}, int, double)"/> does, with the tiles of items that
        /// match ones shown before moving from where those were to their places, as if the grid closed up or opened out
        /// around them, over <see cref="Motion.RearrangeMs"/>; the other tiles fade in.
        /// </summary>
        /// <param name="value">The new items.</param>
        /// <param name="select">The index of the item to select.</param>
        /// <param name="place">
        /// How far the selected item's line is to be from the start of the view, in pixels, as <see cref="PlaceOf"/>
        /// gives it.
        /// </param>
        /// <param name="match">
        /// Gives an item's match: an old and a new item match when it gives them equal values that aren't
        /// <c>null</c>.
        /// </param>
        public void ShowItems(IList<object> value, int select, double place, Func<object, object> match)
        {
            bool horizontal = Direction == ScrollDirection.Horizontal;
            // Where each matching item was on screen.
            var was = new Dictionary<object, Point>();
            double now = ScrollNow();
            for (int index = 0; index < items.Count; index++)
            {
                object key = match(items[index]);
                if (key != null && !was.ContainsKey(key))
                {
                    Point at = PositionOf(index);
                    was[key] = horizontal ? new Point(at.X - now, at.Y) : new Point(at.X, at.Y - now);
                }
            }
            ShowItems(value, select, place);
            if (Motion.RearrangeMs <= 0)
                return;
            double view = horizontal ? ActualWidth : ActualHeight;
            double reach = view + Step;
            foreach (KeyValuePair<int, Control> pair in realized)
            {
                Point to = PositionOf(pair.Key);
                object key = match(items[pair.Key]);
                var move = new Rearranging { Tile = pair.Value, To = to, Opacity = pair.Value.Opacity };
                if (key != null && was.TryGetValue(key, out Point screen))
                {
                    // From where it was, brought to within a screen of its place: one far off comes in from the edge.
                    double dx = screen.X + (horizontal ? offset : 0) - to.X;
                    double dy = screen.Y + (horizontal ? 0 : offset) - to.Y;
                    move.From = new Point(to.X + Math.Max(-reach, Math.Min(reach, dx)), to.Y + Math.Max(-reach, Math.Min(reach, dy)));
                }
                else
                {
                    move.From = to;
                    move.Fades = true;
                    pair.Value.Opacity = 0;
                }
                rearranging.Add(move);
            }
            if (rearranging.Count == 0)
                return;
            rearrangeStart = XboxApp.AnimationNow;
            rearrangeEase = Motion.EaseOut();
            XboxApp.Frame += Rearrange;
            Rearrange();
        }

        sealed class Rearranging
        {
            public Control Tile;
            public Point From, To;
            public double Opacity;
            public bool Fades;
        }

        readonly List<Rearranging> rearranging = new List<Rearranging>();
        double rearrangeStart;
        Easing rearrangeEase;

        void Rearrange()
        {
            double t = Math.Min(1, (XboxApp.AnimationNow - rearrangeStart) / Motion.RearrangeMs);
            if (t >= 1)
            {
                FinishRearrange();
                return;
            }
            UiIdle.Input();
            double e = rearrangeEase.Ease(t);
            foreach (Rearranging move in rearranging)
            {
                Canvas.SetLeft(move.Tile, Math.Round(move.From.X + (move.To.X - move.From.X) * e));
                Canvas.SetTop(move.Tile, Math.Round(move.From.Y + (move.To.Y - move.From.Y) * e));
                if (move.Fades)
                    move.Tile.Opacity = move.Opacity * e;
            }
        }

        // Every tile at its place, at once: the rearranging's over, or the grid's moving on.
        void FinishRearrange()
        {
            if (rearranging.Count == 0)
                return;
            XboxApp.Frame -= Rearrange;
            foreach (Rearranging move in rearranging)
            {
                Canvas.SetLeft(move.Tile, move.To.X);
                Canvas.SetTop(move.Tile, move.To.Y);
                if (move.Fades)
                    move.Tile.Opacity = move.Opacity;
            }
            rearranging.Clear();
        }

        double Step => Direction == ScrollDirection.Horizontal ? StepX : StepY;
        double StepX => Width0 + Spacing;
        double StepY => TileHeight + Spacing;
        int LineCount => (items.Count + Lines - 1) / Lines;

        Point PositionOf(int index)
        {
            int line = index / Lines;
            int within = index % Lines;
            return Direction == ScrollDirection.Horizontal
                ? new Point(line * StepX, within * StepY)
                : new Point(within * StepX, line * StepY);
        }

        void Select(int index, bool animate, bool scrollToIt = true)
        {
            if (items.Count == 0)
                return;
            index = Math.Max(0, Math.Min(items.Count - 1, index));
            int previous = selectedIndex;
            selectedIndex = index;
            if (scrollToIt)
                ScrollTo(index, animate);
            if (previous >= 0 && realized.TryGetValue(previous, out Control tile))
            {
                TileTemplate.SetSelected(tile, false, focused);
                Raise(tile, false);
            }
            if (realized.TryGetValue(index, out tile))
            {
                TileTemplate.SetSelected(tile, ShowsSelection, focused);
                Raise(tile, true);
            }
            if (previous != index)
                SelectionChanged?.Invoke(this, EventArgs.Empty);
        }

        void RefreshSelection()
        {
            if (selectedIndex >= 0 && realized.TryGetValue(selectedIndex, out Control tile))
            {
                TileTemplate.SetSelected(tile, ShowsSelection, focused);
                Raise(tile, true);
            }
        }

        /// <summary>
        /// The selected item's tile, or <c>null</c> while it isn't made (scrolled out of view, or no selection).
        /// </summary>
        public Control SelectedTile => selectedIndex >= 0 && realized.TryGetValue(selectedIndex, out Control tile) ? tile : null;

        // Draws a tile over its neighbours while its template has grown it past half the spacing, into theirs, and in
        // the surface's order otherwise. A ZIndex that changes reorders the surface, and Avalonia then takes every
        // tile's composition visual off the surface and puts it back, the hidden spares' too: a sixth of a scroll
        // step's work on the console (docs/console-runs.md, "Tiles raised only when they reach a neighbour").
        void Raise(Control tile, bool selected)
        {
            int z = 0;
            if (!selected)
                z = 0;
            else if (tile.RenderTransform is not ScaleTransform grow)
                z = 1;
            else if (grow.ScaleX > 1 || grow.ScaleY > 1)
            {
                Size size = new Size(Width0, TileHeight);
                Point origin = tile.RenderTransformOrigin.ToPixels(size);
                double room = Spacing / 2;
                double x = Math.Max(0, grow.ScaleX - 1), y = Math.Max(0, grow.ScaleY - 1);
                if (origin.X * x > room || (size.Width - origin.X) * x > room
                    || origin.Y * y > room || (size.Height - origin.Y) * y > room)
                    z = 1;
                // The default PadOutside makes room for the most a selected tile has grown.
                double reach = Reach(size, origin, x, y);
                if (reach > grownReach)
                {
                    grownReach = reach;
                    if (double.IsNaN(padOutside) && tileTemplate is not TileTemplateBase)
                        UpdateClip();
                }
            }
            if (tile.ZIndex != z)
                tile.ZIndex = z;
        }

        void StopScroll()
        {
            scrolling.Cancel();
            scrolling = new System.Threading.CancellationTokenSource();
        }

        // Keeps LeadTiles tiles visible past the selection where there are any.
        void ScrollTo(int index, bool animate)
        {
            bool horizontal = Direction == ScrollDirection.Horizontal;
            double step = horizontal ? StepX : StepY;
            double size = horizontal ? Width0 : TileHeight;
            double view = horizontal ? ActualWidth : ActualHeight;
            if (view <= 0)
                return;
            double position = (index / Lines) * step;
            double total = LineCount * step - Spacing;
            double lead = LeadTiles * step;
            double target = offset;
            if (position - lead < target)
                target = position - lead;
            else if (position + size + lead > target + view)
                target = position + size + lead - view;
            target = Math.Max(0, Math.Min(target, Math.Max(0, total - view)));
            // Whole pixels, here and through the scroll (WholePixels): text moved by a fraction of a pixel is laid
            // out again by Skia, glyph by glyph, every frame; moved by whole pixels its runs are drawn as they were.
            target = Math.Round(target);
            if (target == offset)
            {
                Realize();
                return;
            }
            ScrollToOffset(target, animate);
        }

        // Scrolls to the offset, from where the scroll is now, over Motion.ScrollMs or at once.
        void ScrollToOffset(double target, bool animate)
        {
            bool horizontal = Direction == ScrollDirection.Horizontal;
            // Where the scroll is now, mid-animation or not: where its easing puts it by the clock, not the transform's
            // value, which only moves when the animation ticks. While the UI thread is busy making tiles the ticks
            // wait, and a scroll begun from the transform started from where the last one began, so the grid fell
            // behind a selection moved by a held D-pad.
            FinishRearrange();
            double from = ScrollNow();
            offset = target;
            Realize(Math.Min(from, target), Math.Max(from, target), false);
            StopScroll();
            AvaloniaProperty property = horizontal ? TranslateTransform.XProperty : TranslateTransform.YProperty;
            // The end value first: an animation's value goes away when it ends or is cancelled.
            scroll.SetValue(property, -target);
            if (!animate)
            {
                scrollMs = 0;
                return;
            }
            scrollFrom = from;
            scrollStart = XboxApp.AnimationNow;
            scrollMs = Motion.ScrollMs;
            Scrolls++;
            var step1 = new Animation
            {
                Duration = TimeSpan.FromMilliseconds(Motion.ScrollMs),
                Easing = new WholePixels(Motion.EaseOut(), -from, from - target),
                Children =
                {
                    new KeyFrame { Cue = new Cue(0), Setters = { new Setter(property, -from) } },
                    new KeyFrame { Cue = new Cue(1), Setters = { new Setter(property, -target) } },
                },
            };
            CacheTilesWhileMoving();
            _ = step1.RunAsync(surface, scrolling.Token);
        }

        // An easing that puts a value going from start by change on whole pixels: the scroll's offset, so that what's
        // on the tiles moves by whole pixels. Skia lays a text run's glyphs out again for each fraction of a pixel it's
        // moved by, and on the console that was a tenth of the render thread while a shelf scrolled
        // (docs/console-runs.md, "Scrolling by whole pixels").
        sealed class WholePixels : Easing
        {
            readonly IEasing inner;
            readonly double start, change;

            public WholePixels(IEasing inner, double start, double change)
            {
                this.inner = inner;
                this.start = start;
                this.change = change;
            }

            public override double Ease(double progress)
            {
                double eased = inner.Ease(progress);
                if (Math.Abs(change) < 1 || progress >= 1)
                    return eased;
                return (Math.Round(start + change * eased) - start) / change;
            }
        }

        // How far the grid is scrolled by now: offset once the scroll under way is done.
        double ScrollNow()
        {
            double elapsed = XboxApp.AnimationNow - scrollStart;
            if (scrollMs <= 0 || elapsed >= scrollMs)
                return offset;
            return scrollFrom + (offset - scrollFrom) * Motion.EaseOut().Ease(Math.Max(0, elapsed) / scrollMs);
        }

        // While the grid scrolls, each tile, and the surface they're on, can be kept drawn as a bitmap, which the
        // scroll only moves; once the grid is still they're drawn as they are again.
        const int SettleMs = 400;

        bool tilesCached;
        bool settleWaiting;
        int lastScroll;

        void CacheTilesWhileMoving()
        {
            if (!Motion.CacheWhileScrolling)
                return;
            lastScroll = Environment.TickCount;
            if (!tilesCached)
                SetTilesCached(true);
            if (!settleWaiting)
            {
                settleWaiting = true;
                UiIdle.Run(() =>
                {
                    if (Environment.TickCount - lastScroll < SettleMs)
                        return true;
                    settleWaiting = false;
                    SetTilesCached(false);
                    return false;
                }, 0);
            }
        }

        /// <summary>
        /// A line describing the tiles made ahead of the view: whether it's waiting to make more, the spare tiles, the
        /// next item to make, and the tiles on screen. For debugging.
        /// </summary>
        public string AheadState => $"waiting {aheadWaiting}, spares {spareCount}, lines {Lines}, next {NextAhead()}, realized {realized.Count}, reusable {TileTemplate is IReusableTileTemplate}";

        /// <summary>
        /// The number of tiles on screen kept as bitmaps (<see cref="Motion.CacheWhileScrolling"/>), for debugging.
        /// </summary>
        public int CachedTiles
        {
            get
            {
                int count = 0;
                foreach (Control tile in realized.Values)
                    if (tile.CacheMode != null)
                        count++;
                return count;
            }
        }

        /// <summary>
        /// The number of tiles on screen and in the line around it, for debugging.
        /// </summary>
        public int RealizedTiles => realized.Count;
        /// <summary>
        /// Whether the surface the tiles are on is kept as a bitmap (<see cref="Motion.CacheWhileScrolling"/>), for
        /// debugging.
        /// </summary>
        public bool SurfaceCached => surface.CacheMode != null;
        /// <summary>
        /// The surface's translation now, in pixels: minus how far the grid is scrolled. For debugging.
        /// </summary>
        public Point ScrolledTo => new Point(scroll.X, scroll.Y);

        void SetTilesCached(bool cached)
        {
            tilesCached = cached;
            surface.CacheMode = cached ? new BitmapCache() : null;
            foreach (Control tile in realized.Values)
                tile.CacheMode = cached ? new BitmapCache() : null;
        }

        void Realize() => Realize(offset, offset, true);

        // Makes the tiles between the two scroll offsets and a line around them, and drops the rest. A scroll makes
        // only the tiles it shows: the lines around them wait until the user stops, or are made when the next move
        // shows them.
        void Realize(double fromOffset, double toOffset, bool withMargin)
        {
            if (TileTemplate == null || items.Count == 0)
                return;
            bool horizontal = Direction == ScrollDirection.Horizontal;
            double step = horizontal ? StepX : StepY;
            double view = horizontal ? ActualWidth : ActualHeight;
            if (view <= 0)
                view = horizontal ? 1280 : 720;
            int firstLine = Math.Max(0, (int)Math.Floor((fromOffset - step) / step));
            int lastLine = Math.Min(LineCount - 1, (int)Math.Ceiling((toOffset + view + step) / step));
            int first = firstLine * Lines;
            int last = Math.Min(items.Count - 1, (lastLine + 1) * Lines - 1);
            int makeFirst = first;
            int makeLast = last;
            if (!withMargin)
            {
                makeFirst = Math.Max(0, (int)Math.Floor(fromOffset / step)) * Lines;
                makeLast = Math.Min(items.Count - 1, ((int)Math.Floor((toOffset + view) / step) + 1) * Lines - 1);
                if ((makeFirst > first || makeLast < last) && !marginWaiting)
                {
                    marginWaiting = true;
                    UiIdle.Run(() =>
                    {
                        marginWaiting = false;
                        Realize();
                        return false;
                    }, UiIdle.QuietMs);
                }
            }

            var drop = new List<int>();
            foreach (int index in realized.Keys)
                if (index < first || index > last)
                    drop.Add(index);
            foreach (int index in drop)
            {
                Control old = realized[index];
                realized.Remove(index);
                if (index == selectedIndex)
                    TileTemplate.SetSelected(old, false, focused);
                Park(old, index < items.Count ? items[index] : null, index);
            }
            for (int index = makeFirst; index <= makeLast; index++)
            {
                if (realized.ContainsKey(index))
                    continue;
                string key = reusable != null ? KeyAt(index) : null;
                if (key == null || !reusable.Remove(key, out Control tile))
                {
                    int making = Environment.TickCount;
                    tile = Unpark(items[index], index);
                    if (tile == null)
                        tile = Make(items[index]);
                    TileMakingMs += Environment.TickCount - making;
                }
                tile.Width = Width0;
                tile.Height = TileHeight;
                tile.CacheMode = tilesCached ? new BitmapCache() : null;
                Point at = PositionOf(index);
                Canvas.SetLeft(tile, at.X);
                Canvas.SetTop(tile, at.Y);
                TileTemplate.SetSelected(tile, index == selectedIndex && ShowsSelection && !quick, focused);
                Raise(tile, index == selectedIndex && !quick);
                realized.Add(index, tile);
            }
            MakeAheadWhenIdle();
        }

        void OnButtonDown(object sender, GamePadButtonEventArgs e)
        {
            // The first press moves a line, and so does the first repeat (375 ms on); later ones as far as the glide
            // has gone since, which may be none.
            int lines = 1;
            int along = Along(e.Button);
            if (quick && (!e.IsRepeat || along == 0 || along != quickDirection))
                EndQuick();
            if (!e.IsRepeat)
            {
                dpadGlide.Start();
                dpadRepeating = false;
            }
            else if (!dpadRepeating)
            {
                dpadRepeating = true;
                dpadGlide.Restart();
            }
            else
            {
                if (Quick(along, 1, dpadGlide))
                {
                    e.Handled = true;
                    return;
                }
                lines = dpadGlide.Lines(1);
                if (lines == 0)
                {
                    e.Handled = true;
                    return;
                }
            }
            moveHeld = e.IsRepeat;
            dpadGlide.Moved += lines;
            e.Handled = e.Button switch
            {
                GamePadButton.DPadLeft => Move(-1, 0, lines),
                GamePadButton.DPadRight => Move(1, 0, lines),
                GamePadButton.DPadUp => Move(0, -1, lines),
                GamePadButton.DPadDown => Move(0, 1, lines),
                _ => Press(e.Button),
            };
        }

        /// <summary>
        /// Does what a press of a button does: the D-pad moves the selection, A raises <see cref="ItemInvoked"/>, and
        /// other buttons raise <see cref="ItemButton"/>.
        /// </summary>
        /// <param name="button">The button.</param>
        /// <returns><c>false</c> when nothing took the press.</returns>
        public bool Press(GamePadButton button)
        {
            switch (button)
            {
                case GamePadButton.DPadLeft: return Move(-1, 0);
                case GamePadButton.DPadRight: return Move(1, 0);
                case GamePadButton.DPadUp: return Move(0, -1);
                case GamePadButton.DPadDown: return Move(0, 1);
                case GamePadButton.A:
                    if (SelectedItem != null && ItemInvoked != null)
                    {
                        ItemInvoked(this, new ItemEventArgs(SelectedItem, button));
                        return true;
                    }
                    return false;
                default:
                    if (ItemButton != null)
                    {
                        var args = new ItemEventArgs(SelectedItem, button);
                        ItemButton(this, args);
                        return args.Handled;
                    }
                    return false;
            }
        }

        // One move per push; held, another after 375 ms, as a held D-pad, then as fast as TilesPerSecond has it for a
        // stick pushed that far past StickFrom: speeding up, as far as the push.
        void OnThumbStickMoved(object sender, GamePadThumbStickMovedEventArgs e)
        {
            if (e.Side != GamePadSide.Left)
                return;
            int direction = 0;
            if (Math.Abs(e.XPosition) >= Math.Abs(e.YPosition))
            {
                if (e.XPosition > StickThreshold) direction = 2;
                else if (e.XPosition < -StickThreshold) direction = 1;
            }
            else
            {
                if (e.YPosition > StickThreshold) direction = 3;
                else if (e.YPosition < -StickThreshold) direction = 4;
            }
            double magnitude = Math.Max(Math.Abs(e.XPosition), Math.Abs(e.YPosition));
            if (direction == 0)
            {
                // Let go only once it's back under StickFrom: a tap that wavers about the threshold is one push.
                if (magnitude < StickFrom)
                    stickDirection = 0;
                return;
            }
            int lines = 1;
            if (direction == stickDirection)
            {
                // Held: nothing more until the D-pad's first repeat would come, then a line, then the glide.
                int held = Environment.TickCount - stickPushed;
                if (held < StickFirstRepeatMs)
                {
                    e.Handled = true;
                    return;
                }
                if (!stickRepeating)
                {
                    stickRepeating = true;
                    stickGlide.Restart();
                }
                else
                {
                    double push = (magnitude - StickFrom) / (1 - StickFrom);
                    if (Quick(Along(direction), push, stickGlide))
                    {
                        e.Handled = true;
                        return;
                    }
                    lines = stickGlide.Lines(push);
                    if (lines == 0)
                    {
                        e.Handled = true;
                        return;
                    }
                }
            }
            else
            {
                EndQuick();
                stickGlide.Start();
                stickPushed = Environment.TickCount;
                stickRepeating = false;
            }
            moveHeld = direction == stickDirection;
            stickGlide.Moved += lines;
            stickDirection = direction;
            switch (direction)
            {
                case 1: e.Handled = Move(-1, 0, lines); break;
                case 2: e.Handled = Move(1, 0, lines); break;
                case 3: e.Handled = Move(0, -1, lines); break;
                case 4: e.Handled = Move(0, 1, lines); break;
            }
        }

        // When the last move was, in any grid, and the time before it.
        static int lastMove;
        static int sincePreviousMove = int.MaxValue;
        // Whether the move being made is a held input's repeat.
        bool moveHeld;

        /// <summary>
        /// Moves the selection a tile left, right, up or down, as the D-pad does; along the scroll a step is a whole
        /// line of tiles. Past an edge it raises <see cref="EdgeReached"/>.
        /// </summary>
        /// <param name="dx">-1 for left, 1 for right, 0 for neither.</param>
        /// <param name="dy">-1 for up, 1 for down, 0 for neither.</param>
        /// <returns><c>false</c> at an edge that no handler of <see cref="EdgeReached"/> took.</returns>
        public bool Move(int dx, int dy) => Move(dx, dy, 1);

        /// <summary>
        /// Moves the selection as <see cref="Move(int, int)"/> does, by <paramref name="lines"/> lines along the
        /// scroll, as a held input does. A move of many lines stops at the last line; only a move from the last line
        /// raises <see cref="EdgeReached"/>.
        /// </summary>
        /// <param name="dx">-1 for left, 1 for right, 0 for neither.</param>
        /// <param name="dy">-1 for up, 1 for down, 0 for neither.</param>
        /// <param name="lines">How many lines to move along the scroll; across it, one tile.</param>
        /// <returns><c>false</c> at an edge that no handler of <see cref="EdgeReached"/> took.</returns>
        public bool Move(int dx, int dy, int lines)
        {
            UiIdle.Input();
            int now = Environment.TickCount;
            sincePreviousMove = lastMove == 0 ? int.MaxValue : now - lastMove;
            lastMove = now;
            if (items.Count == 0)
                return RaiseEdge(dx < 0 ? Edge.Left : dx > 0 ? Edge.Right : dy < 0 ? Edge.Top : Edge.Bottom);
            // Along the scroll direction a step is a whole line of tiles.
            bool horizontal = Direction == ScrollDirection.Horizontal;
            int along = horizontal ? dx : dy;
            int across = horizontal ? dy : dx;
            int line = selectedIndex / Lines;
            int within = selectedIndex % Lines;
            if (along != 0)
            {
                if (line + along < 0 || line + along >= LineCount)
                    return RaiseEdge(horizontal ? (along < 0 ? Edge.Left : Edge.Right) : (along < 0 ? Edge.Top : Edge.Bottom));
                int to = Math.Max(0, Math.Min(LineCount - 1, line + along * Math.Max(1, lines)));
                Select(Math.Min(to * Lines + within, items.Count - 1), true);
                return true;
            }
            int next = within + across;
            if (next < 0 || next >= Lines || line * Lines + next >= items.Count)
                return RaiseEdge(horizontal ? (across < 0 ? Edge.Top : Edge.Bottom) : (across < 0 ? Edge.Left : Edge.Right));
            Select(line * Lines + next, true);
            return true;
        }

        bool RaiseEdge(Edge edge)
        {
            if (EdgeReached == null)
                return false;
            var args = new EdgeEventArgs(edge, sincePreviousMove, moveHeld);
            EdgeReached(this, args);
            return args.Handled;
        }
    }
}
