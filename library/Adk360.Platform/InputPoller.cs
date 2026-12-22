// Reads the controllers and the keystrokes (the media remote, a USB keyboard, chatpads), and a USB mouse (MouseInput.cs),
// on a thread of its own, every 8 ms, so that a button pressed and let go between two of the UI thread's frames isn't lost: a frame that takes 100 ms
// while a page is made would otherwise miss a quick tap. The thread keeps what changed, in order, in a ring made once;
// the UI thread takes all of it once a frame (GamePadInputs.Poll), under one lock, and raises the events. Nothing is
// allocated after the start.
//
// The thread runs on hardware thread 5, above normal priority. It sleeps but for about 50 us every 8 ms (reading the
// four controllers takes 33 us), so it takes under 1% of a hardware thread that the app's thread pool, the runtime's
// own threads and a video decoder share. The UI thread is on 0 and the render thread on 2.
using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace Adk360.Input;

sealed class InputPoller
{
    public const int Capacity = 256, StrokesAPoll = 16;
    const int PollMs = 8, HardwareThread = 5;

    public struct Entry
    {
        public bool IsKeystroke, Connected;
        public int User;
        public GamePadState State;
        public Keystroke Stroke;
    }

    /// <summary>
    /// Where the input comes from: the console, or a test's script.
    /// </summary>
    public interface IReader
    {
        bool ReadController(int user, out GamePadState state);
        bool ReadKeystroke(int user, out Keystroke stroke);
    }

    sealed class Console360 : IReader
    {
        public bool ReadController(int user, out GamePadState state) => GamePadInput.ReadController(user, out state);
        public bool ReadKeystroke(int user, out Keystroke stroke)
        {
            stroke = default;
            return !Adk360.Platform.XboxApp.IsDesktop && KeystrokeInput.Read(user, out stroke);
        }
    }

    readonly GamePadInputs inputs;
    readonly IReader reader;
    readonly object gate = new();
    // The ring, and each controller's state as last read: all under gate.
    readonly Entry[] ring = new Entry[Capacity];
    int first, count;
    readonly GamePadState[] latest = new GamePadState[GamePadInputs.Count];
    readonly bool[] connected = new bool[GamePadInputs.Count];
    Thread thread;
    volatile bool stopping;

    /// <param name="inputs">What the input is for: its <see cref="GamePadInputs.UserIndex"/> says which controllers
    /// are read.</param>
    /// <param name="reader">A test's input, or null for the console's.</param>
    public InputPoller(GamePadInputs inputs, IReader reader = null)
    {
        this.inputs = inputs;
        this.reader = reader ?? new Console360();
    }

    /// <summary>
    /// Whether the input is being read here; false, the UI thread reads it itself.
    /// </summary>
    public bool Running { get; internal set; }

    [DllImport("__Internal")] static extern int xenon_thread_move(int hardwareThread);

    public void Start()
    {
        thread = new Thread(Loop) { IsBackground = true, Name = "Input", Priority = ThreadPriority.AboveNormal };
        Running = true;
        thread.Start();
    }

    /// <summary>
    /// Ends the thread, and waits for it, so it isn't inside XAM as the app ends.
    /// </summary>
    public void Stop()
    {
        stopping = true;
        thread?.Join(500);
        Running = false;
    }

    void Loop()
    {
        try
        {
            if (!Adk360.Platform.XboxApp.IsDesktop && xenon_thread_move(HardwareThread) is int status && status != 0)
                Console.WriteLine($"InputPoller: xenon_thread_move({HardwareThread}) failed: 0x{status:X8}");
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            // Not the console.
        }
        bool mouse = reader is Console360 && !Adk360.Platform.XboxApp.IsDesktop;
        try
        {
            if (mouse)
                MouseInput.Start();
            while (!stopping)
            {
                PollOnce();
                if (mouse)
                    MouseInput.Read();
                Thread.Sleep(PollMs);
            }
        }
        catch (Exception e)
        {
            // The UI thread reads the input itself from here on.
            Console.WriteLine($"InputPoller: stopped: {e}");
            Running = false;
        }
    }

    internal void PollOnce()
    {
        int only = inputs.UserIndex;
        for (int user = 0; user < GamePadInputs.Count; user++)
        {
            if (only >= 0 && user != only)
            {
                // Not read: picked again later, it starts from nothing held rather than from an old state.
                lock (gate)
                    (connected[user], latest[user]) = (false, default);
                continue;
            }
            bool read = reader.ReadController(user, out GamePadState state);
            lock (gate)
            {
                // Sticks and triggers move all the time: kept only as they pass from one quarter of their way to the
                // next. The frame's last state is always given whole.
                if (read != connected[user] || (read && Changed(latest[user], state)))
                    Add(new Entry { User = user, Connected = read, State = state });
                connected[user] = read;
                latest[user] = state;
            }
        }
        for (int i = 0; i < StrokesAPoll && reader.ReadKeystroke(inputs.KeystrokeUser, out Keystroke stroke); i++)
        {
            lock (gate)
                Add(new Entry { IsKeystroke = true, Stroke = stroke });
        }
    }

    static bool Changed(in GamePadState a, in GamePadState b) =>
        a.Buttons != b.Buttons || Quarter(a.LeftTrigger) != Quarter(b.LeftTrigger) ||
        Quarter(a.RightTrigger) != Quarter(b.RightTrigger) || Quarter(a.LeftX, a.LeftY) != Quarter(b.LeftX, b.LeftY) ||
        Quarter(a.RightX, a.RightY) != Quarter(b.RightX, b.RightY);

    static int Quarter(int trigger) => (int)Math.Ceiling(GamePadInput.TriggerPosition(trigger) * 4);

    static int Quarter(int x, int y)
    {
        (double X, double Y) at = GamePadInput.StickPosition(x, y);
        return (int)Math.Ceiling(Math.Sqrt(at.X * at.X + at.Y * at.Y) * 4);
    }

    // Full, after seconds without a frame: the new entry is dropped. The controllers' last states are right either way.
    void Add(in Entry entry)
    {
        if (count == Capacity)
            return;
        ring[(first + count++) % Capacity] = entry;
    }

    /// <summary>
    /// On the UI thread: copies out everything since the last call, in order, and each controller's state now.
    /// </summary>
    /// <returns>How many entries there are.</returns>
    public int Take(Entry[] entries, GamePadState[] states, bool[] statesConnected)
    {
        lock (gate)
        {
            int taken = count;
            for (int i = 0; i < taken; i++)
                entries[i] = ring[(first + i) % Capacity];
            first = count = 0;
            Array.Copy(latest, states, states.Length);
            Array.Copy(connected, statesConnected, statesConnected.Length);
            return taken;
        }
    }
}
