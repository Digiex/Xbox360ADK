// A theme for apps that draw their own controls from panels, borders, text and images: templates for the window and
// for ContentControl and UserControl, and nothing else. Avalonia's SimpleTheme makes a theme for each of its ninety
// controls when it's added, which on the console is half a second of the start; this makes three.
//
//     public override void Initialize() => Styles.Add(new XboxTheme());
//
// A Button, a TextBox, a ScrollViewer or any other templated control of Avalonia's has no template under it and
// draws nothing: an app that uses them adds SimpleTheme instead.
//
// The window's template is SimpleTheme's (MIT, Avalonia 12.2.1): its background, and a VisualLayerManager over the
// content, which adorners and overlays need.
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
    /// <see cref="Window"/>, <see cref="ContentControl"/> and <see cref="UserControl"/>, and nothing else. It starts
    /// faster than Avalonia's <c>SimpleTheme</c>, which makes a theme for each of its ninety controls when it's added
    /// (on the console, half a second of the start).
    /// <code>
    /// public override void Initialize() =&gt; Styles.Add(new XboxTheme());
    /// </code>
    /// A <c>Button</c>, a <c>TextBox</c>, a <c>ScrollViewer</c> or any other templated control of Avalonia's has no
    /// template under it and draws nothing: an app that uses them adds <c>SimpleTheme</c> instead.
    /// </summary>
    public sealed class XboxTheme : Styles
    {
        /// <summary>
        /// Makes the theme, with its three control themes in its resources.
        /// </summary>
        public XboxTheme()
        {
            Resources[typeof(Window)] = WindowTheme();
            Resources[typeof(ContentControl)] = ContentTheme(typeof(ContentControl));
            Resources[typeof(UserControl)] = ContentTheme(typeof(UserControl));
        }

        static ControlTheme WindowTheme()
        {
            var theme = new ControlTheme(typeof(Window));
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
