// The mouse in a tile grid: the tile under the pointer is selected as the pointer moves over it, a click is A on it, the
// right button asks for the tile's menu (ItemMenu) where the page has one, and the wheel scrolls the grid, a line a notch.
using System;
using Adk360.Input;
using Adk360.Platform;
using Avalonia;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;

namespace Adk360.Controls
{
    public partial class TileGrid
    {
        // Where the pointer last was, in the window: tiles scrolling under a pointer that's still don't take the
        // selection from the keyboard or the controller.
        static Point pointerAt = new Point(double.NaN, double.NaN);
        int pressedTile = -1;

        void TakeMouse()
        {
            // For the pointer to be over the grid between its tiles too, for the wheel.
            viewport.Background = Brushes.Transparent;
            AddHandler(PointerMovedEvent, (_, e) =>
            {
                Point at = e.GetPosition(null);
                if (at == pointerAt)
                    return;
                pointerAt = at;
                PointAt(TileAt(e));
            });
            AddHandler(PointerPressedEvent, (_, e) =>
            {
                if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
                    return;
                pressedTile = TileAt(e);
                PointAt(pressedTile);
                Focus();
                e.Handled = true;
            });
            AddHandler(PointerReleasedEvent, (_, e) =>
            {
                int tile = pressedTile;
                pressedTile = -1;
                if (e.InitialPressMouseButton != MouseButton.Left || tile < 0)
                    return;
                e.Handled = true;
                if (tile != TileAt(e) || tile >= items.Count)
                    return;
                Select(tile, true);
                RaiseEvent(new GamePadButtonEventArgs(GamePad.ButtonDownEvent, GamePadButton.A, false) { UserIndex = 0 });
                RaiseEvent(new GamePadButtonEventArgs(GamePad.ButtonUpEvent, GamePadButton.A, false) { UserIndex = 0 });
            });
            // The right button on a tile: the tile is selected and offered to the page (ItemMenu). Not taken, it's B.
            AddHandler(PointerMenu.RequestedEvent, (_, e) =>
            {
                int tile = ItemMenu == null ? -1 : TileAt(e.Pointer);
                if (tile < 0 || tile >= items.Count)
                    return;
                PointAt(tile);
                var args = new ItemEventArgs(items[tile], GamePadButton.B);
                ItemMenu(this, args);
                e.Handled = args.Handled;
            });
            AddHandler(PointerWheelChangedEvent, (_, e) =>
            {
                double notches = e.Delta.Y != 0 ? e.Delta.Y : e.Delta.X;
                double view = Direction == ScrollDirection.Horizontal ? ActualWidth : ActualHeight;
                double end = Math.Max(0, LineCount * Step - Spacing - view);
                double target = Math.Round(Math.Clamp(offset - notches * Step, 0, end));
                if (items.Count == 0 || end <= 0)
                    return;
                e.Handled = true;
                if (target == offset)
                    return;
                UiIdle.Input();
                EndQuick();
                ScrollToOffset(target, true);
                PointAt(TileAt(e));
            });
        }

        // Selects the tile where it is: a tile half in view isn't scrolled in, or the next would be under the pointer.
        void PointAt(int tile)
        {
            if (tile < 0)
                return;
            UiIdle.Input();
            if (!focused)
                Focus();
            if (tile != selectedIndex)
            {
                EndQuick();
                Select(tile, false, scrollToIt: false);
            }
        }

        // The tile under the pointer, or -1 between and past the tiles. A scroll under way counts as done.
        int TileAt(PointerEventArgs e)
        {
            Point at = e.GetPosition(viewport);
            if (viewport.Clip is RectangleGeometry clip && !clip.Rect.Contains(at))
                return -1;
            bool horizontal = Direction == ScrollDirection.Horizontal;
            double x = at.X + (horizontal ? offset : 0), y = at.Y + (horizontal ? 0 : offset);
            if (x < 0 || y < 0)
                return -1;
            int column = (int)(x / StepX), row = (int)(y / StepY);
            if (x - column * StepX > Width0 || y - row * StepY > TileHeight)
                return -1;
            int line = horizontal ? column : row, within = horizontal ? row : column;
            int index = line * Lines + within;
            return within < Lines && index < items.Count ? index : -1;
        }
    }
}
