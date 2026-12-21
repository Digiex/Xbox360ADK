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
// - The buttons are drawn as the device last pressed has them (LastInput): a USB keyboard's keys, or the media remote's
//   buttons. The text always names the controller's. Where a control takes some keys itself, as OnScreenKeyboard does
//   Enter and Backspace, its Keys attached property says which key does what instead.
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
using Adk360.Platform;

namespace Adk360.Controls
{
    /// <summary>
    /// Draws the controller's buttons: A, B, X and Y as their coloured faces, and the shoulders, triggers, START and
    /// BACK as labelled grey shapes; and the keys of a USB keyboard and the buttons of a remote that do the
    /// same. <see cref="ButtonLegend"/> uses it; an app can put a glyph anywhere.
    /// </summary>
    public static class ButtonGlyph
    {
        static readonly string[] names = { "A", "B", "X", "Y", "LB", "RB", "LT", "RT", "START", "BACK", "LEFT", "RIGHT", "UP", "DOWN" };

        /// <summary>
        /// The colour of the A button's face (green).
        /// </summary>
        public static readonly Color AColor = Color.FromRgb(0x6D, 0xB3, 0x3F);
        /// <summary>
        /// The colour of the B button's face (red).
        /// </summary>
        public static readonly Color BColor = Color.FromRgb(0xE0, 0x3A, 0x3E);
        /// <summary>
        /// The colour of the X button's face (blue).
        /// </summary>
        public static readonly Color XColor = Color.FromRgb(0x3A, 0x7F, 0xDB);
        /// <summary>
        /// The colour of the Y button's face (yellow).
        /// </summary>
        public static readonly Color YColor = Color.FromRgb(0xF2, 0xB7, 0x05);
        static readonly IBrush shapeFill = new SolidColorBrush(Color.FromRgb(0x4A, 0x55, 0x62));
        // A keyboard's key: light, with its front edge darker, so it isn't taken for a button.
        static readonly IBrush keyFill = new SolidColorBrush(Color.FromRgb(0xE4, 0xE8, 0xEC));
        static readonly IBrush keyEdge = new SolidColorBrush(Color.FromRgb(0x9A, 0xA3, 0xAD));
        static readonly IBrush keyText = new SolidColorBrush(Color.FromRgb(0x1E, 0x25, 0x2D));

        /// <summary>
        /// Whether a word names a button the kit draws: A, B, X, Y, LB, RB, LT, RT, START, BACK, or LEFT, RIGHT, UP and
        /// DOWN for the D-pad.
        /// </summary>
        public static bool IsButton(string word) => Array.IndexOf(names, word) >= 0;

        // Does what the button drawn does, for a click on it (a PC's).
        internal static void Press(string name)
        {
            if (name is "LT" or "RT")
            {
                XboxApp.PullTrigger(name == "LT" ? GamePadSide.Left : GamePadSide.Right);
                return;
            }
            foreach (GamePadButton button in Enum.GetValues<GamePadButton>())
            {
                if (NameOf(button) == name)
                {
                    XboxApp.PressButton(button);
                    return;
                }
            }
        }

        /// <summary>
        /// Gets the name the kit draws a button by: "LB", "RB", "START" and "BACK" for the shoulders, START and BACK,
        /// "LEFT", "RIGHT", "UP" and "DOWN" for the D-pad, and the <see cref="GamePadButton"/> value's name for the
        /// others ("A", "B" and so on).
        /// </summary>
        public static string NameOf(GamePadButton button) => button switch
        {
            GamePadButton.LeftShoulder => "LB",
            GamePadButton.RightShoulder => "RB",
            GamePadButton.Start => "START",
            GamePadButton.Back => "BACK",
            GamePadButton.DPadLeft => "LEFT",
            GamePadButton.DPadRight => "RIGHT",
            GamePadButton.DPadUp => "UP",
            GamePadButton.DPadDown => "DOWN",
            _ => button.ToString(),
        };

        /// <summary>
        /// Gets the name of what does a button's work on a device, for a sentence such as "Press A to pick another":
        /// "Enter" on a keyboard and "OK" on the media remote for A.
        /// </summary>
        public static string NameOf(GamePadButton button, InputDevice device) => device switch
        {
            InputDevice.Keyboard => KeyOf(NameOf(button)),
            InputDevice.Remote or InputDevice.XboxRemote or InputDevice.MediaCenterRemote => RemoteOf(NameOf(button), device),
            _ => NameOf(button),
        };

