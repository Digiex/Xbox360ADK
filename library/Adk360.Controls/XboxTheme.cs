// A theme for apps on the console: templates for the window, for ContentControl and UserControl, for ItemsControl and
// for ScrollViewer, made when the theme is, and for the Avalonia controls such an app uses most (XboxTheme.Controls.cs),
// each made the first time one is shown. Avalonia's SimpleTheme makes a theme for each of its ninety controls when it's
// added, which on the console is half a second of the start; this makes five.
//
//     public override void Initialize() => Styles.Add(new XboxTheme());
//
// ItemsControl's template is only its items, laid out by its ItemsPanel: it has no look of its own, so any theme's
// would be the same, and lists bound to data need it. ScrollViewer's is its content, scrolled by the wheel and the right
// stick (StickScroll.cs), and a thin mark of where it is at its edge, for a page of text. A templated control of
// Avalonia's that XboxTheme.Controls.cs has no template for (a Menu, a DatePicker, a TreeView) takes SimpleTheme's,
// which is made the first time one is shown (XboxTheme.Fallback.cs).
//
// The window's template is SimpleTheme's (MIT, Avalonia 12.2.1): its background, and a VisualLayerManager over the
// content, which adorners and overlays need. The window's text is Palette.Text, so text that sets no colour of its own
// is white on the black window rather than Avalonia's black.
using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;

namespace Adk360.Controls
{
    /// <summary>
    /// A theme for apps on the console: templates for
    /// <see cref="Window"/>, <see cref="ContentControl"/>, <see cref="UserControl"/>, <see cref="ItemsControl"/> and
    /// <see cref="ScrollViewer"/>, and, each made the first time it's used, for Avalonia's <c>Button</c>,
    /// <c>RepeatButton</c>, <c>ToggleButton</c>, <c>CheckBox</c>, <c>RadioButton</c>, <c>ToggleSwitch</c>,
    /// <c>Slider</c>, <c>ProgressBar</c>, <c>ListBox</c>, <c>ComboBox</c>, <c>TabControl</c>, <c>Expander</c>,
    /// <c>TextBox</c>, <c>Label</c>, <c>HeaderedContentControl</c> and <c>Separator</c>, in the kit's colours
    /// (<see cref="Palette"/>), the focused one framed in the accent. <see cref="PadKeys"/>, which it turns on, lets a
    /// controller work them. It starts
    /// faster than Avalonia's <c>SimpleTheme</c>, which makes a theme for each of its ninety controls when it's added
    /// (on the console, half a second of the start).
    /// <code>
    /// public override void Initialize() =&gt; Styles.Add(new XboxTheme());
    /// </code>
    /// An <c>ItemsControl</c> shows its items, laid out by its <c>ItemsPanel</c>, and nothing else: lists bound to data
    /// work under it. A <c>ScrollViewer</c> shows its content, scrolled by the right stick (<see cref="StickScroll"/>)
    /// and a mouse's wheel, with a thin mark at its edge of where it is, unless its scroll bar's visibility is
    /// <c>Hidden</c>. Any other templated control of Avalonia's (a <c>Menu</c>, a <c>DatePicker</c>, a
    /// <c>TreeView</c>) takes the template Avalonia's <c>SimpleTheme</c> has for it, in its dark colours:
    /// <c>SimpleTheme</c> is made the first time one of them is shown, and never in an app with none.
    /// <para>
    /// The window's <c>Foreground</c> is <see cref="Palette.Text"/>, so text that sets no colour of its own is white on
    /// the black window, and follows <see cref="Palette.Text"/> when the app changes its colour. A colour set on an
    /// element or by a style still wins.
    /// </para>
    /// </summary>
    public sealed partial class XboxTheme : Styles
    {
        /// <summary>
        /// Makes the theme, with five control themes in its resources and the others to be made when they're used.
        /// </summary>
        public XboxTheme()
        {
            Resources[typeof(Window)] = WindowTheme();
            Resources[typeof(ContentControl)] = ContentTheme(typeof(ContentControl));
            Resources[typeof(UserControl)] = ContentTheme(typeof(UserControl));
            Resources[typeof(ItemsControl)] = ItemsTheme();
            Resources[typeof(ScrollViewer)] = ScrollTheme();
            AddControlThemes();
            Resources.MergedDictionaries.Add(new Fallback());
            StickScroll.Enable();
            PadKeys.Enable();
        }

