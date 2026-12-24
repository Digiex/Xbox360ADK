// Silverdash360's pages and navigation, ported to Avalonia. Silverdash runs in the Xbox runtime's XboxApplicationFrame:
// 16 XboxApplicationPages navigated by URI with query strings, made again on each visit, B going back, and its own page
// transition (Motion.UsePageTransitions) in place of the platform's. Here:
// - AppFrame is the frame: a ContentControl with a back stack of addresses, which makes pages from factories by
//   path ("/Pages/TitlePage.xaml"). Navigate(address) goes to a page afresh; GoBack, or B that no page took, goes back
//   to the one before, made again. The first page stays.
// - AppPage is a page: OnNavigatedTo with the query string and whether it was a back, OnNavigatedFrom.
// - The page coming in slides 30 px from the side it's coming from and fades up from 0.3, in 150 ms (Silverdash's
//   PageInMs, PageDistance); the page going is taken away at once (PageOutMs 0). Its own transitions' comment: the
//   platform's fade out then in took 600 ms, with input ignored all the while.
// - A page can be kept when left (AppPage.KeepWhenLeft): hidden in the frame, not taken out of it, so coming back to it
//   attaches, styles and lays out nothing again. Silverdash's hub: taking its shelves out of the tree and putting them
//   back was most of A on a title and of B back to the hub.
// - BackSelection, which selects a list's row again when B comes back to its page, is Silverdash's.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Adk360.Input;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;

namespace Adk360.Controls
{
    /// <summary>
    /// Keeps the row a page's list had selected when the page was left, to select it again when B comes back to the
    /// page, as the Xbox Dashboard does; a page opened afresh starts at the top. Pages are made again on each visit, so
    /// the rows are kept here, by the page's address.
    /// </summary>
    /// <remarks>
    /// <see cref="AppFrame.Navigate"/> calls <see cref="Opening"/> itself. A page calls <see cref="Arrived"/> in
    /// <see cref="AppPage.OnNavigatedTo"/>, <see cref="Leaving"/> in <see cref="AppPage.OnNavigatedFrom"/>, and
    /// <see cref="Restore"/> each time its list gets items until it returns <c>true</c>.
    /// </remarks>
    public static class BackSelection
    {
        static readonly Dictionary<string, int> left = new();
        static readonly List<string> opening = new();

        /// <summary>
        /// Marks a page about to be navigated to as opened afresh, so <see cref="Arrived"/> returns -1 for it.
        /// <see cref="AppFrame.Navigate"/> calls it.
        /// </summary>
        /// <param name="page">The page's address.</param>
        public static void Opening(string page) => opening.Add(page);

        /// <summary>
        /// Gets the row to select on a page that has just been navigated to. Call it in the page's
        /// <see cref="AppPage.OnNavigatedTo"/>.
        /// </summary>
        /// <param name="page">The page's address.</param>
        /// <returns>
        /// The row the page's list had when it was left, if B brought the page back; otherwise -1.
        /// </returns>
        public static int Arrived(string page)
        {
            if (!opening.Remove(page) && left.TryGetValue(page, out int row))
                return row;
            left.Remove(page);
            return -1;
        }

        /// <summary>
        /// Keeps the row a page's list has selected as the page is left. Call it in the page's
        /// <see cref="AppPage.OnNavigatedFrom"/>. Nothing is kept when <paramref name="page"/> is <c>null</c> or no row
        /// is selected.
        /// </summary>
        /// <param name="page">The page's address.</param>
        /// <param name="grid">The page's list.</param>
        public static void Leaving(string page, TileGrid grid)
        {
            if (page != null && grid.SelectedIndex >= 0)
                left[page] = grid.SelectedIndex;
        }

