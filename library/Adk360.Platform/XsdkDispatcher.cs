// The UI thread's dispatcher for xsdk: XboxApp.Run's loop is the loop, and pumps it once a frame. Avalonia's own
// dispatchers wait in a loop of their own for their timers and signals; under Run's loop, which only runs the
// dispatcher's jobs, nothing told Avalonia a DispatcherTimer was due, so timers fired only when input woke the
// dispatcher. Here Pump does it: a due timer raises Timer, which queues the timer's job, and a Signal raises Signaled.
using System;
using System.Diagnostics;
using System.Threading;
using Avalonia.Threading;

namespace Adk360.Platform;

sealed class XsdkDispatcher : IDispatcherImpl
{
    readonly Thread thread = Thread.CurrentThread;
    readonly Stopwatch clock = Stopwatch.StartNew();
    long due = long.MaxValue;
    volatile bool signaled;

    public bool CurrentThreadIsLoopThread => Thread.CurrentThread == thread;
    public long Now => clock.ElapsedMilliseconds;
    public event Action Signaled;
    public event Action Timer;

    /// <summary>
    /// From any thread: jobs are waiting.
    /// </summary>
    public void Signal() => signaled = true;

    /// <summary>
    /// When the next timer is due, on Now's clock; null when none is.
    /// </summary>
    public void UpdateTimer(long? dueTimeInMs) => Volatile.Write(ref due, dueTimeInMs ?? long.MaxValue);

    /// <summary>
    /// On the UI thread, before the dispatcher's jobs run.
    /// </summary>
    public void Pump()
    {
        if (Now >= Volatile.Read(ref due))
        {
            Volatile.Write(ref due, long.MaxValue);
            Timer?.Invoke();
        }
        if (signaled)
        {
            signaled = false;
            Signaled?.Invoke();
        }
    }
}
