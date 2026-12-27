// A line of text asked for over the page, typed on a keyboard or picked from an OnScreenKeyboard with a controller or
// the mouse. On the console the system's own keyboard does this (Guide.ShowKeyboardAsync); on a PC, where there's none,
// an app has that show this one:
//
//     Guide.DesktopKeyboard = OverlayKeyboard.ShowAsync;
using System;
using System.Threading.Tasks;
using Adk360.Input;
using Adk360.Platform;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;

namespace Adk360.Controls
{
    /// <summary>
    /// A keyboard over the page that asks for a line of text, with small letters, capitals and symbols, for <see cref="Guide.DesktopKeyboard"/>.
    /// </summary>
    public sealed class OverlayKeyboard : Panel
    {
        /// <summary>The legend: what the buttons do.</summary>
        public static string LegendText = "A type   X delete   START done   B cancel";

        /// <summary>The keyboard's letters, in either case, and the names of its other keys.</summary>
        public static string Letters = OnScreenKeyboard.FullLetters, SpaceText = "space", DeleteText = "del", ClearText = "clear";
        /// <summary>The names of its shift key, as it is and with all letters capitals, and of the key that shows the
        /// symbols and the letters.</summary>
        public static string ShiftText = "shift", CapsText = "CAPS", SymbolsText = "#+=", LettersText = "abc";
        /// <summary>The keyboard's symbols; empty for none.</summary>
        public static string Symbols = OnScreenKeyboard.DefaultSymbols;

        readonly TaskCompletionSource<string> answer = new();
        readonly OnScreenKeyboard keyboard;
        readonly TextBlock typed;
        IInputElement focusedBefore;

        OverlayKeyboard(string title, string description, string text, int maxLength)
        {
            Background = Palette.Scrim;
            typed = Palette.TextBlock("", 24, Palette.Text);
            typed.VerticalAlignment = VerticalAlignment.Center;
            keyboard = new OnScreenKeyboard
            {
                // The letters last: setting them makes the keys, with the texts set by then.
                SpaceText = SpaceText, DeleteText = DeleteText, ClearText = ClearText,
                ShiftText = ShiftText, CapsText = CapsText, SymbolsText = SymbolsText, LettersText = LettersText,
                Symbols = Symbols, IsFull = true, Letters = Letters,
                SystemKeyboard = false, MaxLength = maxLength,
                Height = 5 * 56, Margin = new Thickness(0, 16, 0, 0),
            };
            keyboard.TextChanged += (_, _) =>
            {
                if ((keyboard.Text ?? "").Length > maxLength)
                    keyboard.Text = keyboard.Text[..maxLength];
                typed.Text = keyboard.Text + "|";
            };
            keyboard.Text = text ?? "";
            keyboard.Submitted += (_, _) => Close(keyboard.Text);
            var legend = new ButtonLegend { Text = LegendText, Margin = new Thickness(0, 16, 0, 0), HorizontalAlignment = HorizontalAlignment.Right };
            ButtonLegend.SetKeys(legend, "A= X=Backspace START=Enter");
            var heading = Palette.TextBlock(title ?? "", 28, Palette.Text);
            Children.Add(new Border
            {
                Width = 640,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Background = Palette.Panel,
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(32),
                Child = new StackPanel
                {
                    Children =
                    {
                        heading,
                        new TextLabel { Text = description ?? "", FontSize = 18, Foreground = Palette.SubText, Margin = new Thickness(0, 6, 0, 12) },
                        new Border
                        {
                            Height = 48, Background = Palette.PanelHighlight, CornerRadius = new CornerRadius(4),
                            Padding = new Thickness(12, 0), Child = typed,
                        },
                        keyboard,
                        legend,
                    },
                },
            });
            AddHandler(GamePad.ButtonDownEvent, (_, e) =>
            {
                // Every button stops here, as in OverlayDialog: the page under it takes none.
                if (!e.Handled && !e.IsRepeat && e.Button == GamePadButton.B)
                    Close(null);
                else if (!e.Handled && !e.IsRepeat && e.Button == GamePadButton.Start)
                    Close(keyboard.Text);
                e.Handled = true;
            });
        }

        /// <summary>
        /// Shows the keyboard over the page (<see cref="XboxApp.Overlay"/>).
        /// </summary>
        /// <param name="title">The title.</param>
        /// <param name="description">The line under it, saying what to type.</param>
        /// <param name="text">The text it starts with.</param>
        /// <param name="maxLength">The most characters the text may have.</param>
        /// <returns>The text accepted with START or Enter, or null when it was cancelled with B.</returns>
        public static Task<string> ShowAsync(string title, string description, string text, int maxLength)
        {
            Panel host = XboxApp.Overlay ?? throw new InvalidOperationException("no panel to show the keyboard on: XboxApp hasn't run");
            var shown = new OverlayKeyboard(title, description, text, maxLength);
            shown.focusedBefore = TopLevel.GetTopLevel(host)?.FocusManager?.GetFocusedElement();
            host.Children.Add(shown);
            FocusHelper.Cancel();
            FocusHelper.Focus(shown.keyboard);
            return shown.answer.Task;
        }

        void Close(string result)
        {
            if (answer.Task.IsCompleted)
                return;
            ((Panel)Parent).Children.Remove(this);
            if (focusedBefore is Control before)
                FocusHelper.Focus(before);
            answer.SetResult(result);
        }
    }
}
