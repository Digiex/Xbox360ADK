// XboxTheme's templates for Avalonia's own controls, in the kit's colours (Palette): the buttons (Button, RepeatButton,
// ToggleButton, CheckBox, RadioButton, ToggleSwitch), Slider and ProgressBar, ListBox, ComboBox and TabControl with
// their items, Expander, TextBox, Label, HeaderedContentControl and Separator.
//
// None is made when the theme is: each is in the theme's resources as a function (ResourceDictionary.AddDeferred),
// called the first time a control of that type looks for its theme. An app that uses none of them pays nothing for
// them, and one that uses a Button pays for the Button's.
//
// A template here is a function that builds the control's visuals and sets what changes with its state (focused,
// pressed, checked, selected, disabled) from the control's properties, in one place (Watch), rather than with a
// style for each state: fewer objects, and nothing looked up by name. The focused control has an accent frame, which
// a person with a controller needs to see where they are; PadKeys.cs is what lets the controller work them.
//
// The parts' names (PART_...) are the ones Avalonia 12.2.1's controls look for in their templates.
using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;

namespace Adk360.Controls
{
    public sealed partial class XboxTheme
    {
        const double FrameThickness = 3, Radius = 4;

        // Themes with nothing in them, for the parts a template gives a look itself: without one a part would take
        // the theme of its type, and its sizes with it.
        static readonly ControlTheme BareRepeatButton = new(typeof(RepeatButton)), BareToggleButton = new(typeof(ToggleButton)),
            BareThumb = new(typeof(Thumb));

        void AddControlThemes()
        {
            Later(typeof(Button), () => ButtonTheme(typeof(Button)));
            Later(typeof(RepeatButton), () => ButtonTheme(typeof(RepeatButton)));
            Later(typeof(ToggleButton), () => ButtonTheme(typeof(ToggleButton)));
            Later(typeof(CheckBox), () => CheckTheme(typeof(CheckBox), false));
            Later(typeof(RadioButton), () => CheckTheme(typeof(RadioButton), true));
            Later(typeof(ToggleSwitch), SwitchTheme);
            Later(typeof(Slider), SliderTheme);
            Later(typeof(ProgressBar), ProgressTheme);
            Later(typeof(ListBox), ListTheme);
            Later(typeof(ListBoxItem), () => RowTheme(typeof(ListBoxItem)));
            Later(typeof(ComboBox), ComboTheme);
            Later(typeof(ComboBoxItem), () => RowTheme(typeof(ComboBoxItem)));
            Later(typeof(TabControl), TabsTheme);
            Later(typeof(TabItem), TabTheme);
            Later(typeof(Expander), ExpanderTheme);
            Later(typeof(TextBox), TextBoxTheme);
            Later(typeof(Label), () => ContentTheme(typeof(Label)));
            Later(typeof(HeaderedContentControl), HeaderedTheme);
            Later(typeof(Separator), SeparatorTheme);
            // What a ComboBox's list is shown in, over the page.
            Later(typeof(OverlayPopupHost), () => ContentTheme(typeof(OverlayPopupHost)));
            // Parts with no look here: a TextBox's handles for a finger, and a Thumb, which whatever holds one draws.
            Later(typeof(TextSelectionHandle), () => new ControlTheme(typeof(TextSelectionHandle)));
            Later(typeof(Thumb), () => new ControlTheme(typeof(Thumb)));
        }

        void Later(Type type, Func<ControlTheme> make) => ((ResourceDictionary)Resources).AddDeferred(type, _ => make());

        // Sets a property in a theme, in place of what the theme had for it.
        static void Set(ControlTheme theme, AvaloniaProperty property, object value)
        {
            for (int i = theme.Setters.Count - 1; i >= 0; i--)
                if (theme.Setters[i] is Setter setter && setter.Property == property)
                    theme.Setters.RemoveAt(i);
            theme.Setters.Add(new Setter(property, value));
        }

        // What every framed control starts from; an app's own values and styles come over these.
        static ControlTheme Framed(Type type, IBrush background, Thickness padding)
        {
            var theme = new ControlTheme(type);
            Set(theme, TemplatedControl.BackgroundProperty, background);
            Set(theme, TemplatedControl.BorderBrushProperty, Brushes.Transparent);
            Set(theme, TemplatedControl.BorderThicknessProperty, new Thickness(FrameThickness));
            Set(theme, TemplatedControl.CornerRadiusProperty, new CornerRadius(Radius));
            Set(theme, TemplatedControl.PaddingProperty, padding);
            return theme;
        }