        /// <summary>
        /// Selects the row to come back to once the list has its items. A row past the end selects the last one.
        /// </summary>
        /// <param name="grid">The page's list.</param>
        /// <param name="row">
        /// The row from <see cref="Arrived"/>; set to -1 once it has been selected.
        /// </param>
        /// <returns>
        /// <c>true</c> once the row has been selected, or when there is none to select (<paramref name="row"/> is
        /// -1); <c>false</c> while the list has no items yet.
        /// </returns>
        public static bool Restore(TileGrid grid, ref int row)
        {
            if (row < 0)
                return true;
            if (grid.Items == null || grid.Items.Count == 0)
                return false;
            grid.SelectedIndex = Math.Min(row, grid.Items.Count - 1);
            row = -1;
            return true;
        }
    }
}

namespace Adk360.Controls
{

    /// <summary>
    /// What <see cref="AppPage.OnNavigatedTo"/> is told about a navigation to a page.
    /// </summary>
    public sealed class NavigationArgs
    {
        /// <summary>
        /// The address navigated to, with its query string if it has one.
        /// </summary>
        public string Address;
        /// <summary>
        /// The address's query string as names and values, unescaped; empty when there is none. A name without
        /// <c>=</c> has the value "".
        /// </summary>
        public IReadOnlyDictionary<string, string> Query;
        /// <summary>
        /// Whether B (or <see cref="AppFrame.GoBack"/>) brought the page back.
        /// </summary>
        public bool Back;
    }

    /// <summary>
    /// A page of an <see cref="AppFrame"/>. Derive from it and override <see cref="OnNavigatedTo"/> and
    /// <see cref="OnNavigatedFrom"/> to learn when the page is shown and left.
    /// </summary>
    public class AppPage : UserControl
    {
        /// <summary>
        /// The frame showing the page; <c>null</c> once the page has been left.
        /// </summary>
        public AppFrame Frame { get; internal set; }
        /// <summary>
        /// The address the page was last navigated to, with its query string.
        /// </summary>
        public string Address { get; internal set; }

        /// <summary>
        /// Kept in the frame when left, hidden, instead of taken out of it, for a page that's costly to put in the tree
        /// and is come back to often. Its factory returns the same page to come back to it (a new one replaces it).
        /// It's attached once: it learns it's shown and left from OnNavigatedTo and OnNavigatedFrom. A
        /// <see cref="Hub"/> on it is told by the frame (<see cref="Hub.Leaving"/>, <see cref="Hub.Returning"/>).
        /// </summary>
        public bool KeepWhenLeft { get; set; }

        // For the kit's controls on a kept page, which isn't attached again: raised by the frame after OnNavigatedFrom
        // when it hides the page, and after OnNavigatedTo when it shows it again.
        internal event Action KeptLeft, KeptShown;
        internal void RaiseKeptLeft() => KeptLeft?.Invoke();
        internal void RaiseKeptShown() => KeptShown?.Invoke();

        /// <summary>
        /// Called when the page is shown, after it is put in the frame and before it slides in.
        /// </summary>
        /// <param name="e">The address, its query string and whether B brought the page back.</param>
        protected internal virtual void OnNavigatedTo(NavigationArgs e) { }
        /// <summary>
        /// Called when the page is left, before it is hidden or taken out of the frame.
        /// <see cref="AppFrame.NextAddress"/> is the address being gone to.
        /// </summary>
        protected internal virtual void OnNavigatedFrom() { }
    }

    /// <summary>
    /// A frame of pages, navigated to by address. Register a factory for each page's path with
    /// <see cref="Register"/>, then <see cref="Navigate"/> to an address such as <c>"/Pages/TitlePage.xaml?id=1"</c>.
    /// The frame keeps a back stack of addresses: B, or <see cref="GoBack"/>, goes back to the page before, made again
    /// by its factory. The first page stays. The page coming in slides from the side it comes from and fades in; the
    /// page left is taken away at once, or hidden if it is <see cref="AppPage.KeepWhenLeft"/>.
    /// </summary>
    public sealed class AppFrame : ContentControl
    {
        /// <summary>
        /// How long a page takes to slide and fade in, in milliseconds, for all frames. The default is 150; 0 shows
        /// it at once.
        /// </summary>
        public static int PageInMs = 150;
        /// <summary>
        /// How far a page coming in slides, in pixels, for all frames. The default is 30.
        /// </summary>
        public static double PageDistance = 30;