        // The keys as Adk360.Platform's Keystrokes.cs has them act (KeystrokeInput.Acts).
        static string KeyOf(string button) => button switch
        {
            "A" => "Enter", "B" => "Esc", "X" => "F1", "Y" => "F2", "LB" => "F3", "RB" => "F4", "START" => "F5", "BACK" => "F6",
            "LeftStick" => "F7", "RightStick" => "F8", "LT" => "Page Up", "RT" => "Page Down",
            _ => button,
        };

        // A remote's buttons (KeystrokeInput.Command): the ones both kinds have. Only X and Y differ: a Media Center remote
        // has no such buttons, and the console takes its channel down and Guide for them.
        static string RemoteOf(string button, InputDevice device) => button switch
        {
            "A" => "OK", "B" => "Back", "LB" => "Previous", "RB" => "Next", "START" => "Info", "BACK" => "DVD Menu",
            "LT" => "Rewind", "RT" => "Fast forward",
            "X" or "Y" when device != InputDevice.XboxRemote =>
                (device == InputDevice.Remote ? button + " / " : "") + (button == "X" ? "CH -" : "Guide"),
            _ => button,
        };

        /// <summary>
        /// Makes a button's glyph.
        /// </summary>
        /// <param name="button">The button.</param>
        /// <param name="size">The glyph's height, in pixels.</param>
        /// <returns>A control that draws the button.</returns>
        public static Control Make(GamePadButton button, double size = 22) => Make(NameOf(button), size);

        /// <summary>
        /// Makes a button's glyph by the button's name (see <see cref="IsButton"/>). Any other name is drawn as a
        /// grey shape with the name on it.
        /// </summary>
        /// <param name="button">The button's name: A, B, X, Y, LB, RB, LT, RT, START, BACK, LEFT, RIGHT, UP or DOWN.</param>
        /// <param name="size">The glyph's height, in pixels.</param>
        /// <returns>A control that draws the button.</returns>
        public static Control Make(string button, double size = 22) => button switch
        {
            "A" => Face("A", AColor, size),
            "B" => Face("B", BColor, size),
            "X" => Face("X", XColor, size),
            "Y" => Face("Y", YColor, size),
            "LB" or "RB" => Shape(button, new CornerRadius(size * 0.36, size * 0.36, size * 0.14, size * 0.14), size * 1.45, size),
            "LT" or "RT" => Shape(button, new CornerRadius(size * 0.14, size * 0.14, size * 0.4, size * 0.4), size * 1.27, size),
            "LEFT" or "RIGHT" or "UP" or "DOWN" => Shape(Mark(button, size, Brushes.White), new CornerRadius(size * 0.2), size - 2, size),
            _ => Shape(button, new CornerRadius(size / 2), 0, size),
        };

        /// <summary>
        /// Makes the glyph of what does a button's work on a device: the button itself on a controller, a key of a USB
        /// keyboard, or a button of the media remote. It doesn't change with <see cref="LastInput.Device"/>;
        /// <see cref="ButtonLegend"/>'s do.
        /// </summary>
        /// <param name="button">The button's name (see <see cref="IsButton"/>).</param>
        /// <param name="device">The device to draw it for, such as <see cref="LastInput.Device"/>.</param>
        /// <param name="size">The glyph's height, in pixels.</param>
        /// <returns>A control that draws the key or the button.</returns>
        public static Control Make(string button, InputDevice device, double size = 22) => device switch
        {
            InputDevice.Keyboard => MakeKey(KeyOf(button), size),
            InputDevice.Remote or InputDevice.XboxRemote or InputDevice.MediaCenterRemote => MakeRemote(button, device, size),
            _ => Make(button, size),
        };

        static Control MakeRemote(string button, InputDevice device, double size)
        {
            switch (button)
            {
                case "LEFT" or "RIGHT" or "UP" or "DOWN":
                    return Make(button, size);
                case "LB" or "RB" or "LT" or "RT":
                    return Shape(Mark(button, size, Brushes.White), new CornerRadius(size / 2), size * 1.45, size);
                case "X" or "Y" when device == InputDevice.XboxRemote:
                    return Make(button, size);
                case "X" or "Y" when device == InputDevice.Remote:
                    // Either kind of remote: both ways, until a press tells.
                    Control other = MakeRemote(button, InputDevice.MediaCenterRemote, size);
                    other.Margin = new Thickness(size * 0.14, 0, 0, 0);
                    return new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        VerticalAlignment = VerticalAlignment.Center,
                        Children = { Make(button, size), other },
                    };
                default:
                    return Shape(RemoteOf(button, device), new CornerRadius(size / 2), 0, size);
            }
        }

