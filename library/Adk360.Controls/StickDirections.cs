// The left stick as a D-pad: which way it's pushed, and when a held one moves again. TileGrid steers by it, with repeats
// of its own (TilesPerSecond); any other control gets the D-pad's button events from it, by StickDirections.IsEnabled.
//
// It's asked for, control by control: a game reads the stick itself, and a TileGrid would move twice.
using System;
using Adk360.Input;
using Avalonia;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace Adk360.Controls
{
    /// <summary>
    /// Makes the left stick act as the D-pad for a control that asks for it with <see cref="IsEnabledProperty"/>: a push
    /// raises <see cref="GamePad.ButtonDownEvent"/> with the direction, again and again while it's held, the faster the
    /// further it's pushed, and letting go raises <see cref="GamePad.ButtonUpEvent"/>. Made by an app, it tells the same
    /// from the stick's events for the app's own use (<see cref="Moved"/>).
    /// </summary>
    /// <remarks>
    /// Set it on a page or a control that moves by the D-pad's buttons, and it moves by the stick too. The buttons are
    /// raised on the focused element, as the D-pad's own. A <see cref="TileGrid"/> in it, which takes the stick itself, is
    /// left alone, and so is a stick event that has been handled.
    /// </remarks>
    /// <example>
    /// <code>
    /// StickDirections.SetIsEnabled(page, true);
    /// </code>
    /// </example>
    public sealed class StickDirections
    {
        /// <summary>
        /// Whether the left stick acts as the D-pad in this element and those in it; false by default.
        /// </summary>
        public static readonly AttachedProperty<bool> IsEnabledProperty =
            AvaloniaProperty.RegisterAttached<StickDirections, Interactive, bool>("IsEnabled");

        // An element's own, while it's enabled, and what takes its handler off.
        static readonly AttachedProperty<StickDirections> OwnProperty =
            AvaloniaProperty.RegisterAttached<StickDirections, Interactive, StickDirections>("Own");

        /// <summary>Gets <see cref="IsEnabledProperty"/>.</summary>
        public static bool GetIsEnabled(Interactive element) => element.GetValue(IsEnabledProperty);
        /// <summary>Sets <see cref="IsEnabledProperty"/>.</summary>
        public static void SetIsEnabled(Interactive element, bool value) => element.SetValue(IsEnabledProperty, value);

        // Past the dead zone, as GamePad's events have them: a stick has to be pushed Threshold far to start, and is let
        // go only once it's back under LetGo, so a tap that wavers about the threshold is one push.
        internal const double Threshold = 0.55, LetGo = 0.3;
        // Until a held stick moves again: as a held D-pad.
        internal const int FirstRepeatMs = 375;
        // The stick's events come every frame while it's off centre: after this long without one, it was let go where
        // this didn't see it, as when the focus went elsewhere.
        const int GoneMs = 1000;

        internal enum Push
        {
            // Not pushed far enough, or let go.
            None,
            // Pushed into a direction now.
            New,
            // Held, and too soon to move again.
            Waiting,
            // Held for as long as the first repeat takes, now.
            First,
            // Held for longer.
            Held,
        }

        int direction, pushedAt, seenAt;
        bool repeating;
        double next;

        static StickDirections()
        {
            IsEnabledProperty.Changed.AddClassHandler<Interactive>((element, e) =>
            {
                if (element.GetValue(OwnProperty) is { } old)
                {
                    element.RemoveHandler(GamePad.ThumbStickMovedEvent, old.Raise);
                    element.ClearValue(OwnProperty);
                }
                if (e.NewValue is true)
                {
                    var own = new StickDirections();
                    element.SetValue(OwnProperty, own);
                    element.AddHandler(GamePad.ThumbStickMovedEvent, own.Raise);
                }
            });
        }

        /// <summary>
        /// Creates one that hasn't seen a stick yet: one for each stick followed.
        /// </summary>
        public StickDirections()
        {
        }

        /// <summary>
        /// The way the stick is pushed, as the D-pad's button; <c>null</c> when it's let go.
        /// </summary>
        public GamePadButton? Direction => direction switch
        {
            1 => GamePadButton.DPadLeft,
            2 => GamePadButton.DPadRight,
            3 => GamePadButton.DPadUp,
            4 => GamePadButton.DPadDown,
            _ => null,
        };

        /// <summary>
        /// Takes a stick's event, every one of them, and tells whether to move now: as the stick is pushed, 375 ms later if
        /// it's still held, and then as often as it's pushed far (<see cref="GamePadInput.AnalogRepeatMs"/>).
        /// </summary>
        /// <param name="e">The stick's event.</param>
        /// <param name="isRepeat">Whether the move is a held stick's, not a new push.</param>
        /// <returns>The direction to move, or <c>null</c> for no move now.</returns>
        public GamePadButton? Moved(GamePadThumbStickMovedEventArgs e, out bool isRepeat)
        {
            isRepeat = false;
            int now = Environment.TickCount;
            if (now - seenAt > GoneMs)
                direction = 0;
            seenAt = now;
            switch (Follow(e, out double push))
            {
                case Push.New:
                    return Direction;
                case Push.First:
                    next = Environment.TickCount64 + GamePadInput.AnalogRepeatMs(push);
                    break;
                case Push.Held when Environment.TickCount64 >= next:
                    // One a frame at most, and none made up for after a slow one.
                    next = Math.Max(next + GamePadInput.AnalogRepeatMs(push), Environment.TickCount64);
                    break;
                default:
                    return null;
            }
            isRepeat = true;
            return Direction;
        }

        // 1 left, 2 right, 3 up, 4 down; 0 let go.
        internal int Way => direction;

        // Where the stick is in a push; and how far it's pushed past LetGo, 0 to 1.
        internal Push Follow(GamePadThumbStickMovedEventArgs e, out double push)
        {
            int now = Environment.TickCount;
            int way = 0;
            double x = Math.Abs(e.XPosition), y = Math.Abs(e.YPosition), far = Math.Max(x, y);
            push = Math.Max(0, (far - LetGo) / (1 - LetGo));
            if (far > Threshold)
                way = x >= y ? (e.XPosition > 0 ? 2 : 1) : (e.YPosition > 0 ? 3 : 4);
            if (way == 0)
            {
                if (far < LetGo)
                    direction = 0;
                return Push.None;
            }
            if (way != direction)
            {
                direction = way;
                pushedAt = now;
                repeating = false;
                return Push.New;
            }
            if (now - pushedAt < FirstRepeatMs)
                return Push.Waiting;
            if (repeating)
                return Push.Held;
            repeating = true;
            return Push.First;
        }

        // The D-pad's button raised as down, and not yet as up.
        GamePadButton? down;

        void Raise(object sender, GamePadThumbStickMovedEventArgs e)
        {
            if (e.Side != GamePadSide.Left || e.Handled || e.Source is not Interactive focused)
                return;
            if (focused.FindAncestorOfType<TileGrid>(includeSelf: true) != null)
                return;
            GamePadButton? move = Moved(e, out bool isRepeat);
            if (down is { } was && was != Direction)
            {
                down = null;
                focused.RaiseEvent(new GamePadButtonEventArgs(GamePad.ButtonUpEvent, was, false) { UserIndex = e.UserIndex });
            }
            if (move is { } button)
            {
                down = button;
                focused.RaiseEvent(new GamePadButtonEventArgs(GamePad.ButtonDownEvent, button, isRepeat) { UserIndex = e.UserIndex });
            }
            e.Handled = Direction != null;
        }
    }
}