        static ControlTheme WindowTheme()
        {
            var theme = new ControlTheme(typeof(Window));
            // Inherited by the window's text: without it, a TextBlock is Avalonia's black on the black window.
            theme.Setters.Add(new Setter(TemplatedControl.ForegroundProperty, Palette.Text));
            theme.Setters.Add(new Setter(TemplatedControl.TemplateProperty, new FuncControlTemplate<Window>((window, scope) =>
            {
                // TopLevel finds both parts in the template's name scope (OnApplyTemplate).
                var fallback = new Border { Name = "PART_TransparencyFallback", IsHitTestVisible = false };
                var background = new Border { IsHitTestVisible = false };
                background.Bind(Border.BackgroundProperty, window.GetObservable(TemplatedControl.BackgroundProperty));
                ContentPresenter presenter = Presenter(window, scope);
                presenter.Bind(Layoutable.MarginProperty, window.GetObservable(TemplatedControl.PaddingProperty));
                var layers = new VisualLayerManager { Name = "PART_VisualLayerManager", Child = presenter };
                scope.Register(fallback.Name, fallback);
                scope.Register(layers.Name, layers);
                return new Panel { Children = { fallback, background, layers } };
            })));
            return theme;
        }

        static ControlTheme ContentTheme(Type type)
        {
            var theme = new ControlTheme(type);
            theme.Setters.Add(new Setter(TemplatedControl.TemplateProperty,
                new FuncControlTemplate<ContentControl>((control, scope) =>
                {
                    ContentPresenter presenter = Presenter(control, scope);
                    presenter.Bind(ContentPresenter.PaddingProperty, control.GetObservable(TemplatedControl.PaddingProperty));
                    presenter.Bind(ContentPresenter.BackgroundProperty, control.GetObservable(TemplatedControl.BackgroundProperty));
                    presenter.Bind(ContentPresenter.BorderBrushProperty, control.GetObservable(TemplatedControl.BorderBrushProperty));
                    presenter.Bind(ContentPresenter.BorderThicknessProperty, control.GetObservable(TemplatedControl.BorderThicknessProperty));
                    presenter.Bind(ContentPresenter.CornerRadiusProperty, control.GetObservable(TemplatedControl.CornerRadiusProperty));
                    return presenter;
                })));
            return theme;
        }

        // The items and nothing else: the presenter lays them out with the control's ItemsPanel. Named as Avalonia's
        // templates name it, so ItemsControl finds it.
        static ControlTheme ItemsTheme()
        {
            var theme = new ControlTheme(typeof(ItemsControl));
            theme.Setters.Add(new Setter(TemplatedControl.TemplateProperty,
                new FuncControlTemplate<ItemsControl>((control, scope) =>
                {
                    var presenter = new ItemsPresenter { Name = "PART_ItemsPresenter" };
                    scope.Register(presenter.Name, presenter);
                    presenter.Bind(ItemsPresenter.ItemsPanelProperty, control.GetObservable(ItemsControl.ItemsPanelProperty));
                    return presenter;
                })));
            return theme;
        }

        // The presenter takes the offset, the extent and the rest from the ScrollViewer it's in by itself.
        static ControlTheme ScrollTheme()
        {
            var theme = new ControlTheme(typeof(ScrollViewer));
            // For the pointer to be over it between its text too, for the wheel.
            theme.Setters.Add(new Setter(TemplatedControl.BackgroundProperty, Brushes.Transparent));
            theme.Setters.Add(new Setter(TemplatedControl.TemplateProperty,
                new FuncControlTemplate<ScrollViewer>((viewer, scope) =>
                {
                    var presenter = new ScrollContentPresenter { Name = "PART_ContentPresenter" };
                    scope.Register(presenter.Name, presenter);
                    presenter.Bind(ContentPresenter.ContentProperty, viewer.GetObservable(ContentControl.ContentProperty, content => Held(viewer, content)));
                    presenter.Bind(ContentPresenter.PaddingProperty, viewer.GetObservable(TemplatedControl.PaddingProperty));
                    presenter.Bind(ContentPresenter.BackgroundProperty, viewer.GetObservable(TemplatedControl.BackgroundProperty));
                    return new Panel { Children = { presenter, new ScrollMark(viewer) } };
                })));
            return theme;
        }