        /// <summary>
        /// Makes a keyboard's key: a light keycap with the key's name, or an arrow for LEFT, RIGHT, UP and DOWN.
        /// </summary>
        /// <param name="key">What's on the key, such as "F1" or "Backspace".</param>
        /// <param name="size">The key's height, in pixels.</param>
        /// <returns>A control that draws the key.</returns>
        public static Control MakeKey(string key, double size = 22)
        {
            Control on = Mark(key, size, keyText);
            if (on == null)
            {
                var text = Palette.TextBlock(key, size * 0.55, keyText);
                text.FontWeight = FontWeight.Bold;
                text.HorizontalAlignment = HorizontalAlignment.Center;
                text.VerticalAlignment = VerticalAlignment.Center;
                on = text;
            }
            // The edge is a darker cap under the key's top, both plain round rectangles.
            return new Border
            {
                Height = size,
                MinWidth = size,
                CornerRadius = new CornerRadius(size * 0.2),
                Background = keyEdge,
                VerticalAlignment = VerticalAlignment.Center,
                Child = new Border
                {
                    CornerRadius = new CornerRadius(size * 0.2),
                    Background = keyFill,
                    Margin = new Thickness(0, 0, 0, Math.Max(2, Math.Round(size * 0.1))),
                    Padding = new Thickness(size * 0.28, 0),
                    Child = on,
                },
            };
        }

        // An arrow, or the marks of a remote's Previous, Next, Rewind and Fast forward; null for a name that's written out.
        static Control Mark(string name, double size, IBrush brush)
        {
            // In a box 10 by 10.
            string shape = name switch
            {
                "LEFT" => "M8,0 L8,10 L1,5 Z",
                "RIGHT" => "M2,0 L2,10 L9,5 Z",
                "UP" => "M0,8 L10,8 L5,1 Z",
                "DOWN" => "M0,2 L10,2 L5,9 Z",
                "LB" => "M0,0 L2,0 L2,10 L0,10 Z M10,0 L10,10 L2,5 Z",
                "RB" => "M8,0 L10,0 L10,10 L8,10 Z M0,0 L0,10 L8,5 Z",
                "LT" => "M5,0 L5,10 L0,5 Z M10,0 L10,10 L5,5 Z",
                "RT" => "M0,0 L0,10 L5,5 Z M5,0 L5,10 L10,5 Z",
                _ => null,
            };
            if (shape == null)
                return null;
            double side = size * 0.44;
            Geometry geometry = Geometry.Parse(shape);
            geometry.Transform = new ScaleTransform(side / 10, side / 10);
            return new Avalonia.Controls.Shapes.Path
            {
                Data = geometry,
                Fill = brush,
                Width = side,
                Height = side,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
        }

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
            return Shape(text, corners, width, size);
        }

        static Control Shape(Control on, CornerRadius corners, double width, double size)
        {
            var shape = new Border
            {
                Height = size - 2,
                CornerRadius = corners,
                Background = shapeFill,
                Padding = new Thickness(width > 0 && on is not TextBlock ? 0 : size * 0.32, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = on,
            };
            if (width > 0)
                shape.Width = width;
            return shape;
        }
    }

