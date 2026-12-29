// The console's own UI over the app, as XNA's Guide gave Silverlight titles (Microsoft.Xna.Framework.GamerServices):
// XAM's message box and on-screen keyboard, its notification popups, and whether the Guide or one of XAM's dialogs is up.
//
//     Guide.ShowNotification("Download finished");
//     int? button = await Guide.ShowMessageBoxAsync("Delete this?", "It can't be brought back.", new[] { "Delete", "Keep" }, focusButton: 1);
//     string name = await Guide.ShowKeyboardAsync("Search", "Type what to look for.", "");   // null when cancelled
//
// Each is XAM's own call, P/Invoked by ordinal from xam.xex as Silverlight titles did ([DllImport("xam.xex",
// EntryPoint = "#714")]; the runtime asks the kernel for the export). XAM runs the dialog itself and writes its answer
// into memory the call was given, later, so the overlapped, the strings and the answer's buffer are native memory
// that lives until the call is done. XboxApp polls once a frame (Poll), and the task completes on the UI thread.
//
// XAM's UI shows only while the title keeps presenting (xsdk:docs/HARDWARE.md, "The Guide shows through VdSwap"), so
// while IsVisible (and for a while after XAM's notifications, for its toasts: KeepsPresenting) XboxApp presents every
// frame even when nothing changed, and the controller's input goes to XAM, not the app: what was held is let go in the
// app as XAM takes it, and none reaches the app until everything on the controller is let go after it closes. Meanwhile
// the app's animations stand still (XboxApp.PausesForGuide), and IsSystemUiOpenChanged tells the app, for what else it
// pauses, such as a video.
//
// Asking for a dialog while one is up, the Guide included, or in the 0.3 to 0.4 s after one closes, gives XAM's
// ERROR_ACCESS_DENIED at once and shows nothing (xsdk:docs/HARDWARE.md, "XAM's dialogs"): that throws
// GuideAlreadyVisibleException, as XNA's did.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace Adk360.Platform;

/// <summary>
/// The icon a message box shows (<see cref="Guide.ShowMessageBoxAsync"/>).
/// </summary>
public enum MessageBoxIcon
{
    /// <summary>No icon.</summary>
    None = 0,
    /// <summary>An error icon.</summary>
    Error = 1,
    /// <summary>A warning icon.</summary>
    Warning = 2,
    /// <summary>An alert icon.</summary>
    Alert = 3,
}

/// <summary>
/// Where on the screen the console shows its popups (<see cref="Guide.NotificationPosition"/>).
/// </summary>
public enum NotificationPosition
{
    /// <summary>The middle of the screen.</summary>
    Center = 0,
    /// <summary>The top, in the middle.</summary>
    TopCenter = 1,
    /// <summary>The bottom, in the middle.</summary>
    BottomCenter = 2,
    /// <summary>The left side, halfway down.</summary>
    CenterLeft = 4,
    /// <summary>The top left corner.</summary>
    TopLeft = 5,
    /// <summary>The bottom left corner.</summary>
    BottomLeft = 6,
    /// <summary>The right side, halfway down.</summary>
    CenterRight = 8,
    /// <summary>The top right corner.</summary>
    TopRight = 9,
    /// <summary>The bottom right corner.</summary>
    BottomRight = 10,
}

/// <summary>
/// Thrown when the app asks for one of the console's dialogs while the Guide or another dialog is showing, or in the
/// 0.3 to 0.4 s after one closes. The console shows nothing then; the app can ask again later.
/// </summary>
public sealed class GuideAlreadyVisibleException : InvalidOperationException
{
    /// <summary>
    /// Makes the exception with its standard message.
    /// </summary>
    public GuideAlreadyVisibleException()
        : base("the Guide or another of the console's dialogs is already showing")
    {
    }
}

