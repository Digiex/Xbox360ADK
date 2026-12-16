// Stops Avalonia's animations where they are, and starts them again from there, for the time the Guide is up.
// Every animation and transition takes its time from one stopwatch of Avalonia's, so stopping that stops them all; the
// frames go on, with nothing in them moving. Avalonia keeps the stopwatch private (checked against 12.2.1): it's found
// by reflection, once, and if a later version has it elsewhere the animations just go on.
using System;
using System.Diagnostics;
using System.Reflection;

namespace Adk360.Platform;

static class AnimationClock
{
    static Stopwatch avalonia;
    static bool looked;
    static double pausedAt, pausedFor;

    public static bool Paused { get; private set; }

    /// <summary>
    /// <see cref="XboxApp.Now"/> less the time the animations have been stopped for.
    /// </summary>
    public static double Now => (Paused ? pausedAt : XboxApp.Now) - pausedFor;

    public static void Pause(bool pause)
    {
        if (pause == Paused)
            return;
        if (pause)
            pausedAt = XboxApp.Now;
        else
            pausedFor += XboxApp.Now - pausedAt;
        Paused = pause;
        Stopwatch clock = Find();
        if (pause)
            clock?.Stop();
        else
            clock?.Start();
    }

    internal static Stopwatch Find()
    {
        if (looked)
            return avalonia;
        looked = true;
        try
        {
            Type context = typeof(Avalonia.Visual).Assembly.GetType("Avalonia.Media.MediaContext");
            object instance = context?.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
            avalonia = context?.GetField("_time", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(instance) as Stopwatch;
        }
        catch (Exception e)
        {
            Console.WriteLine($"AnimationClock: {e.GetType().Name}: {e.Message}");
        }
        if (avalonia == null)
            Console.WriteLine("AnimationClock: Avalonia's clock wasn't found: animations go on while the Guide is up");
        return avalonia;
    }
}