    /// <summary>
    /// A row of controller buttons and what they do, at the foot of a page. Set <see cref="Text"/> to items three
    /// spaces apart, each the buttons and then what they do: <c>"A play   START details   LB RB sections"</c>.
    /// </summary>
    /// <remarks>
    /// With <see cref="FollowsFocus"/>, the legend shows what the focused control says instead: the
    /// <c>AButtonText</c>, <c>BButtonText</c>, <c>XButtonText</c> and <c>YButtonText</c> attached properties of the
    /// focused control, or of the nearest control above it that has them (they're inherited down the tree), and
    /// <c>MoreText</c> for other buttons in the <see cref="Text"/> form (<c>"LB RB sections"</c>). An empty or
    /// missing text hides that button. Any control can carry them.
    /// <para>The buttons are drawn as the device last pressed has them (<see cref="LastInput.Device"/>), and drawn again
    /// as the user picks up another: "A play" is a green A, a keyboard's Enter key or the media remote's OK. The text
    /// always names the controller's buttons. A control that takes some keys itself says so with <c>Keys</c>.</para>
    /// </remarks>
    public sealed class ButtonLegend : StackPanel
    {
        /// <summary>
        /// Defines the <c>AButtonText</c> attached property: what A does on a control and the controls in it.
        /// </summary>
        public static readonly AttachedProperty<string> AButtonTextProperty =
            AvaloniaProperty.RegisterAttached<ButtonLegend, Control, string>("AButtonText", inherits: true);
        /// <summary>
        /// Defines the <c>BButtonText</c> attached property: what B does on a control and the controls in it.
        /// </summary>
        public static readonly AttachedProperty<string> BButtonTextProperty =
            AvaloniaProperty.RegisterAttached<ButtonLegend, Control, string>("BButtonText", inherits: true);
        /// <summary>
        /// Defines the <c>XButtonText</c> attached property: what X does on a control and the controls in it.
        /// </summary>
        public static readonly AttachedProperty<string> XButtonTextProperty =
            AvaloniaProperty.RegisterAttached<ButtonLegend, Control, string>("XButtonText", inherits: true);
        /// <summary>
        /// Defines the <c>YButtonText</c> attached property: what Y does on a control and the controls in it.
        /// </summary>
        public static readonly AttachedProperty<string> YButtonTextProperty =
            AvaloniaProperty.RegisterAttached<ButtonLegend, Control, string>("YButtonText", inherits: true);
        /// <summary>
        /// Defines the <c>MoreText</c> attached property: what other buttons do on a control and the controls in it,
        /// in the <see cref="Text"/> form (<c>"LB RB sections"</c>).
        /// </summary>
        public static readonly AttachedProperty<string> MoreTextProperty =
            AvaloniaProperty.RegisterAttached<ButtonLegend, Control, string>("MoreText", inherits: true);

        /// <summary>
        /// Gets what A does on a control, set on it or on a control above it; <c>null</c> when none says.
        /// </summary>
        public static string GetAButtonText(Control c) => c.GetValue(AButtonTextProperty);
        /// <summary>
        /// Sets what A does on a control and the controls in it; <c>null</c> or empty hides A in the legend.
        /// </summary>
        public static void SetAButtonText(Control c, string value) => c.SetValue(AButtonTextProperty, value);
        /// <summary>
        /// Gets what B does on a control, set on it or on a control above it; <c>null</c> when none says.
        /// </summary>
        public static string GetBButtonText(Control c) => c.GetValue(BButtonTextProperty);
        /// <summary>
        /// Sets what B does on a control and the controls in it; <c>null</c> or empty hides B in the legend.
        /// </summary>
        public static void SetBButtonText(Control c, string value) => c.SetValue(BButtonTextProperty, value);
        /// <summary>
        /// Gets what X does on a control, set on it or on a control above it; <c>null</c> when none says.
        /// </summary>
        public static string GetXButtonText(Control c) => c.GetValue(XButtonTextProperty);
        /// <summary>
        /// Sets what X does on a control and the controls in it; <c>null</c> or empty hides X in the legend.
        /// </summary>
        public static void SetXButtonText(Control c, string value) => c.SetValue(XButtonTextProperty, value);
        /// <summary>
        /// Gets what Y does on a control, set on it or on a control above it; <c>null</c> when none says.
        /// </summary>
        public static string GetYButtonText(Control c) => c.GetValue(YButtonTextProperty);
        /// <summary>
        /// Sets what Y does on a control and the controls in it; <c>null</c> or empty hides Y in the legend.
        /// </summary>
        public static void SetYButtonText(Control c, string value) => c.SetValue(YButtonTextProperty, value);
        /// <summary>
        /// Gets what other buttons do on a control, set on it or on a control above it; <c>null</c> when none says.
        /// </summary>
        public static string GetMoreText(Control c) => c.GetValue(MoreTextProperty);
        /// <summary>
        /// Sets what other buttons do on a control and the controls in it, in the <see cref="Text"/> form
        /// (<c>"LB RB sections"</c>).
        /// </summary>
        public static void SetMoreText(Control c, string value) => c.SetValue(MoreTextProperty, value);

