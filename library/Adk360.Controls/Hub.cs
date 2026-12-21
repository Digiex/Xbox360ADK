// Silverdash360's hub (Silverdash360/src/Silverdash360/Pages/HubPage.xaml and .cs) ported to Avalonia: the part that
// moves. That is the sections' names along the top, one section shown at a time, and LB and RB or a D-pad push past a
// section's edge moving to the next. The new section slides 40 px in from its side in 160 ms, fading in over 300 ms
// (drawn as it is while it fades; as one cached picture only with CacheWhileFading), and each section's wallpaper fades
// into the next one's over 300 ms.
// Also FocusHelper, which the hub gives focus with.
//
// The app fills in the rest: TopRight (Silverdash's profile and clock), Footer (its status line, progress bar and
// legend; a legend following focus, with LB RB for the sections, is there until the app clears it), Logo, the brushes,
// and SectionShown to follow the section. A section is any control with a TileGrid to focus (HubSection). A section is
// built the first time the user stops on it (300 ms quiet, Silverdash's BuildQuietMs), shown meanwhile as an empty
// view, then faded in; Prebuild builds one ahead, out of sight, as Silverdash's PrepareNext does. Given wallpapers, the
// hub shows each section's; given null, the app shows them with ShowWallpaper (Silverdash decodes them in idle time).
//
// Where Silverlight and Avalonia differ:
// - Storyboards are Avalonia Animations, cancelled by the next. An animation's value goes away when it ends, so each
//   property is given its end value first. The wallpaper on top keeps opacity 1 under its fade, so the swap at the
//   fade's end shows nothing new.
// - Input is GamePad.cs's routed events, which bubble from the focused grid up to the hub.
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Adk360.Input;
using Adk360.Platform;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Adk360.Controls
{
    /// <summary>
    /// Gives a control focus once it can take it. A control's <c>Focus()</c> fails while a control isn't
    /// attached or laid out yet, and the controller's input goes to the focused control only, so this tries again each
    /// frame for up to about a second. The latest request wins.
    /// </summary>
    public static class FocusHelper
    {
        const int Frames = 60;
        static Control pending;
        static int framesLeft;
        static DispatcherTimer timer;

        /// <summary>
        /// Gives a control focus now, or as soon as it can take it, in place of any request not yet done. Does nothing
        /// for <c>null</c>.
        /// </summary>
        public static void Focus(Control control)
        {
            if (control == null)
                return;
            pending = control;
            framesLeft = Frames;
            timer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Input, (_, _) => Try());
            if (!Try())
                timer.Start();
        }

        /// <summary>
        /// Drops a request not yet done, so it can't take focus from what has it now (a dialog that just opened).
        /// </summary>
        public static void Cancel()
        {
            pending = null;
            timer?.Stop();
        }

        static bool Try()
        {
            if (pending == null || pending.Focus() || --framesLeft <= 0)
            {
                pending = null;
                timer.Stop();
                return true;
            }
            return false;
        }
    }

    /// <summary>
    /// One of a <see cref="Hub"/>'s sections: its name, and how to build its view. The hub builds it the first time
    /// the user stops on it, or ahead with <see cref="Hub.Prebuild"/>.
    /// </summary>
    public sealed class HubSection
    {
        /// <summary>
        /// The section's id. With wallpapers, it picks the section's wallpaper: "home", "me" and "apps" show the
        /// first, "games" the second, "media" the third and "settings" the fourth; any other id the one at the
        /// section's index.
        /// </summary>
        public string Id;
        /// <summary>
        /// The section's name, shown along the top. Set it before the hub is made.
        /// </summary>
        public string Header;
        /// <summary>
        /// Makes the section's view and sets <see cref="Grid"/>, the control in it that takes focus, and
        /// <see cref="MoreGrids"/> if there are more.
        /// </summary>
        public Func<HubSection, Control> Build;
        /// <summary>
        /// The section's view, set by the hub from <see cref="Build"/>; <c>null</c> until it's built. The view outlives
        /// the hub: a hub made again with the same sections shows it as it was.
        /// </summary>
        public Control View;
        /// <summary>
        /// The grid that takes focus when the section is shown; its left and right edges move the hub to the next
        /// section. Set by <see cref="Build"/>.
        /// </summary>
        public TileGrid Grid;
        /// <summary>
        /// More grids in the section whose left and right edges move the hub too (a section of two rows); set by
        /// <see cref="Build"/> with <see cref="Grid"/>.
        /// </summary>
        public TileGrid[] MoreGrids;
        /// <summary>
        /// Gives the section focus when it's shown, in place of focusing <see cref="Grid"/> (a section that picks one
        /// of its rows); <c>null</c> to focus <see cref="Grid"/>.
        /// </summary>
        public Action Activate;

        /// <summary>
        /// Gets <see cref="Grid"/> and <see cref="MoreGrids"/>, the grids whose edges move the hub.
        /// </summary>
        public IEnumerable<TileGrid> EdgeGrids()
        {
            if (Grid != null)
                yield return Grid;
            if (MoreGrids != null)
                foreach (TileGrid grid in MoreGrids)
                    yield return grid;
        }
    }
}

