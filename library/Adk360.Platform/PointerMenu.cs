// The mouse's right button as a request for the menu of what's under the pointer, on a PC and on the console. The
// window offers the press to the control under the pointer first, as this event; one that has a menu for what's there
// (a TileGrid's tile, through its ItemMenu) marks it handled. Unhandled, the press is B, as it is anywhere else.
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Adk360.Input;

/// <summary>
/// The data of <see cref="PointerMenu.RequestedEvent"/>: the right button's press.
/// </summary>
public class PointerMenuEventArgs : RoutedEventArgs
{
    /// <summary>
    /// Creates the data for a press of the right button.
    /// </summary>
    /// <param name="pointer">The press.</param>
    public PointerMenuEventArgs(PointerPressedEventArgs pointer) : base(PointerMenu.RequestedEvent)
    {
        Pointer = pointer;
    }

    /// <summary>
    /// The press, for where the pointer is (<see cref="PointerEventArgs.GetPosition"/>).
    /// </summary>
    public PointerPressedEventArgs Pointer { get; }
}

/// <summary>
/// The mouse's right button on a control that has a menu for what's under the pointer.
/// </summary>
public static class PointerMenu
{
    /// <summary>
    /// The right button was pressed: raised on the control under the pointer, and bubbling from it. Set
    /// <see cref="RoutedEventArgs.Handled"/> when a menu was opened; otherwise the press is the B button.
    /// </summary>
    public static readonly RoutedEvent<PointerMenuEventArgs> RequestedEvent =
        RoutedEvent.Register<Interactive, PointerMenuEventArgs>("PointerMenuRequested", RoutingStrategies.Bubble);

    // Offers the press to what's under the pointer; whether something took it.
    internal static bool Request(PointerPressedEventArgs press)
    {
        if (press.Source is not Interactive under)
            return false;
        var request = new PointerMenuEventArgs(press);
        under.RaiseEvent(request);
        return request.Handled;
    }
}