        /// <summary>
        /// Defines the <c>Keys</c> attached property: the keys that do a button's work on a control and the controls in
        /// it, where they aren't the usual ones, such as <c>"X=Backspace A="</c>: each a button, "=" and what's on the
        /// key, or nothing for a button no key does, which hides it. Set on a legend, or with
        /// <see cref="FollowsFocus"/> on the controls it follows.
        /// </summary>
        public static readonly AttachedProperty<string> KeysProperty =
            AvaloniaProperty.RegisterAttached<ButtonLegend, Control, string>("Keys", inherits: true);
        /// <summary>
        /// Gets the keys that do a button's work on a control where they aren't the usual ones; <c>null</c> when none says.
        /// </summary>
        public static string GetKeys(Control c) => c.GetValue(KeysProperty);
        /// <summary>
        /// Sets the keys that do a button's work on a control and the controls in it, such as <c>"X=Backspace A="</c>.
        /// </summary>
        public static void SetKeys(Control c, string value) => c.SetValue(KeysProperty, value);

        const string ItemGap = "   ";

        // The legends following focus, told when a legend text changes anywhere.
        static readonly List<WeakReference<ButtonLegend>> followers = new();

        static ButtonLegend()
        {
            foreach (var property in new[] { AButtonTextProperty, BButtonTextProperty, XButtonTextProperty, YButtonTextProperty, MoreTextProperty })
                property.Changed.AddClassHandler<Control>((_, _) => RefreshFollowers());
            KeysProperty.Changed.AddClassHandler<Control>((control, _) =>
            {
                RefreshFollowers();
                (control as ButtonLegend)?.Redraw();
            });
        }

        string text = "";
        bool followsFocus;
        TopLevel top;
        Control focused;
        // What the items made so far were drawn for.
        InputDevice device = LastInput.Device;
        string keys;

        /// <summary>
        /// Creates an empty legend.
        /// </summary>
        public ButtonLegend()
        {
            Orientation = Orientation.Horizontal;
            VerticalAlignment = VerticalAlignment.Center;
        }

        /// <summary>
        /// The buttons' height, in pixels; also the space between items. The default is 22. Changing it makes the
        /// legend's items again.
        /// </summary>
        public double GlyphSize
        {
            get => glyphSize;
            set { if (glyphSize != value) { glyphSize = value; Rebuild(); } }
        }
        /// <summary>
        /// The size of the text saying what the buttons do, in pixels. The default is 18. Changing it makes the
        /// legend's items again.
        /// </summary>
        public double FontSize
        {
            get => fontSize;
            set { if (fontSize != value) { fontSize = value; Rebuild(); } }
        }
        /// <summary>
        /// The brush of the text saying what the buttons do. The default is <see cref="Palette.SubText"/>. Changing it
        /// makes the legend's items again.
        /// </summary>
        public IBrush Foreground
        {
            get => foreground;
            set { if (foreground != value) { foreground = value; Rebuild(); } }
        }

        double glyphSize = 22, fontSize = 18;
        IBrush foreground = Palette.SubText;

        string KeysNow => (followsFocus ? focused : this)?.GetValue(KeysProperty);

        // Draws the items again if they were for another device, or for other keys.
        void Redraw()
        {
            string now = KeysNow;
            if (device == LastInput.Device && (keys == now || device != InputDevice.Keyboard))
                return;
            Rebuild();
        }

        // The items made so far were made at the old size or brush: they're made again.
        void Rebuild()
        {
            if (items.Count == 0)
                return;
            items.Clear();
            Children.Clear();
            Build();
        }

        /// <summary>
        /// What the legend shows: items three spaces apart, each the buttons (A, B, X, Y, LB, RB, LT, RT, START, BACK)
        /// and then what they do, such as <c>"A play   START details   LB RB sections"</c>. With
        /// <see cref="FollowsFocus"/> the legend sets it from the focused control.
        /// </summary>
        public string Text
        {
            get => text;
            set
            {
                // Built only when it changes: building it makes new glyphs and text blocks, which are measured, shaped
                // and drawn again.
                value ??= "";
                if (value == text && Children.Count > 0)
                {
                    Redraw();
                    return;
                }
                text = value;
                Build();
            }
        }

