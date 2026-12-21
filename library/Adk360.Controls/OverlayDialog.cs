// A message with buttons over the page, drawn by the app in its own look and answered with the controller. The
// console's own message box, which Silverlight titles had as XNA's MessageBox, is Adk360.Platform.Guide's
// ShowMessageBoxAsync (XAM's XamShowMessageBoxUI): use that for the system's look, its three-button limit and the
// Guide's sounds; this one for more buttons, the app's theme, or a dialog that can't be cancelled. The page goes dim
// under it, its buttons are a column the D-pad moves through, A picks one and B, when the dialog allows it, answers
// nothing.
//
//     int? answer = await OverlayDialog.ShowAsync("Delete this?", "It can't be brought back.", new[] { "Delete", "Keep" }, focusButton: 1);
//
// It goes over XboxApp.Overlay (above every page) unless given a panel of its own to cover. While it's up it has the
// focus, so the page under it gets none of the controller's input; when it closes, focus goes back to what had it.
// The page under it isn't drawn dimmed by a blur: a plain dark layer, as a blur would be a GPU shader that hasn't run
// on the console.
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Adk360.Input;
using Adk360.Platform;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;

namespace Adk360.Controls
{
    /// <summary>
    /// A message with buttons over the page, drawn in the kit's look (<see cref="Palette"/>) and answered with the
    /// controller. The page goes dim under it; its buttons are a column the D-pad moves through, A picks one, and B,
    /// when the dialog allows it, answers nothing.
    /// <code>
    /// int? answer = await OverlayDialog.ShowAsync("Delete this?", "It can't be brought back.", new[] { "Delete", "Keep" }, focusButton: 1);
    /// </code>
    /// While it's up it has the focus, so the page under it gets none of the controller's input; when it closes, focus
    /// goes back to what had it. For the console's own message box, with the system's look, use
    /// <see cref="Guide.ShowMessageBoxAsync"/>; use this one for more than three buttons, the app's theme, or a dialog
    /// that can't be cancelled.
    /// </summary>
    public sealed class OverlayDialog : Panel
    {
        /// <summary>
        /// How long a dialog takes to fade in as it opens, in milliseconds; 0 shows it at once.
        /// </summary>
        public static int FadeInMs = 150;

        /// <summary>
        /// What A does in a dialog's legend, for all dialogs: "select" by default. Set it for another language before a
        /// dialog opens; <c>null</c> or empty leaves A out of the legend.
        /// </summary>
        public static string SelectText = "select";
        /// <summary>
        /// What B does in a dialog's legend when the dialog can be cancelled, for all dialogs: "cancel" by default. Set
        /// it for another language before a dialog opens; <c>null</c> or empty leaves B out of the legend.
        /// </summary>
        public static string CancelText = "cancel";

        /// <summary>
        /// The dialog showing now, if any (the latest, when one opens over another).
        /// </summary>
        public static OverlayDialog Current { get; private set; }

        readonly TaskCompletionSource<int?> answer = new();
        readonly List<Border> buttons = new();
        readonly Panel host;
        readonly bool cancelable;
        readonly OverlayDialog under;
        IInputElement focusedBefore;
        int selected;