namespace Adk360.Controls
{

    /// <summary>
    /// The dashboard's hub: the sections' names along the top, one section shown at a time, and LB and RB, or a D-pad
    /// push past a section's left or right edge, moving to the next. The new section slides in from its side and fades
    /// in, and each section's wallpaper fades into the next one's (see <see cref="Motion"/> for the timings).
    /// </summary>
    /// <remarks>
    /// <para>
    /// A section is any control with a <see cref="TileGrid"/> to focus (<see cref="HubSection"/>). It's built the
    /// first time the user stops on it, 300 ms after the last move, and shown meanwhile as an empty view, then faded
    /// in; <see cref="Prebuild"/> builds one ahead, out of sight. A push past an edge moves to the next section only as
    /// a press of its own, at least 400 ms after the move before it, so a held D-pad or stick stops at the end of a
    /// section.
    /// </para>
    /// <para>
    /// The app fills in the rest: <see cref="TopRight"/>, <see cref="Footer"/>, <see cref="Logo"/>, the brushes, and
    /// <see cref="SectionShown"/> to follow the section. The section shown is kept for all hubs, so a hub page made
    /// again comes back to it (<see cref="Reset"/> goes back to the first).
    /// </para>
    /// </remarks>
    public sealed class Hub : UserControl
    {
        // Silverdash's: a section is built this long after the last move, and a push past an edge moves to the next
        // section only as a press of its own this long after the move before it.
        const int BuildQuietMs = 300;
        const int EdgeCooldownMs = 400;

        /// <summary>
        /// Whether a section is kept as a bitmap while it fades in, for all hubs. Off by default: the bitmap ends at the
        /// section's edges, so a selected tile grown past them is cut off.
        /// </summary>
        public static bool CacheWhileFading = false;

        readonly IList<HubSection> sections;
        readonly IList<IImage> wallpapers;
        readonly Image wallpaper = new Image { Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        readonly Image wallpaperFade = new Image { Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Opacity = 0 };
        readonly Rectangle wallpaperShade = new Rectangle { IsVisible = false };
        readonly IBrush defaultBackground = new SolidColorBrush(Color.FromRgb(0x14, 0x18, 0x1E));
        readonly Grid root;
        readonly StackPanel logoPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        Control logo;
        // A section built ahead: laid out, invisible, so its tiles and their pictures are ready when it's first shown.
        readonly ContentControl prepareHost = new ContentControl
        {
            Margin = new Thickness(0, 22, 0, 10),
            // A ContentControl clips to its bounds; a section's selected tile grows past them.
            ClipToBounds = false,
            Opacity = 0,
            IsHitTestVisible = false,
            Focusable = false,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
        };
        // 44 px from the logo when there's one (Logo); otherwise the names start at the sections' left edge.
        readonly StackPanel headersPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom };
        readonly List<TextBlock> headers = new();
        // Each header's unseen bold copy, which sizes its cell.
        readonly List<TextBlock> boldHeaders = new();
        double headerFontSize = 26, headerSpacing = 30;
        readonly ContentControl sectionHost = new ContentControl
        {
            Margin = new Thickness(0, 22, 0, 10),
            // A ContentControl clips to its bounds; a section's selected tile grows past them.
            ClipToBounds = false,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
        };
        // The sections shown so far, kept in the visual tree with only the one shown visible: attaching a section's
        // controls to the tree again, as setting a ContentControl's content does, styled every tile anew and made its
        // composition visuals, and took most of a section change's time (docs/console-runs.md, "Sections kept
        // attached").
        readonly Panel sectionPanel = new Panel();
        Control shownView;
        readonly TranslateTransform sectionSlide = new TranslateTransform();
        // Shown while the section waits to be built; it takes focus so that the bumpers still work.
        readonly Border waitingView = new Border { Focusable = true };
        CancellationTokenSource sliding = new(), fading = new();
        // The section shown, kept for the next hub page: pages are made again on each visit, and the sections outlive
        // them (Silverdash's static current).
        static int current;
        int shownWallpaper = -1;
        bool buildWaiting;

