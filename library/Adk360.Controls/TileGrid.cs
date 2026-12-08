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
    // Silverlight's ExponentialEase: EaseIn is (e^(kt) - 1) / (e^k - 1), EaseOut its mirror. Avalonia's own
    // ExponentialEaseOut is 1 - 2^(-10t), a different curve.
    public sealed class ExponentialEaseOut : Easing
    {
        readonly double k, scale;
        public ExponentialEaseOut(double exponent = 5)
        {
            k = exponent;
            scale = Math.Exp(k) - 1;
        }

        public override double Ease(double progress) => 1 - (Math.Exp(k * (1 - progress)) - 1) / scale;
    }

    // How the dashboard moves (Silverdash's Motion): the grid's part of it.
    public static class Motion
    {
        // A grid's scroll to keep the selection in view.
        public static int ScrollMs = 150;

        // A grid's tiles going to their places when it shows other items (TileGrid.ShowItems with a match).
        public static int RearrangeMs = 350;

        // A hub section sliding in, and how far it slides.
        public static int SectionMs = 160;
        public static double SectionDistance = 40;

        // Whether the section fades in as it slides, and how long: drawn as one cached picture while it fades.
        public static bool SectionFade = true;
        public static int SectionFadeMs = 300;

        // A hub section's wallpaper fading into the next one's: 0 swaps at once.
        public static int WallpaperFadeMs = 300;

        // Whether a grid keeps its tiles, and the surface they're on, as bitmaps while it scrolls (Silverdash's
        // tilesCached and CacheGrids, on there).
        // Off: on the console's GPU it draws slower (48 ms a frame scrolling Silverdash's games shelf against 33
        // without) and torn, tiles showing strips of others (docs/console-runs.md, "Tiles kept as bitmaps on the GPU").
        public static bool CacheWhileScrolling = false;

        // The easing for things coming to rest: quick at first, then settling.
        public static Easing EaseOut() => new ExponentialEaseOut(5);
    }

    // Work for the UI thread that gives way to the user (Silverdash's UiIdle): it runs between frames, a few
    // milliseconds a frame, once the controller has been left alone a while. UI thread only.
    public static class UiIdle
    {
        public const int QuietMs = 250;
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

        public static void Input() => lastInput = Environment.TickCount;

        public static int SinceInput => Environment.TickCount - lastInput;

        public static bool HasTime => Environment.TickCount - frameStart < FrameBudgetMs;

        public static void WaitWhileMoving(int quietMs)
        {
            int since;
            while ((since = SinceInput) < quietMs)
                System.Threading.Thread.Sleep(Math.Max(20, quietMs - since));
        }

        public static void Post(Action action) => Run(() =>
        {
            action();
            return false;
        }, QuietMs);

        // Calls the step once the user has been quiet for the time, and again a frame later for as long as it returns
        // true.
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

    // Makes the visuals for a TileGrid's items.
    public interface ITileTemplate
    {
        Control Create(object item);

        // Shows or hides the selection on a tile made by Create.
        void SetSelected(Control tile, bool selected, bool focused);
    }

    // A template whose tiles can show another item: a tile scrolled out of view is kept, hidden, and shown again for
    // an item scrolled to, in place of a new one. Making a tile is most of a scroll's work on the UI thread: its
    // controls join the tree, get their styles and their compositor visuals, and leave again.
    public interface IReusableTileTemplate : ITileTemplate
    {
        // Tiles of the same kind (Equals) can show each other's items; null for an item whose tile is never reused.
        object Kind(object item);

        // Makes a tile of the item's kind show the item; called only with tiles this template made.
        void Reuse(Control tile, object item);
    }

    public enum ScrollDirection
    {
        // Rows of tiles that scroll sideways, like a cover view.
        Horizontal,
        // Columns of tiles that scroll down, like a list.
        Vertical,
    }

    public enum Edge { Left, Right, Top, Bottom }

    public class EdgeEventArgs : EventArgs
    {
        public EdgeEventArgs(Edge edge, int sincePreviousMove, bool held = false)
        {
            Edge = edge;
            SincePreviousMove = sincePreviousMove;
            Held = held;
        }

        // Reached by a held D-pad or stick moving on, not a new press: a hub stays on its section.
        public bool Held { get; }

        public Edge Edge { get; }

        // Milliseconds since the move before this one, in any grid.
        public int SincePreviousMove { get; }

        public bool Handled { get; set; }
    }

    public class ItemEventArgs : EventArgs
    {
        public ItemEventArgs(object item, GamePadButton button)
        {
            Item = item;
            Button = button;
        }

        public object Item { get; }
        public GamePadButton Button { get; }
        public bool Handled { get; set; }
    }

    // A grid of tiles moved through with the D-pad and the left stick. It takes focus as one control and draws the
    // selection itself, and only makes tiles for the part that's on screen, so large libraries stay fast. A opens the
    // selected item (ItemInvoked); other buttons are offered to the page through ItemButton.
    public class TileGrid : UserControl
    {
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

        // Tiles made by every grid, and the time that took; tiles shown again for another item, which count in it.
        public static int TilesMade;
        public static int TileMakingMs;
        public static int TilesReused;
        // Tiles shown again for the item they showed before, as they were.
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
        // Spares kept for the items they show: a tile for another item takes a spare only when the item it shows is
        // at least this many items away, and is made otherwise, so that a scroll back finds its tiles as they were.
        public static int KeepDistance = 64;
        // Lines of tiles made ahead of the view, on either side, while the user is idle: hidden, as spares for their
        // items, ready for the first steps of a scroll (making a tile is four times showing a spare on the console).
        // 10 rather than 3: Silverdash's first 40-step scroll of games made 32 tiles on the way, not 47, and averaged
        // 37 ms a frame, not 40, with the same memory free afterwards.
        public static int AheadLines = 10;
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

        // The scroll under way: from where, since when (TickCount) and for how long; 0 ms when none.
        double scrollFrom;
        int scrollStart;
        int scrollMs;
        bool focused;
        bool marginWaiting;
        double padOutside;
        int stickDirection;
        int triggerDirection;
        double triggerPosition;
        readonly DispatcherTimer triggerRepeat = new DispatcherTimer();

        // Scrolls begun, for a bench's report.
        public int Scrolls;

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
            emptyText.Foreground = Brushes.White;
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

        // About how many tiles a screen of the grid shows.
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

        // Moves the selection a screen of lines back (-1) or forward (1), staying in its row or column; false when
        // it's at that end already.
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

        // How fast a held D-pad direction or stick moves the selection, in tiles a second (a line of a grid of
        // two rows is two tiles, so it goes half as many lines):
        // - at first, RepeatSpeed times as often as the Silverlight runtime repeated it (1000 / (375 - 345 x how far
        //   it's pushed), 33 a second all the way, as a D-pad held): ShelfSpeed for a shelf of covers, ListSpeed, less,
        //   for a list read item by item, where the one wanted went by too soon;
        // - after GlideRampFromMs held, faster, at the rate TopSpeed is reached GlideRampMs later held all the way, the
        //   same for every grid, so a long list gets going as a shelf does; up to the share of TopSpeed it's pushed:
        //   a stick pushed half way, half of it.
        public static double ShelfSpeed = 0.5, ListSpeed = 0.25, TopSpeed = 40;
        public static int GlideRampFromMs = 1000, GlideRampMs = 1500;
        // A list, which starts slower, speeds up sooner.
        public static int ListRampFromMs = 500;
        const int GlideTickMs = 30;

        // The share of the Silverlight runtime's repeat rate this grid starts at; by default, ShelfSpeed scrolling
        // sideways and ListSpeed scrolling down.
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

            // Lines moved since pressed, and how many it had moved when the selection came to the page's edge (-1:
            // not yet).
            public int Moved, EdgeAt;

            public void Start()
            {
                start = last = Environment.TickCount;
                owed = 0;
                Moved = 0;
                EdgeAt = -1;
            }

            // Counts on from now, keeping when it was first pressed.
            public void Restart()
            {
                last = Environment.TickCount;
                owed = 0;
            }

            // Lines a second, pushed this far, by now.
            public double LinesPerSecond(double push) =>
                grid.TilesPerSecond(push, Environment.TickCount - start) / Math.Max(1, grid.Lines);

            // The whole lines to move by now, pushed this far.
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

        // Quick scroll: a held D-pad or stick, fast enough, with the selection at the edge of the page (AtPageEdge),
        // twice (QuickMovesTimes) the moves it took to get there gone, at least a page of them (three times and two
        // pages in a shelf), and a page still to go, stops the
        // selection hopping a line ahead of the scroll and back. A frame takes its place and stays at that
        // edge (LeadTiles from it), and the tiles glide under it, moved every frame at the held input's speed. Let go
        // (no input for QuickIdleMs) or at the end, the frame slows into the tile ahead, which is the selection.
        public static double QuickLinesPerSecond = 8;
        public static int QuickMovesTimes = 2, QuickShelfMovesTimes = 3, QuickShelfPages = 2;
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
            quickLast = XboxApp.Now;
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
            double now = XboxApp.Now;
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

        // Room around the tiles for a selected tile to grow into.
        public double PadOutside
        {
            get => padOutside;
            set
            {
                padOutside = value;
                UpdateClip();
            }
        }

        void UpdateClip()
        {
            ((RectangleGeometry)viewport.Clip).Rect = new Rect(-padOutside, -padOutside,
                ActualWidth + 2 * padOutside, ActualHeight + 2 * padOutside);
        }

        // Tile width; 0 makes a one-column list as wide as the grid.
        public double TileWidth { get; set; }

        double Width0 => TileWidth > 0 ? TileWidth : Math.Max(1, ActualWidth);
        public double TileHeight { get; set; }
        public double Spacing { get; set; }

        // Rows when scrolling sideways, columns when scrolling down.
        public int Lines { get; set; }

        public ScrollDirection Direction { get; set; }

        // How many tiles to keep visible past the selection when scrolling.
        public int LeadTiles { get; set; }

        // Whether the selection shows, dimmed, while the grid doesn't have focus; on by default.
        public bool ShowsSelectionUnfocused { get; set; }

        public bool HasFocus => focused;

        bool ShowsSelection => focused || ShowsSelectionUnfocused;

        public ITileTemplate TileTemplate { get; set; }

        // What an item's tile shows, as text. When it's set, new items whose tiles would look the same as ones on
        // screen keep those tiles, so a refresh makes only the tiles that changed, and the selection stays on its item.
        public Func<object, string> TileKey { get; set; }

        public string EmptyText
        {
            get => emptyText.Text;
            set => emptyText.Text = value;
        }

        public event EventHandler SelectionChanged;
        public event EventHandler<ItemEventArgs> ItemInvoked;
        // A button other than A or the D-pad, with the selected item.
        public event EventHandler<ItemEventArgs> ItemButton;
        // The D-pad pushed past the edge, for moving to another control.
        public event EventHandler<EdgeEventArgs> EdgeReached;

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

        public int SelectedIndex
        {
            get => selectedIndex;
            set => Select(value, false);
        }

        public object SelectedItem => selectedIndex >= 0 && selectedIndex < items.Count ? items[selectedIndex] : null;

        // Selects an item without animating, such as when coming back to a page.
        public void SelectItem(object item)
        {
            int index = items.IndexOf(item);
            if (index >= 0)
                Select(index, false);
        }

        // How far the item's line is from the start of the view, along the scroll.
        public double PlaceOf(int index) => (index / Lines) * Step - offset;

        // Shows other items with one selected, scrolled so its line is the given distance from the start of the view
        // (PlaceOf) as far as the ends allow.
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

        // As ShowItems, with the tiles of items matching (the same non-null match) ones shown before moving from where
        // those were to their places, as if the grid closed up or opened out around them; the other tiles fade in.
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
            rearrangeStart = XboxApp.Now;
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
            double t = Math.Min(1, (XboxApp.Now - rearrangeStart) / Motion.RearrangeMs);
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

        // The selected tile, while it's on the surface.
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
            scrollStart = Environment.TickCount;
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
            int elapsed = Environment.TickCount - scrollStart;
            if (scrollMs <= 0 || elapsed >= scrollMs)
                return offset;
            return scrollFrom + (offset - scrollFrom) * Motion.EaseOut().Ease(Math.Max(0, elapsed) / (double)scrollMs);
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

        // How the grid is drawn now: tiles kept as bitmaps, the surface, where it's scrolled to.
        // For the debug server: the tiles made ahead's state.
        public string AheadState => $"waiting {aheadWaiting}, spares {spareCount}, lines {Lines}, next {NextAhead()}, realized {realized.Count}, reusable {TileTemplate is IReusableTileTemplate}";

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

        public int RealizedTiles => realized.Count;
        public bool SurfaceCached => surface.CacheMode != null;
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

        // Does what a press of the button does; false when nothing took it.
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

        // Moves the selection by tiles on screen, along the scroll by lines of them (a held move goes further, stopping
        // at the last line before raising the edge); false at an edge nobody took.
        public bool Move(int dx, int dy) => Move(dx, dy, 1);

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