        readonly Dictionary<string, Func<AppPage>> factories = new();
        readonly List<string> backStack = new();
        // The pages: the one shown, and those kept (KeepWhenLeft) hidden, by path.
        readonly Panel layers = new();
        readonly Dictionary<string, AppPage> kept = new();
        CancellationTokenSource transition = new();
        AppPage page;

        /// <summary>
        /// Counts for profiling: pages put in the frame (<c>PagesMade</c>; a kept page shown again isn't counted),
        /// navigations afresh (<c>Forwards</c>) and back (<c>Backs</c>).
        /// </summary>
        public int PagesMade, Forwards, Backs;

        /// <summary>
        /// Raised when a page is shown, once its <see cref="AppPage.OnNavigatedTo"/> is done.
        /// </summary>
        public event Action<AppPage> Navigated;
        /// <summary>
        /// Raised when a page has slid and faded in. Not raised if another navigation starts first.
        /// </summary>
        public event Action<AppPage> Entered;

        /// <summary>
        /// Creates an empty frame. B goes back when <see cref="CanGoBack"/>.
        /// </summary>
        public AppFrame()
        {
            HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
            VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Stretch;
            Content = layers;
            // B goes back. The first page stays.
            AddHandler(GamePad.ButtonDownEvent, (object _, GamePadButtonEventArgs e) =>
            {
                if (e.Button == GamePadButton.B && CanGoBack)
                {
                    GoBack();
                    e.Handled = true;
                }
            });
        }

        /// <summary>
        /// The page shown; <c>null</c> before the first navigation.
        /// </summary>
        public AppPage Page => page;
        /// <summary>
        /// Whether there is a page to go back to: the back stack has more than the first page.
        /// </summary>
        public bool CanGoBack => backStack.Count > 1;
        /// <summary>
        /// The address being gone to, set before the page left has <see cref="AppPage.OnNavigatedFrom"/> called.
        /// </summary>
        public string NextAddress { get; private set; }

        /// <summary>
        /// Registers the factory that makes the page for a path. It is called on each visit; to keep a page, it
        /// returns the same one (see <see cref="AppPage.KeepWhenLeft"/>). Registering a path again replaces its
        /// factory.
        /// </summary>
        /// <param name="path">The page's path, the address without its query string, such as <c>"/Pages/TitlePage.xaml"</c>.</param>
        /// <param name="make">Makes the page.</param>
        public void Register(string path, Func<AppPage> make) => factories[path] = make;

        /// <summary>
        /// Whether a page is registered for an address (its path, before any query string).
        /// </summary>
        public bool Has(string address)
        {
            int mark = address.IndexOf('?');
            return factories.ContainsKey(mark < 0 ? address : address.Substring(0, mark));
        }

        /// <summary>
        /// Goes to a page afresh, adding its address to the back stack; it starts at its top (see
        /// <see cref="BackSelection"/>).
        /// </summary>
        /// <param name="address">The page's path, with a query string if needed, such as <c>"/Pages/TitlePage.xaml?id=1"</c>.</param>
        public void Navigate(string address)
        {
            Forwards++;
            BackSelection.Opening(address);
            backStack.Add(address);
            Show(address, false);
        }

        /// <summary>
        /// Starts over at a page: the back stack is emptied and the pages kept (<see cref="AppPage.KeepWhenLeft"/>)
        /// are let go of, then the page is gone to afresh, as the first. For when what the frame's pages are made
        /// from was replaced while the app runs.
        /// </summary>
        /// <param name="address">The page's path, with a query string if needed.</param>
        public void Restart(string address)
        {
            backStack.Clear();
            kept.Clear();
            Navigate(address);
            // A page that was kept, the one left just now too, is still in the frame, hidden.
            foreach (Control old in layers.Children.Where(c => c != page).ToList())
                layers.Children.Remove(old);
        }