        /// <summary>
        /// Shows what the focused control's legend texts say, as they change and as focus moves.
        /// </summary>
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

        /// <summary>
        /// Gets the <see cref="Text"/> a legend following focus shows for a control: its A, B, X and Y texts, then its
        /// <c>MoreText</c>. Empty for <c>null</c>.
        /// </summary>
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

        /// <inheritdoc/>
        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            LastInput.DeviceChanged += Redraw;
            Attach();
            Redraw();
        }

        /// <inheritdoc/>
        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnDetachedFromVisualTree(e);
            LastInput.DeviceChanged -= Redraw;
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

        // The items built so far, each a row of its glyphs and label, by its text ("A details"). An item that comes
        // back (the selection moving between kinds of tiles changes the legend on each step) is shown again rather than
        // built anew: a new one is new text blocks to measure and shape, and new drawings the compositor takes in.
        readonly Dictionary<string, StackPanel> items = new();
        const int MaxItems = 32;

        void Build()
        {
            string[] wanted = text.Split(ItemGap, StringSplitOptions.RemoveEmptyEntries);
            string keysNow = KeysNow;
            if (items.Count + wanted.Length > MaxItems || device != LastInput.Device || keys != keysNow)
            {
                (device, keys) = (LastInput.Device, keysNow);
                items.Clear();
                Children.Clear();
            }
            var shown = new HashSet<StackPanel>();
            int next = 0;
            foreach (string raw in wanted)
            {
                string item = raw.Trim();
                if (device == InputDevice.Keyboard && NoKey(item))
                    continue;
                if (!items.TryGetValue(item, out StackPanel row))
                {
                    row = MakeItem(item);
                    items[item] = row;
                    Children.Insert(next, row);
                }
                else
                {
                    int at = Children.IndexOf(row);
                    if (at != next)
                        Children.Move(at, next);
                }
                row.Margin = new Thickness(shown.Count == 0 ? 0 : GlyphSize, 0, 0, 0);
                row.IsVisible = true;
                shown.Add(row);
                next++;
            }
            foreach (StackPanel row in items.Values)
                if (!shown.Contains(row))
                    row.IsVisible = false;
        }

        // The key a control says does a button's work: null when it's the usual one, "" when none does.
        string OwnKey(string button)
        {
            if (keys == null)
                return null;
            foreach (string pair in keys.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                if (pair.Length > button.Length && pair[button.Length] == '=' && pair.StartsWith(button, StringComparison.Ordinal))
                    return pair[(button.Length + 1)..];
            return null;
        }

        // Whether an item is of buttons that no key does.
        bool NoKey(string item)
        {
            bool any = false;
            foreach (string word in item.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (!ButtonGlyph.IsButton(word))
                    break;
                if (OwnKey(word) != "")
                    return false;
                any = true;
            }
            return any;
        }

        Control Glyph(string button) => device == InputDevice.Keyboard && OwnKey(button) is { Length: > 0 } key
            ? ButtonGlyph.MakeKey(key, GlyphSize) : ButtonGlyph.Make(button, device, GlyphSize);

        StackPanel MakeItem(string item)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            string[] words = item.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            int i = 0;
            while (i < words.Length && ButtonGlyph.IsButton(words[i]))
            {
                Control glyph = Glyph(words[i]);
                glyph.Margin = new Thickness(i == 0 ? 0 : GlyphSize * 0.18, 0, 0, 0);
                if (XboxApp.IsDesktop)
                {
                    // On a PC each button's drawing, and an item's label for its first button, is clicked to press it.
                    string button = words[i];
                    glyph = new Panel { Children = { glyph } };
                    Mouse.Clicked(glyph, () => ButtonGlyph.Press(button));
                    if (i == 0)
                        Mouse.Clicked(row, () => ButtonGlyph.Press(button));
                }
                row.Children.Add(glyph);
                i++;
            }
            string label = string.Join(" ", words, i, words.Length - i);
            if (label.Length > 0)
            {
                var what = Palette.TextBlock(label, FontSize, Foreground);
                what.VerticalAlignment = VerticalAlignment.Center;
                what.Margin = new Thickness(i > 0 ? GlyphSize * 0.32 : 0, 0, 0, 0);
                row.Children.Add(what);
            }
            return row;
        }
    }
}