        // The content in a presenter of its own, which a scroll moves. The content keeps its place in it, so it isn't
        // arranged again: a page of text laid out all its lines at each step, 0.2 s in xenia. Content that scrolls itself
        // (ILogicalScrollable) has to be the ScrollViewer's own.
        static object Held(ScrollViewer viewer, object content)
        {
            if (content is null or ILogicalScrollable)
                return content;
            var held = new ContentPresenter { Content = content };
            held.Bind(ContentPresenter.ContentTemplateProperty, viewer.GetObservable(ContentControl.ContentTemplateProperty));
            return held;
        }

        // Where a ScrollViewer is: a thin bar at the right edge, and at the bottom, as long as the part in view.
        sealed class ScrollMark : Control
        {
            const double Thick = 4, Shortest = 24;
            readonly ScrollViewer viewer;

            public ScrollMark(ScrollViewer viewer)
            {
                this.viewer = viewer;
                IsHitTestVisible = false;
                viewer.PropertyChanged += (_, e) =>
                {
                    if (e.Property == ScrollViewer.OffsetProperty || e.Property == ScrollViewer.ExtentProperty || e.Property == ScrollViewer.ViewportProperty)
                        InvalidateVisual();
                };
            }

            public override void Render(DrawingContext context)
            {
                if (Shows(viewer.VerticalScrollBarVisibility) &&
                    Bar(viewer.Offset.Y, viewer.Extent.Height, viewer.Viewport.Height, Bounds.Height) is var (top, height) && height > 0)
                    context.FillRectangle(Palette.SubText, new Rect(Bounds.Width - Thick, top, Thick, height), (float)(Thick / 2));
                if (Shows(viewer.HorizontalScrollBarVisibility) &&
                    Bar(viewer.Offset.X, viewer.Extent.Width, viewer.Viewport.Width, Bounds.Width) is var (left, width) && width > 0)
                    context.FillRectangle(Palette.SubText, new Rect(left, Bounds.Height - Thick, width, Thick), (float)(Thick / 2));
            }

            static bool Shows(ScrollBarVisibility visibility) => visibility is ScrollBarVisibility.Auto or ScrollBarVisibility.Visible;

            // Where the bar starts and how long it is; 0 long when all of it is in view.
            static (double, double) Bar(double offset, double extent, double view, double room)
            {
                if (extent - view < 0.5 || view <= 0)
                    return (0, 0);
                double length = Math.Min(room, Math.Max(Shortest, room * view / extent));
                return ((room - length) * Math.Clamp(offset / (extent - view), 0, 1), length);
            }
        }

        // The content's presenter, named as Avalonia's templates name it.
        static ContentPresenter Presenter(ContentControl control, INameScope scope)
        {
            var presenter = new ContentPresenter { Name = "PART_ContentPresenter" };
            scope.Register(presenter.Name, presenter);
            presenter.Bind(ContentPresenter.ContentProperty, control.GetObservable(ContentControl.ContentProperty));
            presenter.Bind(ContentPresenter.ContentTemplateProperty, control.GetObservable(ContentControl.ContentTemplateProperty));
            presenter.Bind(ContentPresenter.HorizontalContentAlignmentProperty,
                control.GetObservable(ContentControl.HorizontalContentAlignmentProperty));
            presenter.Bind(ContentPresenter.VerticalContentAlignmentProperty,
                control.GetObservable(ContentControl.VerticalContentAlignmentProperty));
            return presenter;
        }
    }
}