        OverlayDialog(Panel host, string title, string text, IReadOnlyList<string> labels, int focusButton, bool cancelable)
        {
            this.host = host;
            this.cancelable = cancelable;
            under = Current;
            Focusable = true;
            Background = Palette.Scrim;

            var column = new StackPanel { Spacing = 8, Margin = new Thickness(0, 24, 0, 0) };
            foreach (string label in labels)
            {
                var name = Palette.TextBlock(label, 20, Palette.Text);
                name.VerticalAlignment = VerticalAlignment.Center;
                var button = new Border
                {
                    Height = 48,
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(16, 0),
                    Background = Palette.PanelHighlight,
                    Child = name,
                };
                int index = buttons.Count;
                buttons.Add(button);
                if (XboxApp.IsDesktop)
                {
                    button.PointerMoved += (_, _) => Select(index);
                    Mouse.Clicked(button, () => Close(index));
                }
                column.Children.Add(button);
            }
            var legend = new ButtonLegend
            {
                Text = LegendText(cancelable),
                Margin = new Thickness(0, 20, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Right,
            };
            var body = new StackPanel();
            if (!string.IsNullOrEmpty(title))
            {
                var heading = Palette.TextBlock(title, 28, Palette.Text);
                heading.Margin = new Thickness(0, 0, 0, 12);
                body.Children.Add(heading);
            }
            if (!string.IsNullOrEmpty(text))
                body.Children.Add(new TextLabel { Text = text, FontSize = 20, Foreground = Palette.SubText, TextWrapping = TextWrapping.Wrap });
            body.Children.Add(column);
            body.Children.Add(legend);
            Children.Add(new Border
            {
                Width = 640,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Background = Palette.Panel,
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(32),
                Child = body,
            });
            Select(Math.Clamp(focusButton, 0, labels.Count - 1));
            AddHandler(GamePad.ButtonDownEvent, OnButton);
        }

        // "A select   B cancel", from SelectText and CancelText.
        static string LegendText(bool cancelable)
        {
            string legend = string.IsNullOrWhiteSpace(SelectText) ? "" : "A " + SelectText.Trim();
            if (cancelable && !string.IsNullOrWhiteSpace(CancelText))
                legend += (legend.Length > 0 ? "   B " : "B ") + CancelText.Trim();
            return legend;
        }

        /// <summary>
        /// The index of the button that has the selection.
        /// </summary>
        public int Selected => selected;
        /// <summary>
        /// The number of buttons.
        /// </summary>
        public int ButtonCount => buttons.Count;

        /// <summary>
        /// Shows a dialog and waits for its answer.
        /// </summary>
        /// <param name="title">The heading, or null or empty for none.</param>
        /// <param name="text">The message under the heading, wrapped; null or empty for none.</param>
        /// <param name="buttons">The buttons' labels, top to bottom; at least one.</param>
        /// <param name="focusButton">The index of the button selected first.</param>
        /// <param name="cancelable">Whether B closes the dialog with no answer.</param>
        /// <param name="host">The panel the dialog covers; <see cref="XboxApp.Overlay"/>, above every page, by
        /// default.</param>
        /// <returns>The index of the button picked with A, or null when B cancelled it.</returns>
        /// <exception cref="ArgumentException"><paramref name="buttons"/> is null or empty.</exception>
        /// <exception cref="InvalidOperationException">No <paramref name="host"/> is given and
        /// <see cref="XboxApp"/> hasn't run.</exception>
        public static Task<int?> ShowAsync(string title, string text, IReadOnlyList<string> buttons, int focusButton = 0,
            bool cancelable = true, Panel host = null)
        {
            if (buttons == null || buttons.Count == 0)
                throw new ArgumentException("a dialog needs a button", nameof(buttons));
            host ??= XboxApp.Overlay ?? throw new InvalidOperationException("no panel to show the dialog on: XboxApp hasn't run");
            var dialog = new OverlayDialog(host, title, text, buttons, focusButton, cancelable);
            dialog.Open();
            return dialog.answer.Task;
        }

        /// <summary>
        /// Closes the dialog showing now, if any, as if B had been pressed (or with its selected button, if it can't be
        /// cancelled): for an app that has to take the screen back.
        /// </summary>
        public static void CloseCurrent() => Current?.Close(Current.cancelable ? null : Current.selected);

        void Open()
        {
            focusedBefore = TopLevel.GetTopLevel(host)?.FocusManager?.GetFocusedElement();
            host.Children.Add(this);
            Current = this;
            // A focus asked for before the dialog opened (a page still loading) mustn't take it from the dialog.
            FocusHelper.Cancel();
            FocusHelper.Focus(this);
            if (FadeInMs > 0)
                new Animation
                {
                    Duration = TimeSpan.FromMilliseconds(FadeInMs),
                    Children =
                    {
                        new KeyFrame { Cue = new Cue(0), Setters = { new Setter(OpacityProperty, 0d) } },
                        new KeyFrame { Cue = new Cue(1), Setters = { new Setter(OpacityProperty, 1d) } },
                    },
                }.RunAsync(this);
        }

        void Close(int? result)
        {
            if (answer.Task.IsCompleted)
                return;
            host.Children.Remove(this);
            Current = under;
            if (under != null)
                FocusHelper.Focus(under);
            else if (focusedBefore is Control before)
                FocusHelper.Focus(before);
            answer.SetResult(result);
        }

        void Select(int index)
        {
            selected = index;
            for (int i = 0; i < buttons.Count; i++)
                buttons[i].Background = i == selected ? Palette.Accent : Palette.PanelHighlight;
        }

        void OnButton(object sender, GamePadButtonEventArgs e)
        {
            // Every button stops here: the page under the dialog takes none.
            e.Handled = true;
            switch (e.Button)
            {
                case GamePadButton.DPadUp:
                case GamePadButton.DPadLeft:
                    if (selected > 0)
                        Select(selected - 1);
                    break;
                case GamePadButton.DPadDown:
                case GamePadButton.DPadRight:
                    if (selected < buttons.Count - 1)
                        Select(selected + 1);
                    break;
                case GamePadButton.A:
                    if (!e.IsRepeat)
                        Close(selected);
                    break;
                case GamePadButton.B:
                    if (cancelable && !e.IsRepeat)
                        Close(null);
                    break;
            }
        }
    }
}