/// <summary>
/// The console's own UI over the app: XAM's message box, on-screen keyboard and notification popups, and whether the
/// Guide or one of XAM's dialogs is up.
/// </summary>
/// <remarks>
/// <para>
/// The dialogs' tasks complete on the UI thread. While the Guide or a dialog is up, <see cref="XboxApp"/> presents every
/// frame so XAM's UI shows, and the controller's input goes to XAM, not the app: none reaches the app until every button,
/// stick and trigger is let go after it closes. The app's animations stand still meanwhile
/// (<see cref="XboxApp.PausesForGuide"/>); <see cref="IsSystemUiOpenChanged"/> tells the app, for what else it pauses.
/// </para>
/// <para>
/// Asking for a dialog while one is up, the Guide included, or just after one closes, throws
/// <see cref="GuideAlreadyVisibleException"/>. Off the console the calls throw
/// <see cref="PlatformNotSupportedException"/> (<see cref="IsAvailable"/> says so first).
/// </para>
/// </remarks>
/// <example>
/// <code>
/// int? button = await Guide.ShowMessageBoxAsync("Delete this?", "It can't be brought back.", new[] { "Delete", "Keep" }, focusButton: 1);
/// string name = await Guide.ShowKeyboardAsync("Search", "Type what to look for.", "");   // null when cancelled
/// Guide.ShowNotification("Download finished");
/// </code>
/// </example>
public static unsafe class Guide
{
    // xam.xex's exports, by ordinal (xsdk:imports/imports.txt).
    const string Xam = "xam.xex";

    // xboxkrnl.exe's: an event XAM sets as the call completes, as xsdk's xsdk_xam_prepare gives every call.
    [DllImport("xboxkrnl.exe", EntryPoint = "#209")] static extern int NtCreateEvent(uint* handle, void* attributes, uint type, int initialState);
    [DllImport("xboxkrnl.exe", EntryPoint = "#207")] static extern int NtClose(uint handle);
    [DllImport(Xam, EntryPoint = "#528")] static extern uint XamUserGetSigninState(uint userIndex);
    [DllImport(Xam, EntryPoint = "#650")] static extern nint XamNotifyCreateListener(ulong areas, uint maxVersion);
    [DllImport(Xam, EntryPoint = "#651")] static extern int XNotifyGetNext(nint listener, uint matchId, uint* id, uint* param);
    [DllImport(Xam, EntryPoint = "#652")] static extern void XNotifyPositionUI(uint position);
    [DllImport(Xam, EntryPoint = "#656")]
    static extern void XNotifyQueueUI(uint type, uint userIndex, ulong priority, char* text, void* context);
    [DllImport(Xam, EntryPoint = "#705")]
    static extern uint XamShowKeyboardUI(uint userIndex, uint flags, char* defaultText, char* title, char* description,
        char* text, uint textChars, Overlapped* overlapped);
    [DllImport(Xam, EntryPoint = "#714")]
    static extern uint XamShowMessageBoxUI(uint userIndex, char* title, char* text, uint buttonCount, char** buttons,
        uint focusButton, uint flags, uint* pressed, Overlapped* overlapped);

    // XAM's overlapped (xsdk:include/xsdk/kernel.h): Result stays ERROR_IO_PENDING until the call is done.
    [StructLayout(LayoutKind.Sequential)]
    struct Overlapped
    {
        public uint Result, Length, Context, Event, CompletionRoutine, CompletionContext, ExtendedError;
    }

    const uint ErrorSuccess = 0, ErrorAccessDenied = 5, ErrorIoPending = 997;
    // XN_SYS_UI: its parameter 1 as the Guide or a dialog opens, 0 as it closes (xsdk:src/system_ui.c).
    const uint XnSysUi = 9, NotifyMaxVersion = 10;
    // XN_SYS_SIGNINCHANGED: a profile signed in or out, its parameter the controllers whose sign-in changed, a bit
    // each (xenia:src/xenia/xbox.h, kXNotificationSystemSignInChanged).
    const uint XnSysSigninChanged = 0x0A;

    // The notifications XAM may show a toast with: its UI closing, a sign-in, a storage device or a controller that came
    // or went, the connection to Xbox LIVE, an invitation, finished content or a friend's request. The others come and
    // go without one (a friend's presence, the music's state, the profile's settings), some of them every few seconds,
    // and mustn't keep a still screen drawing.
    internal static bool MayToast(uint id) => id is XnSysUi or XnSysSigninChanged or 0x0B or 0x12 or 0x02000001 or
        0x02000002 or 0x02000003 or 0x02000007 or 0x04000002;
    /// <summary>
    /// The most buttons a message box takes: 3.
    /// </summary>
    public const int MaxButtons = 3;
    // The most characters the box's title or a button, and its text, may have: XAM keeps no end mark for more.
    const int MaxLabel = 42, MaxText = 383;