        IBrush headerBrush = Palette.SubText, selectedHeaderBrush = Palette.Text;

        /// <summary>
        /// The app's part of the top bar, on the right of the section names, such as a profile and a clock. Empty at
        /// first.
        /// </summary>
        public Panel TopRight { get; } = new Panel { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        /// <summary>
        /// The app's part of the bottom bar, 34 pixels high, such as a status line and a <see cref="ButtonLegend"/>.
        /// Until the app clears it, it holds a <see cref="ButtonLegend"/> on the right that follows the focus
        /// (<see cref="ButtonLegend.FollowsFocus"/>): what the focused tile's A, B, X and Y do, then "LB RB sections",
        /// the hub's own <c>MoreText</c>. An app with a legend of its own clears this and can set its own
        /// <c>MoreText</c> on the hub, or <c>null</c> for none. Set it on the hub, not on a control above it: the
        /// hub's own hides one set higher up.
        /// </summary>
        public Panel Footer { get; } = new Panel();

        /// <summary>
        /// Raised each time a section is shown, with its index.
        /// </summary>
        public event Action<int> SectionShown;

        /// <summary>
        /// The logo on the left of the section names, 44 pixels before them; <c>null</c>, the default, for none, the names
        /// then starting at the sections' left edge.
        /// </summary>
        public Control Logo
        {
            get => logo;
            set
            {
                logoPanel.Children.Remove(logo);
                logo = value;
                if (value != null)
                    logoPanel.Children.Insert(0, value);
                headersPanel.Margin = new Thickness(value != null ? 44 : 0, 0, 0, 0);
            }
        }

        /// <summary>
        /// The brush behind the wallpaper; setting <c>null</c> restores the default dark grey.
        /// </summary>
        public IBrush PageBackground
        {
            get => root.Background;
            set => root.Background = value ?? defaultBackground;
        }

        /// <summary>
        /// The brush of the names of the sections not shown. The default is <see cref="Palette.SubText"/>; setting
        /// <c>null</c> restores it.
        /// </summary>
        public IBrush HeaderBrush
        {
            get => headerBrush;
            set { headerBrush = value ?? Palette.SubText; ColourHeaders(); }
        }

        /// <summary>
        /// The brush of the name of the section shown, which is also bold. The default is <see cref="Palette.Text"/>;
        /// setting <c>null</c> restores it.
        /// </summary>
        public IBrush SelectedHeaderBrush
        {
            get => selectedHeaderBrush;
            set { selectedHeaderBrush = value ?? Palette.Text; ColourHeaders(); }
        }

        /// <summary>
        /// The section names' panel, for an app that fits them to the room it has.
        /// </summary>
        public StackPanel Headers => headersPanel;

        /// <summary>
        /// The size of the sections' names. The default is 26. An app makes it smaller to fit long names, such as a
        /// language's, beside the <see cref="Logo"/> and <see cref="TopRight"/>; <see cref="MeasureHeaders"/> gives the
        /// width they then take.
        /// </summary>
        public double HeaderFontSize
        {
            get => headerFontSize;
            set
            {
                headerFontSize = value;
                foreach (TextBlock header in headers)
                    header.FontSize = value;
                foreach (TextBlock bold in boldHeaders)
                    bold.FontSize = value;
            }
        }

        /// <summary>
        /// The width the sections' names take at <see cref="HeaderFontSize"/> and <see cref="HeaderSpacing"/>, each as
        /// wide as its bold (selected) form, with the room after each; measured now, so it's right straight after
        /// either changes.
        /// </summary>
        public double MeasureHeaders()
        {
            double width = 0;
            foreach (TextBlock bold in boldHeaders)
            {
                bold.Measure(Size.Infinity);
                width += bold.DesiredSize.Width + headerSpacing;
            }
            return width;
        }

        /// <summary>The room after each section's name. The default is 30.</summary>
        public double HeaderSpacing
        {
            get => headerSpacing;
            set
            {
                headerSpacing = value;
                foreach (Control cell in headersPanel.Children)
                    cell.Margin = new Thickness(0, 0, value, 0);
            }
        }

        /// <summary>
        /// Counts for profiling: sections shown (<c>Shows</c>), slides (<c>Slides</c>), sections built
        /// (<c>Builds</c>), wallpaper fades begun (<c>Fades</c>), ended (<c>FadesDone</c>) and cut short
        /// (<c>FadesCut</c>), pushes past an edge that moved to another section (<c>EdgeMoves</c>), and those that
        /// didn't because they were held or too soon after the move before (<c>EdgesHeld</c>).
        /// </summary>
        public int Shows, Slides, Builds, Fades, FadesDone, FadesCut, EdgeMoves, EdgesHeld;
        /// <summary>
        /// The index of the section shown. It's kept for all hubs, so a hub made again starts at it.
        /// </summary>
        public int Current => current;

        /// <summary>
        /// Goes back to the first section for the next hub shown, for a new run of the hub.
        /// </summary>
        public static void Reset() => current = 0;

        /// <summary>
        /// Creates a hub of sections.
        /// </summary>
        /// <param name="sections">The sections, in order. Their headers are read now.</param>
        /// <param name="wallpapers">
        /// The wallpapers the sections show (see <see cref="HubSection.Id"/>), or <c>null</c> for the app to show them
        /// with <see cref="ShowWallpaper(IImage, bool)"/>.
        /// </param>
        public Hub(IList<HubSection> sections, IList<IImage> wallpapers)
        {
            this.sections = sections;
            this.wallpapers = wallpapers;
            wallpaperShade.Fill = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops =
                {
                    new GradientStop(Color.FromArgb(0xB0, 0, 0, 0), 0),
                    new GradientStop(Color.FromArgb(0x60, 0, 0, 0), 0.35),
                    new GradientStop(Color.FromArgb(0x90, 0, 0, 0), 1),
                },
            };
            sectionHost.RenderTransform = sectionSlide;
            sectionHost.Content = sectionPanel;
            Grid.SetRow(sectionHost, 1);
            Grid.SetRow(prepareHost, 1);
            Grid.SetRow(Footer, 2);
            foreach (HubSection section in sections)
            {
                var header = new TextLabel { Text = section.Header, FontSize = headerFontSize, Foreground = headerBrush };
                headers.Add(header);
                // Each name keeps the width of its bold form, which the selected one takes, so moving between sections
                // doesn't shift the names after it: an unseen bold copy sizes the cell.
                var boldWidth = new TextLabel
                {
                    Text = section.Header,
                    FontSize = headerFontSize,
                    FontWeight = FontWeight.Bold,
                    Opacity = 0,
                    IsHitTestVisible = false,
                };
                boldHeaders.Add(boldWidth);
                var cell = new Panel { Margin = new Thickness(0, 0, headerSpacing, 0), Children = { boldWidth, header } };
                headersPanel.Children.Add(cell);
                if (XboxApp.IsDesktop)
                {
                    // On a PC a click on a section's name shows it.
                    int index = headers.Count - 1;
                    Mouse.Clicked(cell, () => ShowSection(index));
                }
            }
            // What the focused control's buttons do, as each says, then the bumpers.
            ButtonLegend.SetMoreText(this, "LB RB  sections");
            Footer.Children.Add(new ButtonLegend { FollowsFocus = true, HorizontalAlignment = HorizontalAlignment.Right });
            logoPanel.Children.Add(headersPanel);
            Content = root = new Grid
            {
                Background = defaultBackground,
                Children =
                {
                    wallpaper,
                    wallpaperFade,
                    wallpaperShade,
                    new Grid
                    {
                        Margin = new Thickness(64, 36, 64, 28),
                        RowDefinitions = new RowDefinitions("Auto,*,34"),
                        Children =
                        {
                            new Grid { Height = 64, Children = { logoPanel, TopRight } },
                            prepareHost,
                            sectionHost,
                            Footer,
                        },
                    },
                },
            };
            AddHandler(GamePad.ButtonDownEvent, (object _, GamePadButtonEventArgs e) => e.Handled = e.Handled || Press(e.Button));
            // The sections outlive the page: their edges are taken while it's shown, and let go of after.
            // A page the frame keeps (AppPage.KeepWhenLeft) is hidden and shown again without being detached: the frame
            // tells the hub through it.
            AttachedToVisualTree += (_, _) =>
            {
                keptPage = this.FindAncestorOfType<AppPage>();
                if (keptPage != null)
                {
                    keptPage.KeptLeft += Leaving;
                    keptPage.KeptShown += Returning;
                }
                Returning();
            };
            DetachedFromVisualTree += (_, _) =>
            {
                if (keptPage != null)
                {
                    keptPage.KeptLeft -= Leaving;
                    keptPage.KeptShown -= Returning;
                    keptPage = null;
                }
                Leaving();
                sectionPanel.Children.Clear();
                shownView = null;
                prepareHost.Content = null;
            };
        }

