// A grid of letters for typing with the controller (Silverdash360's OnScreenKeyboard): the D-pad moves over the keys,
// A types the selected one, X deletes, and space, delete and clear are keys of their own. TextChanged follows every
// key, so a search can update as the user types. It stands in for the Xbox runtime's Rune.
//
// A USB keyboard or a controller's chatpad types into it directly: a character is added as typed, Backspace and Delete
// delete the last one, and Enter says the text is done (Submitted). The arrows still move over the keys and Esc is B.
//
// Letters are the keys' characters, A-Z and 0-9 by default; a language gives its own (Finnish adds ÅÄÖ). Y opens the
// console's own keyboard (XAM's XShowKeyboardUI, through Guide.ShowKeyboardAsync) with the text so far, as
// Silverdash's did; what it gives back replaces the text, and cancelling it leaves the text as it was.
using System;
using System.Collections.Generic;
using Adk360.Input;
using Adk360.Platform;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Adk360.Controls
{
    /// <summary>
    /// A grid of keys for typing with the controller. The D-pad moves over the keys, A types the selected one, X
    /// deletes the last character, and space, delete and clear are keys of their own. <see cref="TextChanged"/> is
    /// raised on every key, so a search can update as the user types. Y opens the console's own keyboard with the text
    /// so far (see <see cref="SystemKeyboard"/>). A USB keyboard and a controller's chatpad type straight into the text,
    /// any character they have, with Backspace or Delete to delete and Enter to finish (<see cref="Submitted"/>).
    /// </summary>
    /// <remarks>
    /// The keyboard is a <see cref="TileGrid"/> of 10 columns of 50 by 50 pixel keys; its items are the key names
    /// (each character, then <see cref="Space"/>, <see cref="Delete"/> and <see cref="Clear"/>). Set
    /// <see cref="Letters"/> to change the characters, for example for a language with letters of its own.
    /// </remarks>
    public sealed class OnScreenKeyboard : TileGrid
    {
        /// <summary>
        /// The names of the space (<c>Space</c>), delete (<c>Delete</c>) and clear (<c>Clear</c>) keys, as items of the
        /// grid and as keys for <see cref="Press"/>.
        /// </summary>
        public const string Space = "space", Delete = "del", Clear = "clear";

        string text = "";
        string letters;

        /// <summary>
        /// Creates a keyboard with the keys A-Z and 0-9, and the legend texts "type" for A, "delete" for X and
        /// "keyboard" for Y (Y's goes when <see cref="SystemKeyboard"/> is set to <c>false</c>).
        /// </summary>
        public OnScreenKeyboard()
        {
            Direction = ScrollDirection.Vertical;
            Lines = 10;
            TileWidth = 50;
            TileHeight = 50;
            Spacing = 6;
            LeadTiles = 0;
            TileTemplate = new KeyTemplate(this);
            Letters = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
            ButtonLegend.SetAButtonText(this, "type");
            ButtonLegend.SetXButtonText(this, "delete");
            ButtonLegend.SetYButtonText(this, KeyboardText);
            // A keyboard types straight in: no key presses the selected letter.
            ButtonLegend.SetKeys(this, "A= X=Backspace");
            ItemInvoked += (_, e) => Press((string)e.Item);
            ItemButton += (_, e) =>
            {
                if (e.Button == GamePadButton.X)
                {
                    Press(Delete);
                    e.Handled = true;
                }
                else if (e.Button == GamePadButton.Y && SystemKeyboard)
                {
                    e.Handled = true;
                    _ = OpenSystemKeyboard();
                }
            };
        }

        /// <summary>
        /// Raised when Enter is pressed on a USB keyboard or a chatpad: the text is done. An app moves on to the
        /// results, say.
        /// </summary>
        public event EventHandler Submitted;

        /// <summary>
        /// Adds the characters a USB keyboard or a chatpad types.
        /// </summary>
        protected override void OnTextInput(TextInputEventArgs e)
        {
            base.OnTextInput(e);
            if (e.Handled || string.IsNullOrEmpty(e.Text))
                return;
            Text = text + e.Text;
            e.Handled = true;
        }

        /// <summary>
        /// Takes a USB keyboard's or a chatpad's Backspace, Delete and Enter.
        /// </summary>
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Handled)
                return;
            switch (e.Key)
            {
                case Key.Back or Key.Delete:
                    Press(Delete);
                    e.Handled = true;
                    break;
                case Key.Enter:
                    Submitted?.Invoke(this, EventArgs.Empty);
                    e.Handled = true;
                    break;
            }
        }

        /// <summary>
        /// Raised each time <see cref="Text"/> is set, by a key or by the app, even when the text is the same.
        /// </summary>
        public event EventHandler TextChanged;

        /// <summary>
        /// Whether Y opens the console's keyboard (<see cref="OpenSystemKeyboard"/>). The default is <c>true</c>.
        /// Setting <c>false</c> takes "keyboard" off Y in the legend, if Y still says that, so a Y text from a control
        /// above shows instead; setting <c>true</c> again puts it back if the keyboard has no Y text of its own.
        /// </summary>
        public bool SystemKeyboard
        {
            get => systemKeyboard;
            set
            {
                if (systemKeyboard == value)
                    return;
                systemKeyboard = value;
                bool own = IsSet(ButtonLegend.YButtonTextProperty);
                string y = ButtonLegend.GetYButtonText(this);
                if (!value && own && y == KeyboardText)
                    ClearValue(ButtonLegend.YButtonTextProperty);
                else if (value && (!own || string.IsNullOrEmpty(y)))
                    ButtonLegend.SetYButtonText(this, KeyboardText);
            }
        }

        const string KeyboardText = "keyboard";
        bool systemKeyboard = true;
        /// <summary>
        /// The title the console's keyboard shows over the text.
        /// </summary>
        public string SystemKeyboardTitle { get; set; } = "";
        /// <summary>
        /// The description the console's keyboard shows over the text.
        /// </summary>
        public string SystemKeyboardDescription { get; set; } = "";
        /// <summary>
        /// The most characters the console's keyboard lets the user type. The default is 256. Keys typed on this
        /// keyboard aren't limited.
        /// </summary>
        public int MaxLength { get; set; } = 256;

        /// <summary>
        /// Opens the console's keyboard with the text so far. What the user types there replaces
        /// <see cref="Text"/>; cancelling it leaves the text as it was.
        /// </summary>
        /// <returns>
        /// <c>true</c> when the console's keyboard gave text back; <c>false</c> when it was cancelled, the Guide or
        /// another of the console's dialogs was already showing, or the console's UI isn't available.
        /// </returns>
        public async System.Threading.Tasks.Task<bool> OpenSystemKeyboard()
        {
            if (!Guide.IsAvailable || Guide.IsVisible)
                return false;
            string typed;
            try
            {
                typed = await Guide.ShowKeyboardAsync(SystemKeyboardTitle, SystemKeyboardDescription, text, MaxLength);
            }
            catch (GuideAlreadyVisibleException)
            {
                return false;
            }
            if (typed == null)
                return false;
            Text = typed;
            return true;
        }

        /// <summary>
        /// The keys' characters, in order. Each character makes one key; repeated characters and white space are
        /// skipped. The space, delete and clear keys follow them. The default is A-Z then 0-9.
        /// </summary>
        public string Letters
        {
            get => letters;
            set
            {
                letters = value ?? "";
                var keys = new List<object>();
                foreach (char c in letters)
                {
                    string key = c.ToString();
                    if (!char.IsWhiteSpace(c) && !keys.Contains(key))
                        keys.Add(key);
                }
                keys.Add(Space);
                keys.Add(Delete);
                keys.Add(Clear);
                Items = keys;
            }
        }

        /// <summary>
        /// What the space key shows. The default is "space". Set it before the keyboard is shown.
        /// </summary>
        public string SpaceText { get; set; } = "space";
        /// <summary>
        /// What the delete key shows. The default is "del". Set it before the keyboard is shown.
        /// </summary>
        public string DeleteText { get; set; } = "del";
        /// <summary>
        /// What the clear key shows. The default is "clear". Set it before the keyboard is shown.
        /// </summary>
        public string ClearText { get; set; } = "clear";

        /// <summary>
        /// The text typed so far; never <c>null</c> (setting <c>null</c> makes it empty). Setting it raises
        /// <see cref="TextChanged"/>.
        /// </summary>
        public string Text
        {
            get => text;
            set
            {
                text = value ?? "";
                TextChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        /// <summary>
        /// Does what a key does, as if it had been pressed: adds a character or a space, deletes the last character,
        /// or clears the text.
        /// </summary>
        /// <param name="key">
        /// The key: <see cref="Space"/>, <see cref="Delete"/>, <see cref="Clear"/>, or any other string, which is added
        /// to the text.
        /// </param>
        public void Press(string key)
        {
            switch (key)
            {
                case Space: Text = text + " "; break;
                case Delete: Text = text.Length > 0 ? text.Substring(0, text.Length - 1) : ""; break;
                case Clear: Text = ""; break;
                default: Text = text + key; break;
            }
        }

        sealed class KeyTemplate : ITileTemplate
        {
            readonly OnScreenKeyboard keyboard;

            public KeyTemplate(OnScreenKeyboard keyboard) => this.keyboard = keyboard;

            public Control Create(object item)
            {
                string key = (string)item;
                string shown = key switch
                {
                    Space => keyboard.SpaceText,
                    Delete => keyboard.DeleteText,
                    Clear => keyboard.ClearText,
                    _ => key,
                };
                var label = Palette.TextBlock(shown, key.Length == 1 ? 24 : 14, Palette.Text);
                label.HorizontalAlignment = HorizontalAlignment.Center;
                label.VerticalAlignment = VerticalAlignment.Center;
                // A long key name (a language's "space" or "clear") is made smaller to fit rather than cut off.
                Control child = key.Length == 1 ? label : new Viewbox
                {
                    Stretch = Stretch.Uniform,
                    StretchDirection = StretchDirection.DownOnly,
                    Margin = new Thickness(3, 0),
                    Child = label,
                };
                return new Border { Background = Palette.Panel, CornerRadius = new CornerRadius(4), Child = child };
            }

            public void SetSelected(Control tile, bool selected, bool focused) =>
                ((Border)tile).Background = selected && focused ? Palette.Accent : selected ? Palette.PanelHighlight : Palette.Panel;
        }
    }
}
