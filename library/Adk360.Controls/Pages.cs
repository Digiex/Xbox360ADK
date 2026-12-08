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
using System.Threading;
using Adk360.Input;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;

namespace Adk360.Controls
{
    // The row a page's list had selected when it was left, selected again when B comes back to it, as the Xbox
    // Dashboard does; a page opened afresh starts at the top. Pages are made again on each visit, so the rows are kept
    // here, by the page's address.
    public static class BackSelection
    {
        static readonly Dictionary<string, int> left = new();
        static readonly List<string> opening = new();

        // Marks a page about to be navigated to as opened afresh.
        public static void Opening(string page) => opening.Add(page);

        // On a page's OnNavigatedTo: the row it had when it was left if B brought it back, else -1.
        public static int Arrived(string page)
        {
            if (!opening.Remove(page) && left.TryGetValue(page, out int row))
                return row;
            left.Remove(page);
            return -1;
        }

        // On a page's OnNavigatedFrom: the row its list has.
        public static void Leaving(string page, TileGrid grid)
        {
            if (page != null && grid.SelectedIndex >= 0)
                left[page] = grid.SelectedIndex;
        }

        // Selects the row to come back to once the list has its items; true once it has (or there's none).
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

    public sealed class NavigationArgs
    {
        public string Address;
        public IReadOnlyDictionary<string, string> Query;
        // Whether B (or GoBack) brought the page back.
        public bool Back;
    }

    // A page of the frame.
    public class AppPage : UserControl
    {
        public AppFrame Frame { get; internal set; }
        public string Address { get; internal set; }

        // Kept in the frame when left, hidden, instead of taken out of it, for a page that's costly to put in the tree
        // and is come back to often. Its factory returns the same page to come back to it (a new one replaces it).
        // It's attached once: it learns it's shown and left from OnNavigatedTo and OnNavigatedFrom.
        public bool KeepWhenLeft { get; set; }

        protected internal virtual void OnNavigatedTo(NavigationArgs e) { }
        protected internal virtual void OnNavigatedFrom() { }
    }

    public sealed class AppFrame : ContentControl
    {
        // Silverdash's Motion: a page coming in, and the one before going (0: at once), and how far it slides.
        public static int PageInMs = 150;
        public static double PageDistance = 30;

        readonly Dictionary<string, Func<AppPage>> factories = new();
        readonly List<string> backStack = new();
        // The pages: the one shown, and those kept (KeepWhenLeft) hidden, by path.
        readonly Panel layers = new();
        readonly Dictionary<string, AppPage> kept = new();
        CancellationTokenSource transition = new();
        AppPage page;

        // For a bench's report: pages made, navigations afresh and back.
        public int PagesMade, Forwards, Backs;

        // A page shown, once its OnNavigatedTo is done; and once it has slid and faded in.
        public event Action<AppPage> Navigated;
        public event Action<AppPage> Entered;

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

        public AppPage Page => page;
        public bool CanGoBack => backStack.Count > 1;
        // The address being gone to, as the page left has OnNavigatedFrom called.
        public string NextAddress { get; private set; }

        public void Register(string path, Func<AppPage> make) => factories[path] = make;

        // Whether there's a page for an address (its path, before any query string).
        public bool Has(string address)
        {
            int mark = address.IndexOf('?');
            return factories.ContainsKey(mark < 0 ? address : address.Substring(0, mark));
        }

        // Goes to a page afresh: it starts at its top.
        public void Navigate(string address)
        {
            Forwards++;
            BackSelection.Opening(address);
            backStack.Add(address);
            Show(address, false);
        }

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
                    page.IsVisible = false;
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
            if (page.Parent == layers)
            {
                page.IsVisible = true;
            }
            else
            {
                PagesMade++;
                layers.Children.Add(page);
            }
            page.OnNavigatedTo(new NavigationArgs { Address = address, Query = query, Back = back });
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
