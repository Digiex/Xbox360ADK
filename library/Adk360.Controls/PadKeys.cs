// The controller on Avalonia's own controls. Avalonia's Button, Slider, ListBox and the rest take keys: Enter clicks,
// the arrows move a slider's value or a list's selection, Escape closes what's open. A controller's buttons come as
// GamePad events, which they know nothing of. So a button nobody handled, with one of those controls focused, is given
// to it as the key it stands for:
//
//   A       Enter (a TextBox opens the console's keyboard instead, a closed ComboBox its list)
//   B       Escape
//   D-pad   the arrow; where the control has no use for it, the focus moves to the nearest control that way
//
// A TreeView's rows and a NumericUpDown's number are moved here: they take a keyboard's arrows and not these.
//
// The kit's own controls (TileGrid, Hub, the pages) take the GamePad events themselves and set Handled, so nothing of
// this reaches them, and with one of them focused nothing here acts: a page moves the focus out of a grid itself, as
// before.
using System;
using System.Collections.Generic;
using Adk360.Input;
using Adk360.Platform;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Adk360.Controls
{
    /// <summary>
    /// Lets a controller work Avalonia's own controls (<c>Button</c>, <c>CheckBox</c>, <c>Slider</c>, <c>ListBox</c>,
    /// <c>TabControl</c>, <c>ComboBox</c>, <c>TextBox</c>, <c>TreeView</c>, <c>Menu</c> and the like): A presses or opens the focused one, B closes
    /// what's open, and the D-pad changes its value or selection, or moves the focus to the nearest control that
    /// way. <see cref="XboxTheme"/> turns it on; an app with another theme calls <see cref="Enable"/>.
    /// </summary>
    /// <remarks>
    /// It acts only on a button no handler set <c>Handled</c> for, and only while one of Avalonia's controls has the
    /// focus, so the kit's controls and a page's own handlers come first. A on a <c>TextBox</c> opens the console's
    /// keyboard (<see cref="Guide.ShowKeyboardAsync(string, string, string, int, int)"/>) with its text, titled with its <c>PlaceholderText</c>. A page
    /// gives one of its controls the focus first, with <see cref="FocusHelper.Focus"/>.
    /// </remarks>
    public static class PadKeys
    {
        static bool enabled, raising;

        /// <summary>
        /// Turns it on for the app's windows. More calls do nothing.
        /// </summary>
        public static void Enable()
        {
            if (enabled)
                return;
            enabled = true;
            GamePad.ButtonDownEvent.AddClassHandler<TopLevel>(OnDown);
        }

        static void OnDown(TopLevel window, GamePadButtonEventArgs e)
        {
            if (e.Handled || raising || window.FocusManager?.GetFocusedElement() is not InputElement focused || !Takes(focused))
                return;
            switch (e.Button)
            {
                case GamePadButton.A:
                    if (focused is TextBox box)
                    {
                        if (!e.IsRepeat && !box.IsReadOnly)
                            Type(box);
                        e.Handled = true;
                    }
                    else if (focused is ComboBox { IsDropDownOpen: false } combo)
                    {
                        combo.IsDropDownOpen = true;
                        // With nothing selected yet the focus stays on the ComboBox: down is its first row.
                        Dispatcher.UIThread.Post(() =>
                        {
                            if (combo.IsDropDownOpen && combo.IsFocused)
                                Key(combo, Avalonia.Input.Key.Down);
                        }, DispatcherPriority.Background);
                        e.Handled = true;
                    }
                    else if (focused is TabItem tab)
                    {
                        tab.IsSelected = true;
                        e.Handled = true;
                    }
                    else
                        e.Handled = Key(focused, Avalonia.Input.Key.Enter);
                    break;
                case GamePadButton.B:
                    e.Handled = Key(focused, Avalonia.Input.Key.Escape);
                    break;
                case GamePadButton.DPadLeft:
                    e.Handled = Direction(window, focused, Avalonia.Input.Key.Left, NavigationDirection.Left);
                    break;
                case GamePadButton.DPadRight:
                    e.Handled = Direction(window, focused, Avalonia.Input.Key.Right, NavigationDirection.Right);
                    break;
                case GamePadButton.DPadUp:
                    e.Handled = Direction(window, focused, Avalonia.Input.Key.Up, NavigationDirection.Up);
                    break;
                case GamePadButton.DPadDown:
                    e.Handled = Direction(window, focused, Avalonia.Input.Key.Down, NavigationDirection.Down);
                    break;
            }
        }

        // Avalonia's controls that take keys. A ListBox's and a ComboBox's rows are ListBoxItems, an Expander's header a
        // ToggleButton, which is a Button, as a CheckBox, a RadioButton and a ToggleSwitch are.
        // Any other control of Avalonia's takes them too (a TreeViewItem, a MenuItem, a day of a Calendar): the ones
        // SimpleTheme draws under XboxTheme.
        static bool Takes(InputElement focused) =>
            focused is Button or Slider or ListBoxItem or ListBox or TabItem or TextBox or ComboBox ||
            focused.GetType().Assembly == typeof(Button).Assembly;

        static bool Direction(TopLevel window, InputElement focused, Key key, NavigationDirection direction)
        {
            bool vertical = key is Avalonia.Input.Key.Up or Avalonia.Input.Key.Down;
            // A slider's value moves along it, by its SmallChange, and across it the focus moves on. (Given the keys,
            // a Slider takes all four arrows from a keyboard and none from a gamepad.)
            if (focused is Slider slider && vertical == (slider.Orientation == Orientation.Vertical))
            {
                bool more = key is Avalonia.Input.Key.Right or Avalonia.Input.Key.Up;
                slider.Value += (more != slider.IsDirectionReversed ? 1 : -1) * slider.SmallChange;
                return true;
            }
            // A NumericUpDown's focus is on the TextBox in it: up and down change its number.
            if (vertical && focused is TextBox { TemplatedParent: NumericUpDown number })
            {
                decimal value = (number.Value ?? 0) + (key == Avalonia.Input.Key.Up ? number.Increment : -number.Increment);
                number.Value = Math.Clamp(value, number.Minimum, number.Maximum);
                return true;
            }
            // A TreeView's rows, the open ones in the order they're shown: a TreeView moves along them for a keyboard's
            // arrows and not for these. Past its first or last row the focus moves on.
            if (vertical && focused is TreeViewItem row && row.FindAncestorOfType<TreeView>() is { } tree)
            {
                var rows = new List<TreeViewItem>();
                foreach (Visual visual in tree.GetVisualDescendants())
                    if (visual is TreeViewItem { IsEffectivelyVisible: true } shown)
                        rows.Add(shown);
                int at = rows.IndexOf(row) + (key == Avalonia.Input.Key.Down ? 1 : -1);
                if (at >= 0 && at < rows.Count && rows[at].Focus(NavigationMethod.Directional))
                    return true;
            }
            // A closed ComboBox takes up and down for its selection: the focus couldn't leave it.
            bool keeps = focused switch
            {
                Slider => false,
                ComboBox combo => combo.IsDropDownOpen,
                TextBox => false,
                _ => true,
            };
            if (keeps && Key(focused, key))
            {
                Selects(window);
                return true;
            }
            bool moved = window.FocusManager is { } focus && focus.TryMoveFocus(direction, new FindNextElementOptions());
            if (moved)
                Selects(window);
            return moved;
        }

        // A tab the focus came to is the one shown, as a list's row is the one selected.
        static void Selects(TopLevel window)
        {
            if (window.FocusManager?.GetFocusedElement() is TabItem { IsSelected: false } tab)
                tab.IsSelected = true;
        }

        // The key, down and up, at the control; whether something took it. Marked as a gamepad's, which Avalonia's
        // own keys never are: the desktop's keyboard handler tells these from typed keys by it.
        static bool Key(InputElement focused, Key key)
        {
            raising = true;
            try
            {
                var down = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyDeviceType = KeyDeviceType.Gamepad, Source = focused };
                focused.RaiseEvent(down);
                var up = new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = key, KeyDeviceType = KeyDeviceType.Gamepad, Source = focused };
                focused.RaiseEvent(up);
                return down.Handled;
            }
            finally
            {
                raising = false;
            }
        }

        static async void Type(TextBox box)
        {
            try
            {
                string text = await Guide.ShowKeyboardAsync(box.PlaceholderText ?? "", "", box.Text ?? "", box.MaxLength > 0 ? box.MaxLength : 256);
                if (text != null)
                {
                    box.Text = text;
                    box.CaretIndex = text.Length;
                }
            }
            catch (Exception e) when (e is GuideAlreadyVisibleException or PlatformNotSupportedException)
            {
                Console.WriteLine($"PadKeys: no keyboard ({e.Message})");
            }
        }
    }
}
