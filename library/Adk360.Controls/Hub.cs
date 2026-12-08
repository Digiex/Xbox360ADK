// Silverdash360's hub (Silverdash360/src/Silverdash360/Pages/HubPage.xaml and .cs) ported to Avalonia: the part that
// moves. That is the sections' names along the top, one section shown at a time, and LB and RB or a D-pad push past a
// section's edge moving to the next. The new section slides 40 px in from its side in 160 ms, fading in over 300 ms
// (drawn as one cached picture while it fades), and each section's wallpaper fades into the next one's over 300 ms.
// Also FocusHelper, which the hub gives focus with.
//
// The app fills in the rest: TopRight (Silverdash's profile and clock), Footer (its status line, progress bar and
// legend; a plain legend is there until the app clears it), Logo, the brushes, and SectionShown to follow the
// section. A section is any control with a TileGrid to focus (HubSection). A section is built the first time the user
// stops on it (300 ms quiet, Silverdash's BuildQuietMs), shown meanwhile as an empty view, then faded in; Prebuild
// builds one ahead, out of sight, as Silverdash's PrepareNext does. Given wallpapers, the hub shows each section's;
// given null, the app shows them with ShowWallpaper (Silverdash decodes them in idle time).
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
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;

namespace Adk360.Controls
{
    // Gives a control focus once it can take it: Focus() fails while a control isn't attached or laid out yet, and the
    // controller's input goes to the focused control only. It tries again each frame for up to about a second. The
    // latest request wins.
    public static class FocusHelper
    {
        const int Frames = 60;
        static Control pending;
        static int framesLeft;
        static DispatcherTimer timer;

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

        // Drops a request not yet done, so it can't take focus from what has it now (a dialog that just opened).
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

    // One of the hub's sections: what Silverdash's IDashboardModule gives the hub.
    public sealed class HubSection
    {
        public string Id;
        public string Header;
        // Makes the section's view and sets Grid, the control in it that takes focus.
        public Func<HubSection, Control> Build;
        public Control View;
        public TileGrid Grid;
        // More grids in the section whose left and right edges move the hub too (a section of two rows); set by Build
        // with Grid.
        public TileGrid[] MoreGrids;
        // Gives the section focus when it's shown, in place of focusing Grid (a section that picks one of its rows).
        public Action Activate;

        // Grid and MoreGrids, the grids whose edges move the hub.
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

    public sealed class Hub : UserControl
    {
        // Silverdash's: a section is built this long after the last move, a wallpaper waits this long, and a push past
        // an edge moves to the next section only as a press of its own this long after the move before it.
        const int BuildQuietMs = 300;
        const int EdgeCooldownMs = 400;

        // Whether the section is kept as a bitmap while it fades in (Silverdash's SectionHost.CacheMode). Off: the bitmap
        // ends at the section's edges, so the selected tile, grown past them, was cut off; and a fade cut short by the
        // next section kept it (docs/console-runs.md, "Tiles kept as bitmaps on the GPU").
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
        readonly StackPanel headersPanel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(44, 0, 0, 0), VerticalAlignment = VerticalAlignment.Bottom };
        readonly List<TextBlock> headers = new();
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

        static readonly IBrush Text = Brushes.White;
        static readonly IBrush SubText = new SolidColorBrush(Color.FromRgb(0xB8, 0xC0, 0xCC));
        static readonly IBrush Accent = new SolidColorBrush(Color.FromRgb(0x10, 0x7C, 0x10));
        IBrush headerBrush = SubText, selectedHeaderBrush = Text;

        // The app's parts of the top bar (right of the section names) and of the footer.
        public Panel TopRight { get; } = new Panel { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        public Panel Footer { get; } = new Panel();

        // The section shown, after it's shown (its index).
        public event Action<int> SectionShown;

        // The logo left of the section names.
        public Control Logo
        {
            get => logo;
            set
            {
                logoPanel.Children.Remove(logo);
                logo = value;
                if (value != null)
                    logoPanel.Children.Insert(0, value);
            }
        }

        // Behind the wallpaper.
        public IBrush PageBackground
        {
            get => root.Background;
            set => root.Background = value ?? defaultBackground;
        }

        // The section names', the one shown in the second.
        public IBrush HeaderBrush
        {
            get => headerBrush;
            set { headerBrush = value; ColourHeaders(); }
        }

        public IBrush SelectedHeaderBrush
        {
            get => selectedHeaderBrush;
            set { selectedHeaderBrush = value; ColourHeaders(); }
        }

        // The section names' panel, for an app that fits them to the room it has.
        public StackPanel Headers => headersPanel;

        // For a bench's report: sections shown, slides, sections built, wallpaper fades begun, ended and cut short,
        // and pushes past an edge that moved to another section.
        public int Shows, Slides, Builds, Fades, FadesDone, FadesCut, EdgeMoves, EdgesHeld;
        public int Current => current;

        // Back to the first section, for a new run of the hub.
        public static void Reset() => current = 0;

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
            var defaultLogo = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new TextLabel { Text = "silverdash", FontSize = 30, FontWeight = FontWeight.Bold, Foreground = new SolidColorBrush(Color.FromRgb(0xC8, 0xCC, 0xD2)) },
                    new TextLabel { Text = "360", FontSize = 30, FontWeight = FontWeight.Bold, Foreground = Accent },
                },
            };
            foreach (HubSection section in sections)
            {
                var header = new TextLabel { Text = section.Header, FontSize = 26, Foreground = SubText, Margin = new Thickness(0, 0, 30, 0) };
                headers.Add(header);
                headersPanel.Children.Add(header);
            }
            Footer.Children.Add(new TextLabel { Text = "LB RB  sections     A  open", FontSize = 18, Foreground = SubText, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center });
            logoPanel.Children.Add(headersPanel);
            Logo = defaultLogo;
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
            AttachedToVisualTree += (_, _) => Returning();
            DetachedFromVisualTree += (_, _) =>
            {
                Leaving();
                sectionPanel.Children.Clear();
                shownView = null;
                prepareHost.Content = null;
            };
        }

        bool active;

        // For a hub on a page the frame keeps (AppPage.KeepWhenLeft), which is left and shown again without being
        // detached: its page says so from OnNavigatedFrom and OnNavigatedTo. The sections stay in place meanwhile.
        public void Leaving()
        {
            if (!active)
                return;
            active = false;
            foreach (HubSection section in sections)
                foreach (TileGrid grid in section.EdgeGrids())
                    grid.EdgeReached -= OnSectionEdge;
        }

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

        // LB and RB move to the section before and after, round the ends.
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

        // Shows a section, sliding it in from the side it's on.
        public void ShowSection(int index) => Show(index, Math.Sign(index - current));

        // Whether the section shown is still being made, its waiting view shown meanwhile.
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

        // Builds a section that isn't built yet out of sight, laid out so it's ready to show; false if it was built.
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

        // Shows a wallpaper, fading it over the one shown when fade is true: for an app that gave the hub no
        // wallpapers.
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

        // The section fading in, drawn as a cached picture while it does.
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