        bool active;
        AppPage keptPage;

        /// <summary>
        /// Tells the hub its page is left, so its sections' grids stop moving it. The sections stay in place meanwhile.
        /// A hub does this itself when it's detached from the tree, and when an <see cref="AppFrame"/> hides its page
        /// (<see cref="AppPage.KeepWhenLeft"/>), after the page's <see cref="AppPage.OnNavigatedFrom"/>: call it only
        /// for a hub hidden some other way. Calling it again does nothing.
        /// </summary>
        public void Leaving()
        {
            if (!active)
                return;
            active = false;
            foreach (HubSection section in sections)
                foreach (TileGrid grid in section.EdgeGrids())
                    grid.EdgeReached -= OnSectionEdge;
        }

        /// <summary>
        /// Tells the hub its page is shown again after <see cref="Leaving"/>: its sections' grids move it again, and the
        /// current section is shown and focused. A hub does this itself when it's attached to the tree, and when an
        /// <see cref="AppFrame"/> shows its kept page again, after the page's <see cref="AppPage.OnNavigatedTo"/>: call
        /// it only for a hub shown again some other way. Calling it again does nothing.
        /// </summary>
        public void Returning()
        {
            if (active)
                return;
            active = true;
            foreach (HubSection section in sections)
                foreach (TileGrid grid in section.EdgeGrids())
                    grid.EdgeReached += OnSectionEdge;
            Show(current, 0);
        }