    static nint listener;
    static bool listening, noXam, open;
    static readonly List<Call> calls = new();

    // Whether a dialog the app or the kit asked for is still up.
    internal static bool HasDialogs => calls.Count > 0;

    /// <summary>
    /// Whether the Guide or one of XAM's dialogs is showing, or a dialog the app asked for hasn't been answered yet.
    /// </summary>
    public static bool IsVisible => open || calls.Count > 0;

    /// <summary>
    /// Whether XAM may be drawing over the app: while <see cref="IsVisible"/>, and for 8 s after the app starts and after
    /// a notification of XAM's that can come with a toast ("Player1 signed in"), or the app's own
    /// (<see cref="ShowNotification(string, int)"/>). A toast moves only as the app
    /// presents frames, so while this is true <see cref="XboxApp"/> presents every frame, even when nothing changed.
    /// </summary>
    public static bool KeepsPresenting => IsVisible || Environment.TickCount64 - toastSince < ToastMs ||
        Environment.TickCount64 < Volatile.Read(ref notificationsUntil);

    // Longer than XAM's toasts show.
    const int ToastMs = 8000;
    static long toastSince = Environment.TickCount64;

    /// <summary>
    /// Whether XAM says its UI is up: the Guide, or a dialog XAM has opened.
    /// </summary>
    public static bool IsSystemUiOpen => open;

    /// <summary>
    /// Raised on the UI thread, from <see cref="Poll"/>, when <see cref="IsSystemUiOpen"/> changes: true as the Guide
    /// or one of XAM's dialogs opens, false as it closes. An app pauses its video or its game here. The kit's and the
    /// app's animations stand still by themselves (<see cref="XboxApp.PausesForGuide"/>).
    /// </summary>
    public static event Action<bool> IsSystemUiOpenChanged;

    /// <summary>
    /// Whether the console's dialogs can be shown: false off the console (a PC build of an app).
    /// </summary>
    public static bool IsAvailable
    {
        get
        {
            Listen();
            return !noXam;
        }
    }

    /// <summary>
    /// Shows the console's message box.
    /// </summary>
    /// <param name="title">The box's title: the console shows 42 characters.</param>
    /// <param name="text">The message: the console shows 383 characters.</param>
    /// <param name="buttons">The buttons' labels: 1 to <see cref="MaxButtons"/>, 42 characters each.</param>
    /// <param name="focusButton">The index of the button selected first.</param>
    /// <param name="icon">The icon the box shows.</param>
    /// <param name="userIndex">The user (0-3) whose controller answers; -1, the default, for the controller that last
    /// pressed a button (<see cref="Adk360.Input.GamePadInputs.LastUserIndex"/>), or before any has, the first user
    /// signed in (user 0 when nobody is).</param>
    /// <returns>The index of the button pressed, or null when the box was cancelled with B.</returns>
    /// <exception cref="ArgumentException"><paramref name="buttons"/> has none, or more than
    /// <see cref="MaxButtons"/>.</exception>
    /// <exception cref="GuideAlreadyVisibleException">The Guide or another dialog is up.</exception>
    /// <exception cref="PlatformNotSupportedException">This isn't the console.</exception>
    public static Task<int?> ShowMessageBoxAsync(string title, string text, IReadOnlyList<string> buttons,
        int focusButton = 0, MessageBoxIcon icon = MessageBoxIcon.None, int userIndex = -1)
    {
        if (buttons == null || buttons.Count == 0 || buttons.Count > MaxButtons)
            throw new ArgumentException($"a message box takes 1 to {MaxButtons} buttons", nameof(buttons));
        Call call = Call.Begin(sizeof(uint));
        char** labels = (char**)call.Alloc(buttons.Count * sizeof(char*));
        for (int i = 0; i < buttons.Count; i++)
            labels[i] = call.String(buttons[i], MaxLabel);
        uint returned = XamShowMessageBoxUI(User(userIndex), call.String(title, MaxLabel), call.String(text, MaxText), (uint)buttons.Count,
            labels, (uint)Math.Clamp(focusButton, 0, buttons.Count - 1), (uint)icon, (uint*)call.Answer, call.Overlapped);
        var answer = new TaskCompletionSource<int?>(TaskCreationOptions.RunContinuationsAsynchronously);
        call.Done = result => answer.SetResult(result == ErrorSuccess ? (int)*(uint*)call.Answer : null);
        call.Start(returned);
        return answer.Task;
    }

