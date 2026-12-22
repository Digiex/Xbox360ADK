// Which kind of device the user is on: the controller, a keyboard or the media remote, by the last thing pressed.
// GamePadInputs sets it as it takes the input, before the press's own events, so a legend already shows the right keys
// when a page the press opened comes up.
//
// Two kinds of remote work the console: the Xbox's own media remotes, and those made for Windows Media Center. A press
// comes the same from either but for its infrared code, and most of the codes are the same too. The ones only one kind
// sends tell which it is, and that's remembered: a Media Center remote's channel buttons, colour buttons and My TV to My
// Videos, and the Xbox's A, X and channel buttons.
using System;

namespace Adk360.Input;

/// <summary>
/// A kind of device a press comes from, as <see cref="LastInput.Device"/> gives it.
/// </summary>
public enum InputDevice
{
    /// <summary>A controller, or the chatpad on one.</summary>
    Controller,
    /// <summary>A USB keyboard.</summary>
    Keyboard,
    /// <summary>An infrared remote, not yet known to be the Xbox's or a Windows Media Center one.</summary>
    Remote,
    /// <summary>One of the Xbox's own media remotes, which have A, B, X and Y.</summary>
    XboxRemote,
    /// <summary>A remote for Windows Media Center: its channel up and down, Live TV and Guide buttons are A, X, B and Y,
    /// and so are green, blue, red and yellow where it has them.</summary>
    MediaCenterRemote,
}

/// <summary>
/// The kind of device that was last pressed. <c>ButtonLegend</c> draws its buttons as that device has them.
/// </summary>
/// <remarks>
/// A stick or a trigger counts as it leaves its rest, not while it's held. A chatpad counts as its controller where the
/// console says it's one; a chatpad on the controller that last pressed a button can't be told from a USB keyboard, and
/// counts as a keyboard until that controller is pressed again. Events an app raises itself don't count.
/// </remarks>
public static class LastInput
{
    /// <summary>
    /// The kind of device last pressed; <see cref="InputDevice.Controller"/> before the first press.
    /// </summary>
    public static InputDevice Device { get; private set; }

    /// <summary>
    /// Raised on the UI thread as <see cref="Device"/> changes, before the events of the press that changed it. It's
    /// static: a control takes its handler off again as it leaves the screen.
    /// </summary>
    public static event Action DeviceChanged;

    static InputDevice remote = InputDevice.Remote;

    // A press on a remote, by its infrared code: which kind it is, if this code or an earlier one tells.
    internal static void SetRemote(int code)
    {
        remote = code switch
        {
            0x12 or 0x13 or (>= 0x46 and <= 0x4A) or (>= 0x5B and <= 0x5E) => InputDevice.MediaCenterRemote,
            0x66 or 0x68 or 0x6C or 0x6D => InputDevice.XboxRemote,
            _ => remote,
        };
        Set(remote);
    }

    // The mouse has no legends of its own: whoever uses it is at the keyboard.
    internal static void PointerUsed() => Change(InputDevice.Keyboard);

    // Anything but the mouse was used.
    internal static void Set(InputDevice device)
    {
        MouseInput.OtherUsed();
        Change(device);
    }

    static void Change(InputDevice device)
    {
        if (Device == device)
            return;
        Device = device;
        try
        {
            DeviceChanged?.Invoke();
        }
        catch (Exception e)
        {
            Adk360.Platform.XboxApp.OfferToDispatcher(e);
        }
    }
}