        /// <summary>
        /// Does what a press of a button does: LB and RB move to the section before and after, wrapping round at the
        /// ends.
        /// </summary>
        /// <param name="button">The button.</param>
        /// <returns><c>true</c> for LB and RB; <c>false</c> for other buttons.</returns>
        public bool Press(GamePadButton button)
        {
            if (button == GamePadButton.LeftShoulder)
            {
                Show((current + sections.Count - 1) % sections.Count, -1);
                return true;
            }
            if (button == GamePadButton.RightShoulder)
            {
                Show((current + 1) % sections.Count, 1);
                return true;
            }
            return false;
        }

        // A move at a section's left or right edge goes to the next section only as a press of its own, this long after
        // the move before it: holding the D-pad or the stick to run through a shelf stops at its end.
        void OnSectionEdge(object sender, EdgeEventArgs e)
        {
            // Only a new press goes on to the next section: a held one, scrolling to the end, stops there.
            if ((e.Edge == Edge.Left || e.Edge == Edge.Right) && (e.Held || e.SincePreviousMove < EdgeCooldownMs))
            {
                EdgesHeld++;
                e.Handled = true;
                return;
            }
            if (e.Edge == Edge.Left && current > 0)
            {
                EdgeMoves++;
                Show(current - 1, -1);
                e.Handled = true;
            }
            else if (e.Edge == Edge.Right && current < sections.Count - 1)
            {
                EdgeMoves++;
                Show(current + 1, 1);
                e.Handled = true;
            }
        }

        /// <summary>
        /// Shows a section, sliding it in from the side it's on.
        /// </summary>
        /// <param name="index">The section's index; an index past either end shows the first or last section.</param>
        public void ShowSection(int index) => Show(index, Math.Sign(index - current));

