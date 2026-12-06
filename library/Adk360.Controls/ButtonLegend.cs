// The controller's buttons as the kit draws them, and the legend of what they do, at the foot of a page.
//
// - ButtonGlyph draws a button: A, B, X and Y as their coloured faces, the shoulders, triggers, START and BACK as
//   labelled grey shapes (Silverdash360's ButtonLegend). The faces are flat, not shaded: a radial gradient would be a
//   GPU shader of its own that hasn't been run on the console. It stands in for the Xbox runtime's
//   GamePadButtonToImageSourceConverter.
// - ButtonLegend is a row of buttons and what each does. Its Text is items three spaces apart, each the buttons and
//   then what they do: "A play   START details   LB RB sections" (Silverdash's form).
// - With FollowsFocus, it shows what the focused control says instead, as the Xbox runtime's Legend does: the
//   AButtonText, BButtonText, XButtonText and YButtonText attached properties of the focused control, or of the
//   nearest control above it that has them (they're inherited down the tree), and MoreText for other buttons in the
//   Text form ("LB RB sections"). An empty or missing text hides that button. Unlike the runtime's, any control can
//   carry them.
using System;
using System.Collections.Generic;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Adk360.Input;

namespace Adk360.Controls
{
    public static class ButtonGlyph
    {
        static readonly string[] names = { "A", "B", "X", "Y", "LB", "RB", "LT", "RT", "START", "BACK" };

        public static readonly Color AColor = Color.FromRgb(0x6D, 0xB3, 0x3F);
        public static readonly Color BColor = Color.FromRgb(0xE0, 0x3A, 0x3E);
        public static readonly Color XColor = Color.FromRgb(0x3A, 0x7F, 0xDB);
        public static readonly Color YColor = Color.FromRgb(0xF2, 0xB7, 0x05);
        static readonly IBrush shapeFill = new SolidColorBrush(Color.FromRgb(0x4A, 0x55, 0x62));

        // Whether a word names a button the kit draws: A, B, X, Y, LB, RB, LT, RT, START or BACK.
        public static bool IsButton(string word) => Array.IndexOf(names, word) >= 0;

        public static string NameOf(GamePadButton button) => button switch
        {
            GamePadButton.LeftShoulder => "LB",
            GamePadButton.RightShoulder => "RB",
            GamePadButton.Start => "START",
            GamePadButton.Back => "BACK",
            _ => button.ToString(),
        };

        public static Control Make(GamePadButton button, double size = 22) => Make(NameOf(button), size);

        // A button by its name (IsButton), size pixels high.
        public static Control Make(string button, double size = 22) => button switch
        {
            "A" => Face("A", AColor, size),
            "B" => Face("B", BColor, size),
            "X" => Face("X", XColor, size),
            "Y" => Face("Y", YColor, size),
            "LB" or "RB" => Shape(button, new CornerRadius(size * 0.36, size * 0.36, size * 0.14, size * 0.14), size * 1.45, size),
            "LT" or "RT" => Shape(button, new CornerRadius(size * 0.14, size * 0.14, size * 0.4, size * 0.4), size * 1.27, size),
            _ => Shape(button, new CornerRadius(size / 2), 0, size),
        };

        // A face button: a coloured disc with its letter.
        static Control Face(string letter, Color color, double size)
        {
            var text = Palette.TextBlock(letter, size * 0.6, Brushes.White);
            text.FontWeight = FontWeight.Bold;
            text.HorizontalAlignment = HorizontalAlignment.Center;
            text.VerticalAlignment = VerticalAlignment.Center;
            return new Panel
            {
                Width = size,
                Height = size,
                VerticalAlignment = VerticalAlignment.Center,
                Children = { new Ellipse { Fill = new SolidColorBrush(color) }, text },
            };
        }

        // A shoulder, trigger, START or BACK: a grey shape with its name.
        static Control Shape(string name, CornerRadius corners, double width, double size)
        {
            var text = Palette.TextBlock(name, size * 0.5, Brushes.White);
            text.FontWeight = FontWeight.Bold;
            text.HorizontalAlignment = HorizontalAlignment.Center;
            text.VerticalAlignment = VerticalAlignment.Center;
            var shape = new Border
            {
                Height = size - 2,
                CornerRadius = corners,
                Background = shapeFill,
                Padding = new Thickness(size * 0.32, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = text,
            };
            if (width > 0)
                shape.Width = width;
            return shape;
        }
    }

    public sealed class ButtonLegend : StackPanel
    {
        public static readonly AttachedProperty<string> AButtonTextProperty =
            AvaloniaProperty.RegisterAttached<ButtonLegend, Control, string>("AButtonText", inherits: true);
        public static readonly AttachedProperty<string> BButtonTextProperty =
            AvaloniaProperty.RegisterAttached<ButtonLegend, Control, string>("BButtonText", inherits: true);
        public static readonly AttachedProperty<string> XButtonTextProperty =
            AvaloniaProperty.RegisterAttached<ButtonLegend, Control, string>("XButtonText", inherits: true);
        public static readonly AttachedProperty<string> YButtonTextProperty =
            AvaloniaProperty.RegisterAttached<ButtonLegend, Control, string>("YButtonText", inherits: true);
        public static readonly AttachedProperty<string> MoreTextProperty =
            AvaloniaProperty.RegisterAttached<ButtonLegend, Control, string>("MoreText", inherits: true);

