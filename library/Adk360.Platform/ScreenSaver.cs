// Keeps the console from dimming the screen, which it does after a few minutes without a button pressed, and from turning
// itself off after some hours of that, both as the dashboard's settings have them. A video player sets it while it plays,
// as the dashboard does.
//
// XAM's own calls, P/Invoked by ordinal from xam.xex as Guide.cs does. 416 turns one of the things XAM does when no one
// has pressed a button for a while on or off for this title: 0 is the dimming, and with it off XAM doesn't turn the
// console off either, nor warn that it will. 417 starts the time without a button again, which also brings a dimmed screen
// back. It has to come before the dimming is let back: the time goes on counting meanwhile, and after a film the screen
// would dim, or the console go off, at once. XAM lets everything back itself when a title ends.
using System;
using System.Runtime.InteropServices;

namespace Adk360.Platform;

/// <summary>
/// The console's screen dimming, which comes after a few minutes without a button pressed and protects the TV from a
/// still picture. An app that shows something moving without buttons, such as a video, holds it off meanwhile:
/// <code>
/// player.StateChanged += state =&gt; ScreenSaver.Suppressed = state == MediaState.Playing;
/// </code>
/// </summary>
public static class ScreenSaver
{
    static readonly object sync = new();
    static bool suppressed;

    /// <summary>
    /// Whether the console leaves the screen undimmed, and itself on, however long no button is pressed. False at the
    /// start. Setting it true also brings a dimmed screen back; setting it false starts the time to the next dimming
    /// afresh. The app's end lets the dimming back by itself. Does nothing off the console.
    /// </summary>
    public static bool Suppressed
    {
        get => suppressed;
        set
        {
            lock (sync)
            {
                if (value == suppressed)
                    return;
                suppressed = value;
                try
                {
                    if (value)
                        SetIdleAction(Dimming, 0);
                    RestartIdleTime();
                    if (!value)
                        SetIdleAction(Dimming, 1);
                }
                catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
                {
                    // Not on the console.
                }
            }
        }
    }

    // Something XAM doesn't see was used, such as a mouse: the time without a button starts again.
    internal static void Used()
    {
        try
        {
            RestartIdleTime();
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            // Not on the console.
        }
    }

    const uint Dimming = 0;

    [DllImport("xam.xex", EntryPoint = "#416")] static extern uint SetIdleAction(uint kind, uint enable);
    [DllImport("xam.xex", EntryPoint = "#417")] static extern uint RestartIdleTime();
}
