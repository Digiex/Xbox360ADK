// The left stick as a D-pad: which way it's pushed, and when a held one moves again. TileGrid steers by it, with repeats
// of its own (TilesPerSecond); any other control gets the D-pad's button events from it, by StickDirections.IsEnabled.
//
// It's asked for, control by control: a game reads the stick itself, and a TileGrid would move twice.
using System;
using Adk360.Input;
using Avalonia;
using Avalonia.Controls;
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

        // The push under way, of the left stick and the right: one for everything that follows a stick, as a push that
        // moves the focus from a page to a grid goes on there, and isn't a new one. Id is another for each push, so a
        // follower knows that the one it saw has ended, wherever the stick was let go.
        struct Under
        {
            public int Id, Way, PushedAt;
            // The event that began it: every follower of that one event has a new push.
            public object First;
        }

        static readonly Under[] under = new Under[2];
        static int lastId;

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

        int direction, pushedAt, id;
        bool repeating;
        double next;

        static StickDirections()
        {
            // Let go, whatever has the focus and whoever handled it.
            GamePad.ThumbStickMovedEvent.AddClassHandler<TopLevel>((_, e) =>
            {
                if (Math.Max(Math.Abs(e.XPosition), Math.Abs(e.YPosition)) < LetGo)
                    End(ref under[(int)e.Side]);
            }, handledEventsToo: true);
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
                    element.AddHandler(GamePad.ThumbStickMovedEvent, own.Raise, handledEventsToo: true);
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

        // Whether the push began elsewhere, and came here with the focus.
        internal bool Joined { get; private set; }

        static void End(ref Under push)
        {
            push.Id = ++lastId;
            push.Way = 0;
            push.First = null;
        }

        // Where the stick is in a push; and how far it's pushed past LetGo, 0 to 1.
        internal Push Follow(GamePadThumbStickMovedEventArgs e, out double push)
        {
            int now = Environment.TickCount;
            int way = 0;
            ref Under current = ref under[(int)e.Side];
            if (id != current.Id)
                direction = 0;
            double x = Math.Abs(e.XPosition), y = Math.Abs(e.YPosition), far = Math.Max(x, y);
            push = Math.Max(0, (far - LetGo) / (1 - LetGo));
            if (far > Threshold)
                way = x >= y ? (e.XPosition > 0 ? 2 : 1) : (e.YPosition > 0 ? 3 : 4);
            if (way == 0)
            {
                if (far < LetGo)
                {
                    direction = 0;
                    End(ref current);
                }
                return Push.None;
            }
            if (way != direction)
            {
                if (current.Way != way)
                {
                    current.Id = ++lastId;
                    current.Way = way;
                    current.PushedAt = now;
                    current.First = e;
                }
                direction = way;
                id = current.Id;
                pushedAt = current.PushedAt;
                repeating = false;
                Joined = current.First != e;
                if (!Joined)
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
            if (e.Side != GamePadSide.Left || e.Source is not Interactive focused)
                return;
            if (e.Handled || focused.FindAncestorOfType<TileGrid>(includeSelf: true) != null)
            {
                // The focus went on to something that takes the stick itself: the button's let go.
                if (down is { } left)
                {
                    down = null;
                    focused.RaiseEvent(new GamePadButtonEventArgs(GamePad.ButtonUpEvent, left, false) { UserIndex = e.UserIndex });
                }
                return;
            }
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
