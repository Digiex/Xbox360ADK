// The right stick scrolls a ScrollViewer. The wheel does already (Avalonia's own), and TileGrid scrolls itself.
//
// A page of text has nothing to focus, so the stick's event, raised at the focused element, may never pass through the
// ScrollViewer. The window takes the events nobody handled, and looks for the ScrollViewer nearest the focus: around it
// first, then among what's beside it, going up. A dialog over the page (XboxApp.Overlay) keeps the search to itself.
using System;
using System.Collections.Generic;
using Adk360.Input;
using Adk360.Platform;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace Adk360.Controls
{
    /// <summary>
    /// Scrolls Avalonia's <see cref="ScrollViewer"/> with the right stick, as far as it's pushed. <see cref="XboxTheme"/>
    /// turns it on; an app with another theme calls <see cref="Enable"/>.
    /// </summary>
    /// <remarks>
    /// The stick scrolls the <see cref="ScrollViewer"/> the focus is in, or else the one nearest to it, so a page of text
    /// with nothing to focus scrolls too. An app that uses the right stick for something else sets <c>Handled</c> in its
    /// own handler, or <see cref="IsEnabledProperty"/> to false on the <see cref="ScrollViewer"/>.
    /// </remarks>
    public sealed class StickScroll
    {
        /// <summary>
        /// Whether the right stick scrolls this <see cref="ScrollViewer"/>; true by default.
        /// </summary>
        public static readonly AttachedProperty<bool> IsEnabledProperty =
            AvaloniaProperty.RegisterAttached<StickScroll, ScrollViewer, bool>("IsEnabled", true);

        /// <summary>Gets <see cref="IsEnabledProperty"/>.</summary>
        public static bool GetIsEnabled(ScrollViewer viewer) => viewer.GetValue(IsEnabledProperty);
        /// <summary>Sets <see cref="IsEnabledProperty"/>.</summary>
        public static void SetIsEnabled(ScrollViewer viewer, bool value) => viewer.SetValue(IsEnabledProperty, value);

        /// <summary>
        /// How fast a stick pushed all the way scrolls, in pixels a second; 1500 by default. Half way is a quarter of it.
        /// </summary>
        public static double Speed { get; set; } = 1500;

        // The most time one event scrolls for: after a slow frame the page goes on, not jumps.
        const double MostMs = 50;

        static bool enabled;
        // The push under way: what it scrolls (null when there's nothing to), and when its last event was.
        static bool pushed;
        static ScrollViewer target;
        static long last;

        StickScroll()
        {
        }

        /// <summary>
        /// Turns it on for the app's windows. More calls do nothing.
        /// </summary>
        public static void Enable()
        {
            if (enabled)
                return;
            enabled = true;
            GamePad.ThumbStickMovedEvent.AddClassHandler<TopLevel>(OnMoved);
        }

        static void OnMoved(TopLevel window, GamePadThumbStickMovedEventArgs e)
        {
            if (e.Side != GamePadSide.Right || e.Handled)
                return;
            long now = Environment.TickCount64;
            if (e.XPosition == 0 && e.YPosition == 0)
            {
                pushed = false;
                target = null;
                return;
            }
            if (!pushed || target != null && !IsShown(target))
            {
                // Looked for once a push: the stick's events come every frame.
                pushed = true;
                target = Nearest(e.Source as Visual ?? window);
                last = now - 16;
            }
            if (target == null)
                return;
            double ms = Math.Min(MostMs, now - last);
            last = now;
            Vector most = Most(target);
            Vector to = target.Offset + new Vector(Step(e.XPosition, ms), -Step(e.YPosition, ms));
            target.Offset = new Vector(Math.Clamp(to.X, 0, most.X), Math.Clamp(to.Y, 0, most.Y));
            UiIdle.Input();
            e.Handled = true;
        }

        static double Step(double push, double ms) => push * Math.Abs(push) * Speed * ms / 1000;

        // How far it can scroll each way: 0 where it doesn't.
        static Vector Most(ScrollViewer viewer) => new(
            viewer.HorizontalScrollBarVisibility == Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled ? 0 : Math.Max(0, viewer.Extent.Width - viewer.Viewport.Width),
            viewer.VerticalScrollBarVisibility == Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled ? 0 : Math.Max(0, viewer.Extent.Height - viewer.Viewport.Height));

        static bool IsShown(ScrollViewer viewer) => viewer.IsEffectivelyVisible && TopLevel.GetTopLevel(viewer) != null;

        static bool Scrolls(ScrollViewer viewer)
        {
            Vector most = Most(viewer);
            return GetIsEnabled(viewer) && IsShown(viewer) && (most.X > 0.5 || most.Y > 0.5);
        }

        internal static ScrollViewer Nearest(Visual from)
        {
            for (Visual at = from; at != null; at = at.GetVisualParent())
            {
                if (at is ScrollViewer around && Scrolls(around))
                    return around;
            }
            Visual searched = null;
            for (Visual at = from; at != null; searched = at, at = at.GetVisualParent())
            {
                if (Within(at, searched) is { } beside)
                    return beside;
                // A dialog's own: the page under it stays still.
                if (at.GetVisualParent() is { } parent && parent == XboxApp.Overlay)
                    return null;
            }
            return null;
        }

        // The first in the tree under it, what has been searched left out, a level at a time.
        static ScrollViewer Within(Visual root, Visual searched)
        {
            var level = new Queue<Visual>();
            level.Enqueue(root);
            while (level.TryDequeue(out Visual at))
            {
                foreach (Visual child in at.GetVisualChildren())
                {
                    if (child == searched || !child.IsVisible)
                        continue;
                    if (child is ScrollViewer viewer && Scrolls(viewer))
                        return viewer;
                    level.Enqueue(child);
                }
            }
            return null;
        }
    }
}