    /// <summary>
    /// Shows the console's on-screen keyboard.
    /// </summary>
    /// <param name="title">The keyboard's title.</param>
    /// <param name="description">The line under the title, saying what to type.</param>
    /// <param name="defaultText">The text the keyboard starts with.</param>
    /// <param name="maxLength">The most characters the text may have.</param>
    /// <param name="userIndex">The user (0-3) whose controller types; -1, the default, for the controller that last
    /// pressed a button (<see cref="Adk360.Input.GamePadInputs.LastUserIndex"/>), or before any has, the first user
    /// signed in (user 0 when nobody is).</param>
    /// <returns>The text accepted, or null when the keyboard was cancelled.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxLength"/> is less than 1.</exception>
    /// <exception cref="GuideAlreadyVisibleException">The Guide or another dialog is up.</exception>
    /// <exception cref="PlatformNotSupportedException">This isn't the console.</exception>
    public static Task<string> ShowKeyboardAsync(string title, string description, string defaultText = "",
        int maxLength = 256, int userIndex = -1)
    {
        if (maxLength < 1)
            throw new ArgumentOutOfRangeException(nameof(maxLength));
        if (XboxApp.IsDesktop && DesktopKeyboard != null)
            return DesktopKeyboard(title, description, defaultText, maxLength);
        Call call = Call.Begin((maxLength + 1) * sizeof(char));
        char* text = (char*)call.Answer;
        uint returned = XamShowKeyboardUI(User(userIndex), 0, call.String(defaultText), call.String(title),
            call.String(description), text, (uint)(maxLength + 1), call.Overlapped);
        var answer = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        call.Done = result => answer.SetResult(result == ErrorSuccess ? new string(text, 0, Length(text, maxLength)) : null);
        call.Start(returned);
        return answer.Task;
    }

    /// <summary>
    /// The icon <see cref="ShowNotification(string, int)"/> shows by default: a star.
    /// </summary>
    public const int StarNotification = 14;

    // XAM may read a popup's text after the call has returned, so the last few keep theirs; never freed.
    const int NotificationTexts = 8, MaxNotification = 119;
    static readonly object notificationLock = new();
    static char* notificationTexts;
    static int nextNotification;
    static long notificationsUntil;

    static NotificationPosition? notificationPosition;

    /// <summary>
    /// Where on the screen the console shows popups while the app runs: <see cref="ShowNotification(string, int)"/>'s
    /// and the console's own (a friend signing in, an achievement). Null until the app sets it: the console's own place.
    /// Setting null changes nothing.
    /// </summary>
    /// <remarks>
    /// The console keeps one position for the whole app, not one for each popup: a popup already waiting behind others
    /// comes up where the position is by then. Off the console the value is kept and nothing else happens.
    /// </remarks>
    public static NotificationPosition? NotificationPosition
    {
        get => notificationPosition;
        set
        {
            if (value is not { } position)
                return;
            lock (notificationLock)
            {
                notificationPosition = position;
                try
                {
                    XNotifyPositionUI((uint)position);
                }
                catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
                {
                }
            }
        }
    }

    /// <summary>
    /// Shows one of the console's notification popups at a place on the screen: sets
    /// <see cref="NotificationPosition"/>, which stays for the popups after it, and shows it as
    /// <see cref="ShowNotification(string, int)"/> does.
    /// </summary>
    /// <param name="text">The text, a short line: at most 119 characters are given to the console.</param>
    /// <param name="position">Where the console shows this popup and the ones after it.</param>
    /// <param name="type">The console's number for the kind of notification, which sets its icon.</param>
    /// <returns>True on the console, which doesn't say whether it shows it; false off it.</returns>
    public static bool ShowNotification(string text, NotificationPosition position, int type = StarNotification)
    {
        lock (notificationLock)
        {
            if (position != notificationPosition)
                NotificationPosition = position;
            return ShowNotification(text, type);
        }
    }

