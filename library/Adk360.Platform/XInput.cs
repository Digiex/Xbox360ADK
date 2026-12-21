// The controllers on a PC: Windows' XInput, whose state has the same buttons, triggers and sticks as the console's.
using System;
using System.Runtime.InteropServices;

namespace Adk360.Input;

static class XInput
{
    // Asking for a controller that isn't there takes Windows far longer than reading one that is: an empty place is
    // looked at every two seconds, each at its own time.
    const int LookAgainMs = 2000;
    static readonly long[] lookAt = { 0, LookAgainMs / 4, LookAgainMs / 2, LookAgainMs * 3 / 4 };
    static bool missing;

    [StructLayout(LayoutKind.Sequential)]
    struct State
    {
        public uint PacketNumber;
        public ushort Buttons;
        public byte LeftTrigger, RightTrigger;
        public short LeftX, LeftY, RightX, RightY;
    }

    [DllImport("xinput1_4.dll")] static extern uint XInputGetState(uint userIndex, out State state);

    public static bool Read(int user, out GamePadState state)
    {
        state = default;
        long now = Environment.TickCount64;
        if (missing || now < lookAt[user])
            return false;
        State raw;
        try
        {
            if (XInputGetState((uint)user, out raw) != 0)
            {
                lookAt[user] = now + LookAgainMs;
                return false;
            }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            Console.WriteLine($"XInput: no controllers here ({e.GetType().Name})");
            missing = true;
            return false;
        }
        state = new GamePadState
        {
            Buttons = raw.Buttons & ~GamePadState.Guide, LeftTrigger = raw.LeftTrigger, RightTrigger = raw.RightTrigger,
            LeftX = raw.LeftX, LeftY = raw.LeftY, RightX = raw.RightX, RightY = raw.RightY,
        };
        return true;
    }
}
