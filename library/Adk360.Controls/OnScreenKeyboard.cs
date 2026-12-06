// A grid of letters for typing with the controller (Silverdash360's OnScreenKeyboard): the D-pad moves over the keys,
// A types the selected one, X deletes, and space, delete and clear are keys of their own. TextChanged follows every
// key, so a search can update as the user types. It stands in for the Xbox runtime's Rune.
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
using Avalonia.Layout;

namespace Adk360.Controls
{
    public sealed class OnScreenKeyboard : TileGrid
    {
        public const string Space = "space", Delete = "del", Clear = "clear";

        string text = "";
        string letters;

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
            ButtonLegend.SetYButtonText(this, "keyboard");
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

        public event EventHandler TextChanged;

        // Whether Y opens the console's keyboard; what it shows over the text.
        public bool SystemKeyboard { get; set; } = true;
        public string SystemKeyboardTitle { get; set; } = "";
        public string SystemKeyboardDescription { get; set; } = "";
        public int MaxLength { get; set; } = 256;

        // Opens the console's keyboard with the text so far; true when it gave text back (now Text).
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

        // The keys' characters, in order, each once; space, delete and clear follow them.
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

        // What the keys show for space, delete and clear.
        public string SpaceText { get; set; } = "space";
        public string DeleteText { get; set; } = "del";
        public string ClearText { get; set; } = "clear";

        public string Text
        {
            get => text;
            set
            {
                text = value ?? "";
                TextChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        // What a key does, as if it had been pressed: a character, Space, Delete or Clear.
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
                return new Border { Background = Palette.Panel, CornerRadius = new CornerRadius(4), Child = label };
            }

            public void SetSelected(Control tile, bool selected, bool focused) =>
                ((Border)tile).Background = selected && focused ? Palette.Accent : selected ? Palette.PanelHighlight : Palette.Panel;
        }
    }
}