        /// <summary>
        /// Whether the section shown is still being made, its waiting view shown meanwhile.
        /// </summary>
        public bool IsBuilding => sections[current].View == null;

        void Show(int index, int direction)
        {
            UiIdle.Input();
            Shows++;
            current = Math.Max(0, Math.Min(sections.Count - 1, index));
            HubSection section = sections[current];
            ColourHeaders();
            bool ready = section.View != null;
            Host(ready ? section.View : waitingView);
            if (direction != 0)
                Slide(direction);
            if (ready)
            {
                Focus(section);
            }
            else
            {
                FocusHelper.Focus(waitingView);
                WaitToBuild();
            }
            if (wallpapers != null)
                ShowWallpaper();
            SectionShown?.Invoke(current);
        }

        void ColourHeaders()
        {
            for (int i = 0; i < headers.Count; i++)
            {
                headers[i].Foreground = i == current ? selectedHeaderBrush : headerBrush;
                headers[i].FontWeight = i == current ? FontWeight.Bold : FontWeight.Normal;
            }
        }

        /// <summary>
        /// Builds a section that isn't built yet out of sight, laid out, so it's ready to show, such as the next one
        /// while the user is still. If the section is shown and waiting to be built, it's shown and faded in.
        /// </summary>
        /// <param name="index">The section's index.</param>
        /// <returns><c>false</c> if the section was built already.</returns>
        public bool Prebuild(int index)
        {
            HubSection section = sections[index];
            if (section.View != null)
                return false;
            section.View = section.Build(section);
            Builds++;
            // Its edges are taken now if the hub is shown, else when it is (Returning).
            if (active)
                foreach (TileGrid grid in section.EdgeGrids())
                    grid.EdgeReached += OnSectionEdge;
            if (index == current && shownView == waitingView)
            {
                Host(section.View);
                Focus(section);
                Fade();
            }
            else
            {
                Host(prepareHost, section.View);
            }
            return true;
        }

        /// <summary>
        /// Shows a wallpaper, for an app that gave the hub no wallpapers. A fade under way ends at once.
        /// </summary>
        /// <param name="source">The wallpaper, or <c>null</c> for none.</param>
        /// <param name="fade">
        /// Whether to fade it in over the one shown, over <see cref="Motion.WallpaperFadeMs"/>; with no wallpaper
        /// shown it shows at once.
        /// </param>
        public void ShowWallpaper(IImage source, bool fade) => SetWallpaper(source, fade);

        static void Focus(HubSection section)
        {
            if (section.Activate != null)
                section.Activate();
            else
                FocusHelper.Focus(section.Grid);
        }

        // Shows a view in the section's place: added to the panel the first time (moved from the hub page before, or
        // from where it was built ahead), then only made visible, the one before made invisible.
        void Host(Control view)
        {
            if (view.Parent != sectionPanel)
            {
                Release(view);
                sectionPanel.Children.Add(view);
            }
            if (shownView != null && shownView != view)
                shownView.IsVisible = false;
            view.IsVisible = true;
            shownView = view;
        }

        static void Host(ContentControl host, Control view)
        {
            if (view.Parent != host)
                Release(view);
            view.IsVisible = true;
            host.Content = view;
        }

        // Takes a view from where it is: the hub page before's panel or host, or this one's place for building ahead.
        static void Release(Control view)
        {
            if (view.Parent is ContentControl oldHost)
                oldHost.Content = null;
            else if (view.Parent is Panel oldPanel)
                oldPanel.Children.Remove(view);
        }

        // Builds the section on screen once the user stops on it, and fades it in.
        void WaitToBuild()
        {
            if (buildWaiting)
                return;
            buildWaiting = true;
            UiIdle.Run(() =>
            {
                buildWaiting = false;
                if (shownView == waitingView)
                {
                    HubSection section = sections[current];
                    section.View = section.Build(section);
                    Builds++;
                    if (active)
                        foreach (TileGrid grid in section.EdgeGrids())
                            grid.EdgeReached += OnSectionEdge;
                    Host(section.View);
                    Focus(section);
                    Fade();
                }
                return false;
            }, BuildQuietMs);
        }

