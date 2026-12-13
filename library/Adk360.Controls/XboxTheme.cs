// A theme for apps that draw their own controls from panels, borders, text and images: templates for the window, for
// ContentControl and UserControl, and for ItemsControl, and nothing else. Avalonia's SimpleTheme makes a theme for
// each of its ninety controls when it's added, which on the console is half a second of the start; this makes four.
//
//     public override void Initialize() => Styles.Add(new XboxTheme());
//
// ItemsControl's template is only its items, laid out by its ItemsPanel: it has no look of its own, so any theme's
// would be the same, and lists bound to data need it. A Button, a TextBox, a ScrollViewer, a ListBox or any other
// templated control of Avalonia's, each with a look, has no template under it and draws nothing: an app that uses
// them adds SimpleTheme instead.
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
    /// A theme for apps that draw their own controls from panels, borders, text and images: templates for
    /// <see cref="Window"/>, <see cref="ContentControl"/>, <see cref="UserControl"/> and <see cref="ItemsControl"/>,
    /// and nothing else. It starts
    /// faster than Avalonia's <c>SimpleTheme</c>, which makes a theme for each of its ninety controls when it's added
    /// (on the console, half a second of the start).
    /// <code>
    /// public override void Initialize() =&gt; Styles.Add(new XboxTheme());
    /// </code>
    /// An <c>ItemsControl</c> shows its items, laid out by its <c>ItemsPanel</c>, and nothing else: lists bound to data
    /// work under it. A <c>Button</c>, a <c>TextBox</c>, a <c>ScrollViewer</c>, a <c>ListBox</c> or any other templated
    /// control of Avalonia's with a look of its own has no template under it and draws nothing: an app that uses them
    /// adds <c>SimpleTheme</c> instead.
    /// <para>
    /// The window's <c>Foreground</c> is <see cref="Palette.Text"/>, so text that sets no colour of its own is white on
    /// the black window, and follows <see cref="Palette.Text"/> when the app changes its colour. A colour set on an
    /// element or by a style still wins.
    /// </para>
    /// </summary>
    public sealed class XboxTheme : Styles
    {
        /// <summary>
        /// Makes the theme, with its four control themes in its resources.
        /// </summary>
        public XboxTheme()
        {
            Resources[typeof(Window)] = WindowTheme();
            Resources[typeof(ContentControl)] = ContentTheme(typeof(ContentControl));
            Resources[typeof(UserControl)] = ContentTheme(typeof(UserControl));
            Resources[typeof(ItemsControl)] = ItemsTheme();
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
