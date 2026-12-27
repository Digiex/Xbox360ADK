// A grid of letters for typing with the controller (Silverdash360's OnScreenKeyboard): the D-pad moves over the keys,
// A types the selected one, X deletes, and space, delete and clear are keys of their own. TextChanged follows every
// key, so a search can update as the user types. It stands in for the Xbox runtime's Rune.
//
// A USB keyboard or a controller's chatpad types into it directly: a character is added as typed, Backspace and Delete
// delete the last one, and Enter says the text is done (Submitted). The arrows still move over the keys and Esc is B.
//
// It's a search's keyboard, capitals and digits. IsFull makes it one for any text, such as a name or a password: small
// letters, a shift key (once for a capital, twice for all capitals) and a page of symbols; the left stick pressed is
// shift too, and the right one the symbols.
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
    /// <see cref="IsFull"/> adds small letters and symbols.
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
        /// <summary>
        /// The names of a full keyboard's (<see cref="IsFull"/>) shift key and the key that changes between letters and
        /// symbols, as items of the grid and as keys for <see cref="Press"/>.
        /// </summary>
        public const string Shift = "shift", SymbolsKey = "symbols";

        /// <summary>
        /// The keys of a keyboard that isn't full, by default: A-Z and 0-9.
        /// </summary>
        public const string DefaultLetters = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
        /// <summary>
        /// The keys of a full keyboard, by default: a row of digits over three of letters, as a USB keyboard's.
        /// </summary>
        public const string FullLetters = "1234567890qwertyuiopasdfghjkl'zxcvbnm,.-";
        /// <summary>
        /// The symbols of a full keyboard, by default.
        /// </summary>
        public const string DefaultSymbols = "!?@#$%&*()-_=+/\\|~^`:;\"'<>[]{},.\u20ac\u00a3\u00a7\u00b0\u00ab\u00bb\u00b7\u2022";

        enum Shifted { No, Once, Locked }

        // How long X is held before it deletes on, and how often it then does.
        const int DeleteFirstMs = 400, DeleteNextMs = 60;

        string text = "";
        string letters, symbols = DefaultSymbols;
        bool full, showsSymbols, deleted;
        Shifted shifted;
        readonly Avalonia.Threading.DispatcherTimer deleting = new();
        // The grid's items, and how many of them are characters; and each tile's text by its key.
        List<object> keys;
        int characters;
        readonly Dictionary<string, TextBlock> labels = new();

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
            Letters = DefaultLetters;
            deleting.Tick += (_, _) =>
            {
                deleting.Interval = TimeSpan.FromMilliseconds(DeleteNextMs);
                if (text.Length > 0)
                    Press(Delete);
                else
                    deleting.Stop();
            };
            AddHandler(GamePad.ButtonUpEvent, (_, e) =>
            {
                if (e.Button == GamePadButton.X)
                    deleting.Stop();
            });
            AddHandler(GamePad.ButtonDownEvent, (_, e) =>
            {
                // After the grid's own handler, which had X delete (ItemButton, below). Held, it goes on; only a
                // controller's: the kit always lets go of one, when the Guide opens or it's unplugged too, where a press
                // an app raises itself may have no release.
                if (e.Button == GamePadButton.X && deleted && e.UserIndex >= 0)
                {
                    deleting.Interval = TimeSpan.FromMilliseconds(DeleteFirstMs);
                    deleting.Start();
                }
                deleted = false;
            }, handledEventsToo: true);
            AddHandler(GamePad.ButtonDownEvent, (_, e) =>
            {
                if (!full || e.Handled || e.Button is not (GamePadButton.LeftStick or GamePadButton.RightStick))
                    return;
                Press(e.Button == GamePadButton.LeftStick ? Shift : SymbolsKey);
                e.Handled = true;
            });
            LostFocus += (_, _) => deleting.Stop();
            DetachedFromVisualTree += (_, _) => deleting.Stop();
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
                    deleted = true;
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
        /// skipped. The space, delete and clear keys follow them. The default is <see cref="DefaultLetters"/>, or
        /// <see cref="FullLetters"/> on a full keyboard, whose letters can be given in either case.
        /// </summary>
        public string Letters
        {
            get => letters;
            set
            {
                letters = value ?? "";
                MakeKeys();
            }
        }

        /// <summary>
        /// Whether it's a keyboard for any text rather than a search: small letters, a shift key that makes the next letter
        /// a capital, or all of them when it's pressed twice, and a key for a page of symbols. The left stick, pressed, is
        /// shift, and the right one changes to the symbols and back. The default is <c>false</c>. Setting it changes the
        /// keys to <see cref="FullLetters"/>, unless <see cref="Letters"/> has been set. It takes five rows of keys, 274
        /// pixels.
        /// </summary>
        public bool IsFull
        {
            get => full;
            set
            {
                if (full == value)
                    return;
                full = value;
                showsSymbols = false;
                shifted = Shifted.No;
                if (letters == (value ? DefaultLetters : FullLetters))
                    letters = value ? FullLetters : DefaultLetters;
                MakeKeys();
            }
        }

        /// <summary>
        /// A full keyboard's symbols, in order, a key each. The default is <see cref="DefaultSymbols"/>. Empty leaves out
        /// the key that shows them. As many as there are <see cref="Letters"/> change the quickest.
        /// </summary>
        public string Symbols
        {
            get => symbols;
            set
            {
                symbols = value ?? "";
                showsSymbols &= symbols.Length > 0;
                MakeKeys();
            }
        }

        void MakeKeys()
        {
            var made = new List<object>();
            foreach (char c in showsSymbols ? symbols : letters)
            {
                string key = !full || showsSymbols ? c.ToString() : Cased(c, shifted != Shifted.No);
                if (!char.IsWhiteSpace(c) && !made.Contains(key))
                    made.Add(key);
            }
            int count = made.Count;
            if (full)
            {
                made.Add(Shift);
                if (symbols.Length > 0)
                    made.Add(SymbolsKey);
            }
            made.Add(Space);
            made.Add(Delete);
            made.Add(Clear);
            if (keys != null && keys == Items && keys.Count == made.Count && count == characters)
            {
                // As many as there were: the same tiles with other texts, as making them again takes half a second.
                var before = new Dictionary<string, TextBlock>(labels);
                labels.Clear();
                for (int i = 0; i < made.Count; i++)
                {
                    if (before.TryGetValue((string)keys[i], out TextBlock label))
                    {
                        labels[(string)made[i]] = label;
                        label.Text = Shown((string)made[i]);
                    }
                    keys[i] = made[i];
                }
                return;
            }
            // The selection stays on its key: on shift, or on the same place among the characters.
            int at = SelectedIndex;
            int same = SelectedItem is string { Length: > 1 } selected ? made.IndexOf(selected) : Math.Min(at, count - 1);
            labels.Clear();
            characters = count;
            Items = keys = made;
            if (same > 0)
                SelectedIndex = same;
        }

        string Shown(string key) => key switch
        {
            Space => SpaceText,
            Delete => DeleteText,
            Clear => ClearText,
            Shift => shifted == Shifted.Locked ? CapsText : ShiftText,
            SymbolsKey => showsSymbols ? LettersText : SymbolsText,
            _ => key,
        };

        // A letter in its case. In Turkish and Azerbaijani, whose keyboards have the dotted capital and the dotless small one, i and I aren't a pair.
        string Cased(char c, bool capital)
        {
            bool dotless = letters.Contains('\u0131') || letters.Contains('\u0130');
            if (capital)
                return (dotless && c == 'i' ? '\u0130' : c == '\u0131' ? 'I' : char.ToUpperInvariant(c)).ToString();
            return (dotless && c == 'I' ? '\u0131' : c == '\u0130' ? 'i' : char.ToLowerInvariant(c)).ToString();
        }

        /// <summary>
        /// What a full keyboard's shift key shows. The default is "shift". Set it before <see cref="IsFull"/>.
        /// </summary>
        public string ShiftText { get; set; } = "shift";
        /// <summary>
        /// What a full keyboard's shift key shows with all letters capitals. The default is "CAPS".
        /// </summary>
        public string CapsText { get; set; } = "CAPS";
        /// <summary>
        /// What the key that shows a full keyboard's symbols shows. The default is "#+=". Set it before
        /// <see cref="IsFull"/>.
        /// </summary>
        public string SymbolsText { get; set; } = "#+=";
        /// <summary>
        /// What that key shows with the symbols up, to go back to the letters. The default is "abc".
        /// </summary>
        public string LettersText { get; set; } = "abc";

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
        /// clears the text, or on a full keyboard changes its keys.
        /// </summary>
        /// <param name="key">
        /// The key: <see cref="Space"/>, <see cref="Delete"/>, <see cref="Clear"/>, on a full keyboard
        /// <see cref="Shift"/> or <see cref="SymbolsKey"/>, or any other string, which is added to the text.
        /// </param>
        public void Press(string key)
        {
            switch (key)
            {
                case Space: Text = text + " "; break;
                // A character outside Unicode's first 65,536, which a USB keyboard may type, is two chars.
                case Delete: Text = text.Length > 1 && char.IsSurrogatePair(text, text.Length - 2) ? text[..^2] : text.Length > 0 ? text[..^1] : ""; break;
                case Clear: Text = ""; break;
                case Shift when full:
                    // With the symbols up, back to the letters, as capitals.
                    shifted = showsSymbols ? Shifted.Once : shifted == Shifted.Locked ? Shifted.No : shifted + 1;
                    showsSymbols = false;
                    MakeKeys();
                    break;
                case SymbolsKey when full:
                    showsSymbols = !showsSymbols && symbols.Length > 0;
                    MakeKeys();
                    break;
                default:
                    Text = text + key;
                    if (shifted == Shifted.Once && !showsSymbols && key.Length == 1 && char.IsLetter(key[0]))
                    {
                        shifted = Shifted.No;
                        MakeKeys();
                    }
                    break;
            }
        }

        sealed class KeyTemplate : ITileTemplate
        {
            readonly OnScreenKeyboard keyboard;

            public KeyTemplate(OnScreenKeyboard keyboard) => this.keyboard = keyboard;

            public Control Create(object item)
            {
                string key = (string)item;
                var label = Palette.TextBlock(keyboard.Shown(key), key.Length == 1 ? 24 : 14, Palette.Text);
                keyboard.labels[key] = label;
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