        // Each section has a wallpaper of its own, as each blade had one in the console's first dashboard
        // (Silverdash's ThemeService.WallpaperSlot).
        static int WallpaperSlot(string id, int section, int count)
        {
            int slot = id switch
            {
                "home" or "me" or "apps" => 0,
                "games" => 1,
                "media" => 2,
                "settings" => 3,
                _ => section,
            };
            return count > 0 ? slot % count : 0;
        }

        void ShowWallpaper()
        {
            if (wallpapers.Count == 0)
            {
                SetWallpaper(null, false);
                shownWallpaper = -1;
                return;
            }
            int index = WallpaperSlot(sections[current].Id, current, wallpapers.Count);
            if (index == shownWallpaper)
                return;
            SetWallpaper(wallpapers[index], shownWallpaper >= 0);
            shownWallpaper = index;
        }

        // Shows a wallpaper, fading it in over the one before when asked. A fade under way ends at once where it was
        // going.
        void SetWallpaper(IImage source, bool fade)
        {
            if (wallpaperFade.Source != null)
            {
                FadesCut++;
                wallpaper.Source = wallpaperFade.Source;
            }
            fading.Cancel();
            fading = new CancellationTokenSource();
            wallpaperFade.Source = null;
            wallpaperFade.Opacity = 0;
            wallpaperShade.IsVisible = source != null;
            if (!fade || source == null || wallpaper.Source == null || Motion.WallpaperFadeMs <= 0)
            {
                wallpaper.Source = source;
                return;
            }
            Fades++;
            wallpaperFade.Source = source;
            wallpaperFade.Opacity = 1;
            CancellationToken token = fading.Token;
            Run(new Animation
            {
                Duration = TimeSpan.FromMilliseconds(Motion.WallpaperFadeMs),
                Children =
                {
                    new KeyFrame { Cue = new Cue(0), Setters = { new Setter(OpacityProperty, 0d) } },
                    new KeyFrame { Cue = new Cue(1), Setters = { new Setter(OpacityProperty, 1d) } },
                },
            }, wallpaperFade, token, () =>
            {
                // The fade is over: the new wallpaper goes underneath, which looks the same.
                FadesDone++;
                wallpaper.Source = wallpaperFade.Source;
                wallpaperFade.Source = null;
                wallpaperFade.Opacity = 0;
            });
        }

        // Fades the section in, drawn as a cached picture while it does only with CacheWhileFading.
        void Fade()
        {
            if (!Motion.SectionFade)
                return;
            sliding.Cancel();
            sliding = new CancellationTokenSource();
            sectionSlide.X = 0;
            FadeIn(sliding.Token);
        }

        void Slide(int direction)
        {
            Slides++;
            sliding.Cancel();
            sliding = new CancellationTokenSource();
            CancellationToken token = sliding.Token;
            sectionSlide.X = 0;
            Run(new Animation
            {
                Duration = TimeSpan.FromMilliseconds(Motion.SectionMs),
                Easing = Motion.EaseOut(),
                Children =
                {
                    new KeyFrame { Cue = new Cue(0), Setters = { new Setter(TranslateTransform.XProperty, Motion.SectionDistance * direction) } },
                    new KeyFrame { Cue = new Cue(1), Setters = { new Setter(TranslateTransform.XProperty, 0d) } },
                },
            }, sectionHost, token, null);
            if (Motion.SectionFade)
                FadeIn(token);
        }

        void FadeIn(CancellationToken token)
        {
            sectionHost.Opacity = 1;
            if (CacheWhileFading)
                sectionHost.CacheMode = new BitmapCache();
            Run(new Animation
            {
                Duration = TimeSpan.FromMilliseconds(Motion.SectionFadeMs),
                Children =
                {
                    new KeyFrame { Cue = new Cue(0), Setters = { new Setter(OpacityProperty, 0d) } },
                    new KeyFrame { Cue = new Cue(1), Setters = { new Setter(OpacityProperty, 1d) } },
                },
            }, sectionHost, token, null, () => sectionHost.CacheMode = null);
        }

        // Runs an animation, then done (on the UI thread) unless it was cancelled, and ended either way.
        static async void Run(Animation animation, Animatable target, CancellationToken token, Action done, Action ended = null)
        {
            await animation.RunAsync(target, token);
            if (!token.IsCancellationRequested)
                done?.Invoke();
            ended?.Invoke();
        }
    }
}