        // Calls update when one of the control's properties changes, and once to begin with, for as long as the
        // template's root is in the tree.
        static T Watch<T>(T root, AvaloniaObject control, Action update, params AvaloniaProperty[] properties) where T : Visual
        {
            EventHandler<AvaloniaPropertyChangedEventArgs> changed = (_, e) =>
            {
                if (Array.IndexOf(properties, e.Property) >= 0)
                    update();
            };
            root.AttachedToVisualTree += (_, _) =>
            {
                control.PropertyChanged -= changed;
                control.PropertyChanged += changed;
                update();
            };
            root.DetachedFromVisualTree += (_, _) => control.PropertyChanged -= changed;
            return root;
        }

        static readonly AvaloniaProperty[] FrameState =
        {
            InputElement.IsFocusedProperty, InputElement.IsPointerOverProperty, InputElement.IsEffectivelyEnabledProperty,
            TemplatedControl.BackgroundProperty, TemplatedControl.BorderBrushProperty,
        };

        // The border around a control's content: the control's own background, border and padding, an accent frame
        // while it has the focus, lighter under the pointer, dim when it's disabled. state sets what else changes.
        static Border Frame(TemplatedControl control, Control child, Action<Border> state = null, params AvaloniaProperty[] more)
        {
            var frame = new Border { Child = child };
            frame.Bind(Border.BorderThicknessProperty, control.GetObservable(TemplatedControl.BorderThicknessProperty));
            frame.Bind(Border.CornerRadiusProperty, control.GetObservable(TemplatedControl.CornerRadiusProperty));
            frame.Bind(Decorator.PaddingProperty, control.GetObservable(TemplatedControl.PaddingProperty));
            var properties = new AvaloniaProperty[FrameState.Length + more.Length];
            FrameState.CopyTo(properties, 0);
            more.CopyTo(properties, FrameState.Length);
            return Watch(frame, control, () =>
            {
                frame.BorderBrush = control.IsFocused ? Palette.Accent : control.BorderBrush;
                frame.Background = control.Background;
                frame.Opacity = control.IsEffectivelyEnabled ? 1 : 0.4;
                state?.Invoke(frame);
            }, properties);
        }

        static IBrush Lit(TemplatedControl control, bool lit) =>
            lit && ReferenceEquals(control.Background, Palette.Panel) ? Palette.PanelHighlight : control.Background;

        // Button, RepeatButton and ToggleButton: a panel with its content in the middle. A ToggleButton that's on has
        // the accent behind it.
        static ControlTheme ButtonTheme(Type type)
        {
            ControlTheme theme = Framed(type, Palette.Panel, new Thickness(18, 8));
            Set(theme, ContentControl.HorizontalContentAlignmentProperty, HorizontalAlignment.Center);
            Set(theme, ContentControl.VerticalContentAlignmentProperty, VerticalAlignment.Center);
            Set(theme, Layoutable.MinHeightProperty, 44.0);
            Set(theme, TemplatedControl.TemplateProperty, new FuncControlTemplate<Button>((button, scope) =>
                Frame(button, Presenter(button, scope), frame =>
                {
                    if (button is ToggleButton { IsChecked: true } && ReferenceEquals(button.Background, Palette.Panel))
                        frame.Background = new SolidColorBrush(Palette.Accent.Color, button.IsPressed ? 0.75 : 0.55);
                    else
                        frame.Background = Lit(button, button.IsPressed || button.IsPointerOver);
                }, Button.IsPressedProperty, ToggleButton.IsCheckedProperty)));
            return theme;
        }

        // CheckBox and RadioButton: a box or a circle with its mark, and the content beside it.
        static ControlTheme CheckTheme(Type type, bool round)
        {
            ControlTheme theme = Framed(type, Brushes.Transparent, new Thickness(6));
            Set(theme, ContentControl.VerticalContentAlignmentProperty, VerticalAlignment.Center);
            Set(theme, TemplatedControl.TemplateProperty, new FuncControlTemplate<ToggleButton>((toggle, scope) =>
            {
                Control mark = round
                    ? new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(6), Background = Palette.Text }
                    : new Polyline
                    {
                        Points = new List<Point> { new(4, 11), new(9, 16), new(18, 6) },
                        Stroke = Palette.Text, StrokeThickness = 3, Width = 22, Height = 22,
                    };
                // Neither on nor off, which a CheckBox with IsThreeState can be.
                var dash = new Border { Width = 12, Height = 3, Background = Palette.Text };
                var box = new Border
                {
                    Width = 26, Height = 26, BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(round ? 13 : Radius),
                    VerticalAlignment = VerticalAlignment.Center, Child = new Panel { Children = { mark, dash } },
                };
                ContentPresenter presenter = Presenter(toggle, scope);
                presenter.Margin = new Thickness(12, 0, 0, 0);
                DockPanel.SetDock(box, Dock.Left);
                return Frame(toggle, new DockPanel { Children = { box, presenter } }, _ =>
                {
                    bool on = toggle.IsChecked == true;
                    mark.IsVisible = on;
                    dash.IsVisible = toggle.IsChecked == null;
                    box.BorderBrush = on ? Palette.Accent : Palette.SubText;
                    box.Background = on && !round ? Palette.Accent : toggle.IsPressed || toggle.IsPointerOver ? Palette.PanelHighlight : Brushes.Transparent;
                }, ToggleButton.IsCheckedProperty, Button.IsPressedProperty);
            }));
            return theme;
        }