        /// <summary>
        /// Goes back to the page before, made again by its factory. Does nothing when <see cref="CanGoBack"/> is
        /// <c>false</c>.
        /// </summary>
        public void GoBack()
        {
            if (!CanGoBack)
                return;
            Backs++;
            backStack.RemoveAt(backStack.Count - 1);
            Show(backStack[^1], true);
        }

        void Show(string address, bool back)
        {
            UiIdle.Input();
            NextAddress = address;
            if (page != null)
            {
                page.OnNavigatedFrom();
                page.Frame = null;
                transition.Cancel();
                if (page.KeepWhenLeft)
                {
                    page.RaiseKeptLeft();
                    page.IsVisible = false;
                }
                else
                    layers.Children.Remove(page);
            }
            int mark = address.IndexOf('?');
            string path = mark < 0 ? address : address.Substring(0, mark);
            var query = new Dictionary<string, string>();
            if (mark >= 0)
                foreach (string pair in address.Substring(mark + 1).Split('&', StringSplitOptions.RemoveEmptyEntries))
                {
                    int equals = pair.IndexOf('=');
                    if (equals < 0)
                        query[Uri.UnescapeDataString(pair)] = "";
                    else
                        query[Uri.UnescapeDataString(pair.Substring(0, equals))] = Uri.UnescapeDataString(pair.Substring(equals + 1));
                }
            page = factories[path]();
            if (kept.TryGetValue(path, out AppPage old) && old != page)
            {
                kept.Remove(path);
                layers.Children.Remove(old);
            }
            if (page.KeepWhenLeft)
                kept[path] = page;
            page.Frame = this;
            page.Address = address;
            page.RenderTransform = new TranslateTransform();
            bool shownAgain = page.Parent == layers;
            if (shownAgain)
            {
                page.IsVisible = true;
            }
            else
            {
                PagesMade++;
                layers.Children.Add(page);
            }
            page.OnNavigatedTo(new NavigationArgs { Address = address, Query = query, Back = back });
            // A page put in the frame now was attached, which told its controls; one kept is told here.
            if (shownAgain)
                page.RaiseKeptShown();
            Navigated?.Invoke(page);
            Enter(back ? -1 : 1);
        }

        // The page coming in: slid from the side it's coming from and faded up, as Silverdash's PageTransition.
        async void Enter(int direction)
        {
            transition.Cancel();
            transition = new CancellationTokenSource();
            AppPage entering = page;
            if (PageInMs <= 0)
            {
                Entered?.Invoke(entering);
                return;
            }
            page.Opacity = 1;
            var token = transition.Token;
            var slide = new Animation
            {
                Duration = TimeSpan.FromMilliseconds(PageInMs),
                Easing = Motion.EaseOut(),
                Children =
                {
                    new KeyFrame { Cue = new Cue(0), Setters = { new Setter(TranslateTransform.XProperty, PageDistance * direction) } },
                    new KeyFrame { Cue = new Cue(1), Setters = { new Setter(TranslateTransform.XProperty, 0d) } },
                },
            }.RunAsync(page, token);
            var fade = new Animation
            {
                Duration = TimeSpan.FromMilliseconds(PageInMs),
                Children =
                {
                    new KeyFrame { Cue = new Cue(0), Setters = { new Setter(OpacityProperty, 0.3) } },
                    new KeyFrame { Cue = new Cue(1), Setters = { new Setter(OpacityProperty, 1d) } },
                },
            }.RunAsync(page, token);
            await System.Threading.Tasks.Task.WhenAll(slide, fade);
            if (!token.IsCancellationRequested)
                Entered?.Invoke(entering);
        }
    }
}