    /// <summary>
    /// Shows one of the console's notification popups, as for a friend signing in: an icon and a line of text that come up
    /// over the app and go by themselves. Nothing is asked and the controller stays the app's. Several are shown one
    /// after another.
    /// </summary>
    /// <remarks>
    /// Can be called from any thread, while <see cref="XboxApp"/> runs. A user who has turned notifications off in the
    /// console's settings sees none, and the app isn't told, so a popup mustn't be the only place something is said.
    /// </remarks>
    /// <param name="text">The text, a short line: at most 119 characters are given to the console.</param>
    /// <param name="type">The console's number for the kind of notification, which sets its icon.</param>
    /// <returns>True on the console, which doesn't say whether it shows it; false off it.</returns>
    public static bool ShowNotification(string text, int type = StarNotification)
    {
        const uint AnyUser = 0xFF;
        const ulong HighPriority = 2;
        text ??= "";
        lock (notificationLock)
        {
            if (notificationTexts == null)
                notificationTexts = (char*)NativeMemory.AllocZeroed(NotificationTexts * (MaxNotification + 1), sizeof(char));
            char* line = notificationTexts + nextNotification * (MaxNotification + 1);
            int length = Math.Min(text.Length, MaxNotification);
            text.AsSpan(0, length).CopyTo(new Span<char>(line, length));
            line[length] = '\0';
            try
            {
                // It returns nothing (xsdk:include/xsdk/kernel.h).
                XNotifyQueueUI((uint)type, AnyUser, HighPriority, line, null);
            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
            {
                return false;
            }
            nextNotification = (nextNotification + 1) % NotificationTexts;
            // It moves only as the app presents frames (KeepsPresenting), and waits for the ones before it.
            long now = Environment.TickCount64;
            Volatile.Write(ref notificationsUntil, Math.Min(Math.Max(now, notificationsUntil) + ToastMs, now + NotificationTexts * ToastMs));
            return true;
        }
    }

    /// <summary>
    /// On a PC (<see cref="XboxApp.RunDesktop{TApp}"/>), where there's no console's keyboard: what
    /// <see cref="ShowKeyboardAsync"/> shows, given the title, the description, the text to start with and the most
    /// characters. Adk360.Controls' OverlayKeyboard has one.
    /// </summary>
    public static Func<string, string, string, int, Task<string>> DesktopKeyboard { get; set; }

    /// <summary>
    /// Takes XAM's notifications and completes the dialogs that have been answered. <see cref="XboxApp"/> calls it once a
    /// frame on the UI thread; an app calls it only from a frame loop of its own.
    /// </summary>
    public static void Poll()
    {
        Listen();
        if (listener != 0)
        {
            uint id, param;
            while (XNotifyGetNext(listener, 0, &id, &param) != 0)
            {
                if (MayToast(id))
                    toastSince = Environment.TickCount64;
                if (id == XnSysUi)
                    SetOpen(param != 0);
                Raise(id, param);
            }
        }
        for (int i = calls.Count - 1; i >= 0; i--)
        {
            Call call = calls[i];
            uint result = Volatile.Read(ref call.Overlapped->Result);
            if (result == ErrorIoPending)
                continue;
            calls.RemoveAt(i);
            call.Finish(result);
        }
    }

    // Whether the app's handlers are left out: while it's ending, with the crash box up (XboxApp.ShowCrash).
    internal static bool Quiet { get; set; }

    internal static void SetOpen(bool now)
    {
        if (open == now)
            return;
        open = now;
        if (Quiet)
            return;
        try
        {
            IsSystemUiOpenChanged?.Invoke(now);
        }
        catch (Exception e)
        {
            XboxApp.OfferToDispatcher(e);
        }
    }

    [DllImport(Xam, EntryPoint = "#504")] static extern uint XMsgCancelIORequest(Overlapped* overlapped, int wait);

    /// <summary>
    /// Asks XAM to take down the dialogs the app asked for, as if they had been cancelled, each once. Their tasks end as it
    /// does.
    /// </summary>
    internal static void CancelDialogs()
    {
        foreach (Call call in calls)
        {
            if (call.Cancelled)
                continue;
            call.Cancelled = true;
            XMsgCancelIORequest(call.Overlapped, 0);
        }
    }

    static void Listen()
    {
        if (listening)
            return;
        listening = true;
        try
        {
            listener = XamNotifyCreateListener(ulong.MaxValue, NotifyMaxVersion);
            if (listener == 0)
                Console.WriteLine("Guide: XamNotifyCreateListener failed");
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            noXam = true;
        }
    }

    static uint User(int userIndex)
    {
        if (userIndex >= 0)
            return (uint)userIndex;
        // Whoever is asking for it: the dialog answers to one controller only.
        if (XboxApp.GamePads is { LastUserIndex: >= 0 } pads && pads.IsConnected(pads.LastUserIndex))
            return (uint)pads.LastUserIndex;
        for (uint user = 0; user < 4; user++)
        {
            if (XamUserGetSigninState(user) != 0)
                return user;
        }
        return 0;
    }

    static int Length(char* text, int max)
    {
        int length = 0;
        while (length < max && text[length] != '\0')
            length++;
        return length;
    }

    // One call's native memory: its overlapped, the answer's buffer and the strings it was given, freed once XAM is
    // done with them.
    sealed class Call
    {
        public Overlapped* Overlapped;
        public void* Answer;
        public Action<uint> Done;
        public bool Cancelled;
        readonly List<nint> blocks = new();

        public static Call Begin(int answerBytes)
        {
            Listen();
            if (noXam)
                throw new PlatformNotSupportedException("the console's dialogs need XAM: this isn't the console");
            if (open)
                throw new GuideAlreadyVisibleException();
            var call = new Call();
            call.Overlapped = (Overlapped*)call.Alloc(sizeof(Overlapped));
            call.Overlapped->Result = ErrorIoPending;
            // A notification event (type 0), unset, as xsdk's calls have; closed with the call.
            if (NtCreateEvent(&call.Overlapped->Event, null, 0, 0) < 0)
                call.Overlapped->Event = 0;
            call.Answer = call.Alloc(answerBytes);
            return call;
        }

        public void* Alloc(int bytes)
        {
            void* block = NativeMemory.AllocZeroed((nuint)Math.Max(bytes, 1));
            blocks.Add((nint)block);
            return block;
        }

        /// <summary>
        /// The string as XAM takes it: UTF-16, big-endian as the console's chars are, ending in 0.
        /// </summary>
        public char* String(string value, int max = int.MaxValue)
        {
            value ??= "";
            if (value.Length > max)
                value = value.Substring(0, max);
            char* chars = (char*)Alloc((value.Length + 1) * sizeof(char));
            value.AsSpan().CopyTo(new Span<char>(chars, value.Length));
            return chars;
        }

        public void Start(uint returned)
        {
            if (returned == ErrorIoPending)
            {
                calls.Add(this);
                return;
            }
            // Done at once: refused (another dialog up), or an answer already.
            if (returned == ErrorAccessDenied)
            {
                Free();
                throw new GuideAlreadyVisibleException();
            }
            Overlapped->Result = returned;
            Finish(returned);
        }

        public void Finish(uint result)
        {
            try
            {
                Done(result);
            }
            finally
            {
                Free();
            }
        }

        void Free()
        {
            if (Overlapped != null && Overlapped->Event != 0)
            {
                NtClose(Overlapped->Event);
                Overlapped->Event = 0;
            }
            foreach (nint block in blocks)
                NativeMemory.Free((void*)block);
            blocks.Clear();
        }
    }

    /// <summary>
    /// Raised on the UI thread, from <see cref="Poll"/>, for each of XAM's notifications: its id and its parameter
    /// (such as 9, the Guide or a dialog opening or closing, and 0x0A, a sign-in changing). The kit reads XAM's one
    /// listener for every area, so an app that wants a notification takes it here rather than making a listener of
    /// its own.
    /// </summary>
    public static event Action<uint, uint> Notified;

    /// <summary>
    /// Raised on the UI thread, from <see cref="Poll"/>, when a profile signs in or out, from the Guide, a sign-in
    /// dialog or the console signing one in at the start: its parameter has a bit for each controller (bit 0 the
    /// first) whose sign-in changed. XAM's sign-in reads after it see the new state.
    /// </summary>
    public static event Action<uint> SigninChanged;

    // A handler's exception goes to the dispatcher, as the controllers' events' do (XboxApp), so the next
    // notifications still reach the app.
    static void Raise(uint id, uint param)
    {
        if (Quiet)
            return;
        try
        {
            Notified?.Invoke(id, param);
            if (id == XnSysSigninChanged)
                SigninChanged?.Invoke(param);
        }
        catch (Exception e)
        {
            XboxApp.OfferToDispatcher(e);
        }
    }
}
