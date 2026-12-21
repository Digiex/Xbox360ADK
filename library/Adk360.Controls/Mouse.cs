// Clicks, on a PC (XboxApp.RunDesktop), for the kit's controls that aren't tile grids.
using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace Adk360.Controls
{
    /// <summary>
    /// Clicks with a PC's mouse, for controls made for a controller.
    /// </summary>
    public static class Mouse
    {
        /// <summary>
        /// Does something when the control is clicked with the left button: pressed and let go over it. The focus stays
        /// where it is.
        /// </summary>
        /// <param name="control">The control. A panel or border with no background gets a transparent one, so that it's
        /// clicked between what it holds too.</param>
        /// <param name="click">What to do.</param>
        public static void Clicked(Control control, Action click)
        {
            if (control is Panel { Background: null } panel)
                panel.Background = Brushes.Transparent;
            else if (control is Border { Background: null } border)
                border.Background = Brushes.Transparent;
            control.Cursor = new Cursor(StandardCursorType.Hand);
            bool pressed = false;
            control.PointerPressed += (_, e) =>
            {
                if (!e.GetCurrentPoint(control).Properties.IsLeftButtonPressed)
                    return;
                pressed = true;
                e.Handled = true;
            };
            control.PointerReleased += (_, e) =>
            {
                if (!pressed || e.InitialPressMouseButton != MouseButton.Left)
                    return;
                pressed = false;
                e.Handled = true;
                if (new Rect(control.Bounds.Size).Contains(e.GetPosition(control)))
                    click();
            };
        }
    }
}