        // ToggleSwitch: its content, then the switch, then OnContent or OffContent. ToggleSwitch moves the knob itself
        // when it's dragged, by the two parts' names.
        static ControlTheme SwitchTheme()
        {
            const double Wide = 52, High = 28;
            ControlTheme theme = Framed(typeof(ToggleSwitch), Brushes.Transparent, new Thickness(6));
            Set(theme, ContentControl.VerticalContentAlignmentProperty, VerticalAlignment.Center);
            Set(theme, TemplatedControl.TemplateProperty, new FuncControlTemplate<ToggleSwitch>((toggle, scope) =>
            {
                var knob = new Border { Width = 20, Height = 20, CornerRadius = new CornerRadius(10), Background = Palette.Text };
                var moving = new Panel { Name = "PART_MovingKnobs", Width = High, Height = High, Children = { knob } };
                var canvas = new Canvas { Name = "PART_SwitchKnob", Width = Wide, Height = High, Children = { moving } };
                var track = new Border { Width = Wide, Height = High, CornerRadius = new CornerRadius(High / 2) };
                var both = new Panel { VerticalAlignment = VerticalAlignment.Center, Children = { track, canvas } };
                ContentPresenter on = Word("PART_OnContentPresenter", ToggleSwitch.OnContentProperty, ToggleSwitch.OnContentTemplateProperty);
                ContentPresenter off = Word("PART_OffContentPresenter", ToggleSwitch.OffContentProperty, ToggleSwitch.OffContentTemplateProperty);
                var words = new Panel { Children = { off, on } };
                scope.Register(moving.Name, moving);
                scope.Register(canvas.Name, canvas);
                DockPanel.SetDock(words, Dock.Right);
                DockPanel.SetDock(both, Dock.Right);
                return Frame(toggle, new DockPanel { Children = { words, both, Presenter(toggle, scope) } }, _ =>
                {
                    bool isOn = toggle.IsChecked == true;
                    track.Background = isOn ? Palette.Accent : Palette.PanelHighlight;
                    on.IsVisible = isOn;
                    off.IsVisible = !isOn;
                    Canvas.SetLeft(moving, isOn ? Wide - High : 0);
                }, ToggleButton.IsCheckedProperty);

                ContentPresenter Word(string name, AvaloniaProperty content, AvaloniaProperty template)
                {
                    var word = new ContentPresenter
                    {
                        Name = name, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), Foreground = Palette.SubText,
                    };
                    scope.Register(name, word);
                    word.Bind(ContentPresenter.ContentProperty, toggle.GetObservable(content));
                    word.Bind(ContentPresenter.ContentTemplateProperty, toggle.GetObservable(template));
                    return word;
                }
            }));
            return theme;
        }

        // A slider's bar on one side of its knob: a line along the middle of the room it's given.
        sealed class Line : Control
        {
            public IBrush Fill;
            public bool Vertical;

            public override void Render(DrawingContext context)
            {
                const double Thick = 6;
                // All of it takes the pointer, not only the line.
                context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
                Rect line = Vertical
                    ? new Rect((Bounds.Width - Thick) / 2, 0, Thick, Bounds.Height)
                    : new Rect(0, (Bounds.Height - Thick) / 2, Bounds.Width, Thick);
                if (Fill != null && line.Width > 0 && line.Height > 0)
                    context.FillRectangle(Fill, line, (float)(Thick / 2));
            }
        }

        // Slider: the part up to its value in its Foreground, the rest in its Background, and a round knob, with an
        // accent ring while the slider has the focus. Slider reads the pointer itself (the track ignores the knob's
        // drag, as in Avalonia's own templates).
        static ControlTheme SliderTheme()
        {
            var theme = new ControlTheme(typeof(Slider));
            Set(theme, TemplatedControl.BackgroundProperty, Palette.PanelHighlight);
            Set(theme, TemplatedControl.ForegroundProperty, Palette.Accent);
            // Avalonia's own themes say so too: a Slider takes no focus by itself.
            Set(theme, InputElement.FocusableProperty, true);
            Set(theme, TemplatedControl.TemplateProperty, new FuncControlTemplate<Slider>((slider, scope) =>
            {
                var knob = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(4), Background = Palette.Text };
                Line less = new(), more = new();
                var track = new Track
                {
                    Name = "PART_Track", IgnoreThumbDrag = true,
                    Thumb = new Thumb { Theme = BareThumb, Template = new FuncControlTemplate<Thumb>((_, _) => knob) },
                    DecreaseButton = Side("PART_DecreaseButton", less),
                    IncreaseButton = Side("PART_IncreaseButton", more),
                };
                scope.Register(track.Name, track);
                track.Bind(Track.MinimumProperty, slider.GetObservable(RangeBase.MinimumProperty));
                track.Bind(Track.MaximumProperty, slider.GetObservable(RangeBase.MaximumProperty));
                track.Bind(Track.ValueProperty, slider.GetObservable(RangeBase.ValueProperty));
                track.Bind(Track.OrientationProperty, slider.GetObservable(Slider.OrientationProperty));
                track.Bind(Track.IsDirectionReversedProperty, slider.GetObservable(Slider.IsDirectionReversedProperty));
                return Watch(track, slider, () =>
                {
                    less.Vertical = more.Vertical = slider.Orientation == Orientation.Vertical;
                    less.Fill = slider.Foreground;
                    more.Fill = slider.Background;
                    less.InvalidateVisual();
                    more.InvalidateVisual();
                    knob.BorderBrush = slider.IsFocused ? Palette.Accent : Palette.Text;
                    track.Opacity = slider.IsEffectivelyEnabled ? 1 : 0.4;
                }, InputElement.IsFocusedProperty, InputElement.IsEffectivelyEnabledProperty, Slider.OrientationProperty,
                    TemplatedControl.BackgroundProperty, TemplatedControl.ForegroundProperty);

                RepeatButton Side(string name, Line line)
                {
                    var side = new RepeatButton
                    {
                        Name = name, Focusable = false, Theme = BareRepeatButton,
                        Template = new FuncControlTemplate<RepeatButton>((_, _) => line),
                    };
                    scope.Register(name, side);
                    return side;
                }
            }));
            return theme;
        }

        // An indeterminate ProgressBar's bar, going across again and again while it's shown.
        sealed class Sweep : Control
        {
            const double Seconds = 1.5, Part = 0.35;
            readonly ProgressBar bar;
            bool asked;
            double phase;

            public Sweep(ProgressBar bar)
            {
                this.bar = bar;
                IsHitTestVisible = false;
            }

            protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
            {
                base.OnAttachedToVisualTree(e);
                Ask();
            }

            protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
            {
                base.OnPropertyChanged(change);
                if (change.Property == IsVisibleProperty)
                    Ask();
            }

            void Ask()
            {
                if (asked || !IsVisible || TopLevel.GetTopLevel(this) is not { } window)
                    return;
                asked = true;
                window.RequestAnimationFrame(now =>
                {
                    asked = false;
                    phase = now.TotalSeconds % Seconds / Seconds;
                    InvalidateVisual();
                    Ask();
                });
            }

            public override void Render(DrawingContext context)
            {
                if (bar.Foreground == null)
                    return;
                bool vertical = bar.Orientation == Orientation.Vertical;
                double room = vertical ? Bounds.Height : Bounds.Width, length = room * Part, at = (room + length) * phase - length;
                float radius = (float)(Math.Min(Bounds.Width, Bounds.Height) / 2);
                context.FillRectangle(bar.Foreground, vertical
                    ? new Rect(0, Bounds.Height - at - length, Bounds.Width, length)
                    : new Rect(at, 0, length, Bounds.Height), radius);
            }
        }

        // ProgressBar: its Background with a bar in its Foreground, which ProgressBar sizes itself by its name.
        static ControlTheme ProgressTheme()
        {
            var theme = new ControlTheme(typeof(ProgressBar));
            Set(theme, TemplatedControl.BackgroundProperty, Palette.PanelHighlight);
            Set(theme, TemplatedControl.ForegroundProperty, Palette.Accent);
            Set(theme, TemplatedControl.CornerRadiusProperty, new CornerRadius(Radius));
            Set(theme, TemplatedControl.TemplateProperty, new FuncControlTemplate<ProgressBar>((bar, scope) =>
            {
                var indicator = new Border { Name = "PART_Indicator" };
                scope.Register(indicator.Name, indicator);
                indicator.Bind(Border.BackgroundProperty, bar.GetObservable(TemplatedControl.ForegroundProperty));
                indicator.Bind(Border.CornerRadiusProperty, bar.GetObservable(TemplatedControl.CornerRadiusProperty));
                var sweep = new Sweep(bar);
                var back = new Border { ClipToBounds = true, Child = new Panel { Children = { indicator, sweep } } };
                back.Bind(Border.BackgroundProperty, bar.GetObservable(TemplatedControl.BackgroundProperty));
                back.Bind(Border.CornerRadiusProperty, bar.GetObservable(TemplatedControl.CornerRadiusProperty));
                return Watch(back, bar, () =>
                {
                    bool vertical = bar.Orientation == Orientation.Vertical;
                    indicator.HorizontalAlignment = vertical ? HorizontalAlignment.Stretch : HorizontalAlignment.Left;
                    indicator.VerticalAlignment = vertical ? VerticalAlignment.Bottom : VerticalAlignment.Stretch;
                    back.MinHeight = vertical ? 0 : 8;
                    back.MinWidth = vertical ? 8 : 0;
                    indicator.IsVisible = !bar.IsIndeterminate;
                    sweep.IsVisible = bar.IsIndeterminate;
                }, ProgressBar.OrientationProperty, ProgressBar.IsIndeterminateProperty);
            }));
            return theme;
        }

        static ItemsPresenter Items(ItemsControl control, INameScope scope)
        {
            var presenter = new ItemsPresenter { Name = "PART_ItemsPresenter" };
            scope.Register(presenter.Name, presenter);
            presenter.Bind(ItemsPresenter.ItemsPanelProperty, control.GetObservable(ItemsControl.ItemsPanelProperty));
            return presenter;
        }

        // ListBox: its rows in a ScrollViewer, which follows the focused row.
        static ControlTheme ListTheme()
        {
            ControlTheme theme = Framed(typeof(ListBox), Brushes.Transparent, new Thickness(0));
            Set(theme, TemplatedControl.BorderThicknessProperty, new Thickness(0));
            Set(theme, TemplatedControl.TemplateProperty, new FuncControlTemplate<ListBox>((list, scope) =>
            {
                var viewer = new ScrollViewer { Name = "PART_ScrollViewer", Content = Items(list, scope) };
                scope.Register(viewer.Name, viewer);
                viewer.Bind(ScrollViewer.HorizontalScrollBarVisibilityProperty, list.GetObservable(ScrollViewer.HorizontalScrollBarVisibilityProperty));
                viewer.Bind(ScrollViewer.VerticalScrollBarVisibilityProperty, list.GetObservable(ScrollViewer.VerticalScrollBarVisibilityProperty));
                var frame = new Border { Child = viewer };
                frame.Bind(Border.BackgroundProperty, list.GetObservable(TemplatedControl.BackgroundProperty));
                frame.Bind(Border.BorderBrushProperty, list.GetObservable(TemplatedControl.BorderBrushProperty));
                frame.Bind(Border.BorderThicknessProperty, list.GetObservable(TemplatedControl.BorderThicknessProperty));
                frame.Bind(Border.CornerRadiusProperty, list.GetObservable(TemplatedControl.CornerRadiusProperty));
                frame.Bind(Decorator.PaddingProperty, list.GetObservable(TemplatedControl.PaddingProperty));
                return frame;
            }));
            return theme;
        }

        // A ListBox's row and a ComboBox's: lighter when it's selected, framed when it has the focus.
        static ControlTheme RowTheme(Type type)
        {
            ControlTheme theme = Framed(type, Brushes.Transparent, new Thickness(14, 8));
            Set(theme, ContentControl.VerticalContentAlignmentProperty, VerticalAlignment.Center);
            Set(theme, TemplatedControl.TemplateProperty, new FuncControlTemplate<ListBoxItem>((row, scope) =>
                Frame(row, Presenter(row, scope), frame =>
                {
                    if (ReferenceEquals(row.Background, Brushes.Transparent))
                        frame.Background = row.IsSelected ? Palette.PanelHighlight : row.IsPointerOver ? Palette.Panel : Brushes.Transparent;
                }, ListBoxItem.IsSelectedProperty)));
            return theme;
        }

        // ComboBox: what's selected and an arrow; A opens its rows in a list over the page (PadKeys).
        static ControlTheme ComboTheme()
        {
            ControlTheme theme = Framed(typeof(ComboBox), Palette.Panel, new Thickness(14, 8));
            Set(theme, Layoutable.MinHeightProperty, 44.0);
            Set(theme, ComboBox.VerticalContentAlignmentProperty, VerticalAlignment.Center);
            Set(theme, TemplatedControl.TemplateProperty, new FuncControlTemplate<ComboBox>((combo, scope) =>
            {
                var selected = new ContentPresenter();
                selected.Bind(ContentPresenter.ContentProperty, combo.GetObservable(ComboBox.SelectionBoxItemProperty));
                selected.Bind(ContentPresenter.ContentTemplateProperty, combo.GetObservable(ComboBox.SelectionBoxItemTemplateProperty));
                selected.Bind(Layoutable.VerticalAlignmentProperty, combo.GetObservable(ComboBox.VerticalContentAlignmentProperty));
                selected.Bind(Layoutable.HorizontalAlignmentProperty, combo.GetObservable(ComboBox.HorizontalContentAlignmentProperty));
                var placeholder = new TextBlock { Foreground = Palette.SubText, VerticalAlignment = VerticalAlignment.Center };
                placeholder.Bind(TextBlock.TextProperty, combo.GetObservable(ComboBox.PlaceholderTextProperty));
                Polyline arrow = Arrow();
                arrow.Margin = new Thickness(12, 0, 0, 0);
                DockPanel.SetDock(arrow, Dock.Right);

                var rows = new ScrollViewer { Content = Items(combo, scope) };
                var list = new Border
                {
                    Background = Palette.Panel, BorderBrush = Palette.PanelHighlight, BorderThickness = new Thickness(2),
                    CornerRadius = new CornerRadius(Radius), Child = rows,
                };
                list.Bind(Layoutable.MinWidthProperty, combo.GetObservable(Visual.BoundsProperty, bounds => bounds.Width));
                list.Bind(Layoutable.MaxHeightProperty, combo.GetObservable(ComboBox.MaxDropDownHeightProperty));
                var popup = new Popup
                {
                    Name = "PART_Popup", PlacementTarget = combo, Placement = PlacementMode.Bottom, IsLightDismissEnabled = true, Child = list,
                };
                scope.Register(popup.Name, popup);
                popup.Bind(Popup.IsOpenProperty, combo.GetObservable(ComboBox.IsDropDownOpenProperty));
                popup.Closed += (_, _) => combo.SetCurrentValue(ComboBox.IsDropDownOpenProperty, false);

                var row = new DockPanel { Children = { arrow, new Panel { Children = { placeholder, selected } } } };
                return Frame(combo, new Panel { Children = { row, popup } }, frame =>
                {
                    frame.Background = Lit(combo, combo.IsDropDownOpen || combo.IsPointerOver);
                    placeholder.IsVisible = combo.SelectedIndex < 0;
                }, ComboBox.IsDropDownOpenProperty, SelectingItemsControl.SelectedIndexProperty);
            }));
            return theme;
        }

        // A small arrow pointing down.
        static Polyline Arrow() => new()
        {
            Points = new List<Point> { new(2, 4), new(8, 10), new(14, 4) },
            Stroke = Palette.SubText, StrokeThickness = 2.5, Width = 16, Height = 14, VerticalAlignment = VerticalAlignment.Center,
        };

        // TabControl: its tabs along the side TabStripPlacement names, and the selected tab's content.
        static ControlTheme TabsTheme()
        {
            var theme = new ControlTheme(typeof(TabControl));
            Set(theme, TemplatedControl.PaddingProperty, new Thickness(0, 12, 0, 0));
            Set(theme, TemplatedControl.TemplateProperty, new FuncControlTemplate<TabControl>((tabs, scope) =>
            {
                ItemsPresenter strip = Items(tabs, scope);
                var host = new ContentPresenter { Name = "PART_SelectedContentHost" };
                scope.Register(host.Name, host);
                host.Bind(ContentPresenter.ContentProperty, tabs.GetObservable(TabControl.SelectedContentProperty));
                host.Bind(ContentPresenter.ContentTemplateProperty, tabs.GetObservable(TabControl.SelectedContentTemplateProperty));
                host.Bind(Layoutable.MarginProperty, tabs.GetObservable(TemplatedControl.PaddingProperty));
                host.Bind(ContentPresenter.HorizontalContentAlignmentProperty, tabs.GetObservable(TabControl.HorizontalContentAlignmentProperty));
                host.Bind(ContentPresenter.VerticalContentAlignmentProperty, tabs.GetObservable(TabControl.VerticalContentAlignmentProperty));
                var both = new DockPanel { Children = { strip, host } };
                both.Bind(Panel.BackgroundProperty, tabs.GetObservable(TemplatedControl.BackgroundProperty));
                return Watch(both, tabs, () => DockPanel.SetDock(strip, tabs.TabStripPlacement), TabControl.TabStripPlacementProperty);
            }));
            return theme;
        }

        // A tab: its header, white with an accent line under it when it's the one shown.
        static ControlTheme TabTheme()
        {
            ControlTheme theme = Framed(typeof(TabItem), Brushes.Transparent, new Thickness(14, 6));
            Set(theme, Layoutable.MarginProperty, new Thickness(0, 0, 6, 0));
            Set(theme, TemplatedControl.TemplateProperty, new FuncControlTemplate<TabItem>((tab, scope) =>
            {
                var header = new ContentPresenter { Name = "PART_HeaderPresenter" };
                scope.Register(header.Name, header);
                header.Bind(ContentPresenter.ContentProperty, tab.GetObservable(HeaderedContentControl.HeaderProperty));
                header.Bind(ContentPresenter.ContentTemplateProperty, tab.GetObservable(HeaderedContentControl.HeaderTemplateProperty));
                var line = new Border { Height = 3, CornerRadius = new CornerRadius(1.5), Margin = new Thickness(0, 6, 0, 0) };
                return Frame(tab, new StackPanel { Children = { header, line } }, frame =>
                {
                    line.Background = tab.IsSelected ? Palette.Accent : Brushes.Transparent;
                    header.Foreground = tab.IsSelected ? Palette.Text : Palette.SubText;
                    if (ReferenceEquals(tab.Background, Brushes.Transparent) && tab.IsPointerOver)
                        frame.Background = Palette.Panel;
                }, TabItem.IsSelectedProperty);
            }));
            return theme;
        }

        // Expander: its header as a button with an arrow, and its content while it's open.
        static ControlTheme ExpanderTheme()
        {
            var theme = new ControlTheme(typeof(Expander));
            Set(theme, TemplatedControl.PaddingProperty, new Thickness(FrameThickness + 14, 10));
            Set(theme, TemplatedControl.TemplateProperty, new FuncControlTemplate<Expander>((expander, scope) =>
            {
                var header = new ContentPresenter { Name = "PART_HeaderPresenter", VerticalAlignment = VerticalAlignment.Center };
                scope.Register(header.Name, header);
                header.Bind(ContentPresenter.ContentProperty, expander.GetObservable(HeaderedContentControl.HeaderProperty));
                header.Bind(ContentPresenter.ContentTemplateProperty, expander.GetObservable(HeaderedContentControl.HeaderTemplateProperty));
                Polyline arrow = Arrow();
                arrow.RenderTransformOrigin = RelativePoint.Center;
                DockPanel.SetDock(arrow, Dock.Right);
                var toggle = new ToggleButton
                {
                    Theme = BareToggleButton, Background = Palette.Panel, BorderBrush = Brushes.Transparent,
                    BorderThickness = new Thickness(FrameThickness), CornerRadius = new CornerRadius(Radius), Padding = new Thickness(14, 8),
                    MinHeight = 44, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Content = new DockPanel { Children = { arrow, header } },
                };
                toggle.Template = new FuncControlTemplate<ToggleButton>((button, names) =>
                    Frame(button, Presenter(button, names), frame => frame.Background = Lit(button, button.IsPressed || button.IsPointerOver),
                        Button.IsPressedProperty));
                toggle.Bind(ToggleButton.IsCheckedProperty, expander.GetObservable(Expander.IsExpandedProperty, open => (bool?)open));
                toggle.IsCheckedChanged += (_, _) => expander.SetCurrentValue(Expander.IsExpandedProperty, toggle.IsChecked == true);
                ContentPresenter content = Presenter(expander, scope);
                content.Bind(Layoutable.MarginProperty, expander.GetObservable(TemplatedControl.PaddingProperty));
                content.Bind(Visual.IsVisibleProperty, expander.GetObservable(Expander.IsExpandedProperty));
                var both = new DockPanel { Children = { toggle, content } };
                both.Bind(Panel.BackgroundProperty, expander.GetObservable(TemplatedControl.BackgroundProperty));
                return Watch(both, expander, () =>
                {
                    DockPanel.SetDock(toggle, expander.ExpandDirection switch
                    {
                        ExpandDirection.Up => Dock.Bottom,
                        ExpandDirection.Left => Dock.Right,
                        ExpandDirection.Right => Dock.Left,
                        _ => Dock.Top,
                    });
                    arrow.RenderTransform = expander.IsExpanded ? new ScaleTransform(1, -1) : null;
                }, Expander.ExpandDirectionProperty, Expander.IsExpandedProperty);
            }));
            return theme;
        }

        // TextBox: its text in a panel, or its PlaceholderText while it has none. A USB keyboard types into it; A opens
        // the console's keyboard (PadKeys).
        static ControlTheme TextBoxTheme()
        {
            ControlTheme theme = Framed(typeof(TextBox), Palette.Panel, new Thickness(12, 8));
            Set(theme, Layoutable.MinHeightProperty, 44.0);
            Set(theme, TextBox.CaretBrushProperty, Palette.Text);
            Set(theme, TextBox.SelectionBrushProperty, Palette.Accent);
            Set(theme, TextBox.VerticalContentAlignmentProperty, VerticalAlignment.Center);
            Set(theme, TemplatedControl.TemplateProperty, new FuncControlTemplate<TextBox>((box, scope) =>
            {
                var text = new TextPresenter { Name = "PART_TextPresenter" };
                scope.Register(text.Name, text);
                foreach ((AvaloniaProperty to, AvaloniaProperty from) in new (AvaloniaProperty, AvaloniaProperty)[]
                {
                    (TextPresenter.TextProperty, TextBox.TextProperty), (TextPresenter.CaretIndexProperty, TextBox.CaretIndexProperty),
                    (TextPresenter.SelectionStartProperty, TextBox.SelectionStartProperty), (TextPresenter.SelectionEndProperty, TextBox.SelectionEndProperty),
                    (TextPresenter.PasswordCharProperty, TextBox.PasswordCharProperty), (TextPresenter.RevealPasswordProperty, TextBox.RevealPasswordProperty),
                    (TextPresenter.TextAlignmentProperty, TextBox.TextAlignmentProperty), (TextPresenter.TextWrappingProperty, TextBox.TextWrappingProperty),
                    (TextPresenter.LineHeightProperty, TextBox.LineHeightProperty), (TextPresenter.CaretBrushProperty, TextBox.CaretBrushProperty),
                    (TextPresenter.SelectionBrushProperty, TextBox.SelectionBrushProperty),
                    (TextPresenter.SelectionForegroundBrushProperty, TextBox.SelectionForegroundBrushProperty),
                    (TextPresenter.CaretBlinkIntervalProperty, TextBox.CaretBlinkIntervalProperty),
                })
                    text.Bind(to, box.GetObservable(from));
                var viewer = new ScrollViewer
                {
                    Name = "PART_ScrollViewer", Content = text, Background = null,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
                };
                scope.Register(viewer.Name, viewer);
                StickScroll.SetIsEnabled(viewer, false);
                var placeholder = new TextBlock { Foreground = Palette.SubText, IsHitTestVisible = false };
                placeholder.Bind(TextBlock.TextProperty, box.GetObservable(TextBox.PlaceholderTextProperty));
                var both = new Panel { Children = { placeholder, viewer } };
                both.Bind(Layoutable.VerticalAlignmentProperty, box.GetObservable(TextBox.VerticalContentAlignmentProperty));
                return Frame(box, both, _ => placeholder.IsVisible = string.IsNullOrEmpty(box.Text), TextBox.TextProperty);
            }));
            return theme;
        }

        // HeaderedContentControl: its header in the dimmer text, over its content.
        static ControlTheme HeaderedTheme()
        {
            var theme = new ControlTheme(typeof(HeaderedContentControl));
            Set(theme, TemplatedControl.TemplateProperty, new FuncControlTemplate<HeaderedContentControl>((control, scope) =>
            {
                var header = new ContentPresenter { Name = "PART_HeaderPresenter", Foreground = Palette.SubText, Margin = new Thickness(0, 0, 0, 6) };
                scope.Register(header.Name, header);
                header.Bind(ContentPresenter.ContentProperty, control.GetObservable(HeaderedContentControl.HeaderProperty));
                header.Bind(ContentPresenter.ContentTemplateProperty, control.GetObservable(HeaderedContentControl.HeaderTemplateProperty));
                ContentPresenter content = Presenter(control, scope);
                content.Bind(ContentPresenter.PaddingProperty, control.GetObservable(TemplatedControl.PaddingProperty));
                DockPanel.SetDock(header, Dock.Top);
                var both = new DockPanel { Children = { header, content } };
                both.Bind(Panel.BackgroundProperty, control.GetObservable(TemplatedControl.BackgroundProperty));
                return both;
            }));
            return theme;
        }

        // Separator: a thin line.
        static ControlTheme SeparatorTheme()
        {
            var theme = new ControlTheme(typeof(Separator));
            Set(theme, TemplatedControl.BackgroundProperty, Palette.PanelHighlight);
            Set(theme, Layoutable.HeightProperty, 2.0);
            Set(theme, Layoutable.MarginProperty, new Thickness(0, 8));
            Set(theme, TemplatedControl.TemplateProperty, new FuncControlTemplate<Separator>((separator, _) =>
            {
                var line = new Border();
                line.Bind(Border.BackgroundProperty, separator.GetObservable(TemplatedControl.BackgroundProperty));
                return line;
            }));
            return theme;
        }
    }
}