        public static string GetAButtonText(Control c) => c.GetValue(AButtonTextProperty);
        public static void SetAButtonText(Control c, string value) => c.SetValue(AButtonTextProperty, value);
        public static string GetBButtonText(Control c) => c.GetValue(BButtonTextProperty);
        public static void SetBButtonText(Control c, string value) => c.SetValue(BButtonTextProperty, value);
        public static string GetXButtonText(Control c) => c.GetValue(XButtonTextProperty);
        public static void SetXButtonText(Control c, string value) => c.SetValue(XButtonTextProperty, value);
        public static string GetYButtonText(Control c) => c.GetValue(YButtonTextProperty);
        public static void SetYButtonText(Control c, string value) => c.SetValue(YButtonTextProperty, value);
        public static string GetMoreText(Control c) => c.GetValue(MoreTextProperty);
        public static void SetMoreText(Control c, string value) => c.SetValue(MoreTextProperty, value);

        const string ItemGap = "   ";

        // The legends following focus, told when a legend text changes anywhere.
        static readonly List<WeakReference<ButtonLegend>> followers = new();

        static ButtonLegend()
        {
            foreach (var property in new[] { AButtonTextProperty, BButtonTextProperty, XButtonTextProperty, YButtonTextProperty, MoreTextProperty })
                property.Changed.AddClassHandler<Control>((_, _) => RefreshFollowers());
        }

        string text = "";
        bool followsFocus;
        TopLevel top;
        Control focused;

        public ButtonLegend()
        {
            Orientation = Orientation.Horizontal;
            VerticalAlignment = VerticalAlignment.Center;
        }

        public double GlyphSize { get; set; } = 22;
        public double FontSize { get; set; } = 18;
        public IBrush Foreground { get; set; } = Palette.SubText;

        public string Text
        {
            get => text;
            set
            {
                text = value ?? "";
                Build();
            }
        }

        // Shows what the focused control's legend texts say, as they change and as focus moves.
        public bool FollowsFocus
        {
            get => followsFocus;
            set
            {
                if (followsFocus == value)
                    return;
                followsFocus = value;
                if (value)
                    followers.Add(new WeakReference<ButtonLegend>(this));
                else
                    followers.RemoveAll(w => !w.TryGetTarget(out var l) || l == this);
                Attach();
            }
        }

        // The Text it shows for a control: its A, B, X and Y texts, then its MoreText.
        public static string TextFor(Control control)
        {
            if (control == null)
                return "";
            var items = new StringBuilder();
            void Add(string buttons, string what)
            {
                if (string.IsNullOrWhiteSpace(what))
                    return;
                if (items.Length > 0)
                    items.Append(ItemGap);
                items.Append(buttons).Append(' ').Append(what.Trim());
            }
            Add("A", GetAButtonText(control));
            Add("B", GetBButtonText(control));
            Add("X", GetXButtonText(control));
            Add("Y", GetYButtonText(control));
            string more = GetMoreText(control);
            if (!string.IsNullOrWhiteSpace(more))
            {
                if (items.Length > 0)
                    items.Append(ItemGap);
                items.Append(more.Trim());
            }
            return items.ToString();
        }

        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            Attach();
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnDetachedFromVisualTree(e);
            top?.RemoveHandler(GotFocusEvent, OnFocusMoved);
            top = null;
        }

        void Attach()
        {
            top?.RemoveHandler(GotFocusEvent, OnFocusMoved);
            top = null;
            if (!followsFocus)
                return;
            top = TopLevel.GetTopLevel(this);
            if (top == null)
                return;
            top.AddHandler(GotFocusEvent, OnFocusMoved, RoutingStrategies.Bubble, handledEventsToo: true);
            focused = top.FocusManager?.GetFocusedElement() as Control;
            Text = TextFor(focused);
        }

        void OnFocusMoved(object sender, RoutedEventArgs e)
        {
            focused = e.Source as Control;
            Text = TextFor(focused);
        }

        static void RefreshFollowers()
        {
            followers.RemoveAll(w => !w.TryGetTarget(out _));
            foreach (var weak in followers)
                if (weak.TryGetTarget(out var legend) && legend.top != null)
                    legend.Text = TextFor(legend.focused);
        }

        void Build()
        {
            Children.Clear();
            foreach (string item in text.Split(ItemGap, StringSplitOptions.RemoveEmptyEntries))
            {
                string[] words = item.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                double gap = Children.Count == 0 ? 0 : GlyphSize;
                int i = 0;
                while (i < words.Length && ButtonGlyph.IsButton(words[i]))
                {
                    Control glyph = ButtonGlyph.Make(words[i], GlyphSize);
                    glyph.Margin = new Thickness(gap, 0, 0, 0);
                    Children.Add(glyph);
                    gap = GlyphSize * 0.18;
                    i++;
                }
                string label = string.Join(" ", words, i, words.Length - i);
                if (label.Length > 0)
                {
                    var what = Palette.TextBlock(label, FontSize, Foreground);
                    what.VerticalAlignment = VerticalAlignment.Center;
                    what.Margin = new Thickness(i > 0 ? GlyphSize * 0.32 : gap, 0, 0, 0);
                    Children.Add(what);
                }
            }
        }
    }
}
