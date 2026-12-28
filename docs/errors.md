# Errors and logs

## The log

Everything the app writes with `Console.WriteLine`, and what the kit and the runtime say, goes to `default.log` beside
`default.xex` on the console. The run before's is `default.log.last`. `dotnet run` prints it as the app runs in xenia, and
brings it back from a devkit.

## When something doesn't work

| What happens | Why, and what to do |
|---|---|
| A `Button`, `TextBox` or `ListBox` draws nothing | in 1.3.1 and before `XboxTheme` has no templates for Avalonia's own controls: use the kit's [controls](controls.md), or `SimpleTheme` ([Your own app](getting-started.md#your-own-app)). After 1.3.1 it has them for [these](controls.md#avalonias-own-controls); a `Menu`, a `DatePicker`, a `TreeView` and the other controls not listed there take `SimpleTheme`'s template by themselves |
| The D-pad doesn't move between Avalonia's controls, or A doesn't press one | nothing has the focus yet: give one of them the focus with `FocusHelper.Focus`. Under `SimpleTheme`, call `PadKeys.Enable()` too ([Avalonia's own controls](controls.md#avalonias-own-controls)) |
| Characters show as empty boxes, or not at all | the app's font hasn't got them: add one that has ([Fonts](fonts.md)) |
| Every HTTPS request fails | the package's `ssl` folder wasn't copied to the console, or the console's clock is wrong ([HTTPS](networking.md#https)). The log says which |
| Video or sound throws a `MediaException` | the message says why. Without `<Adk360Media>true</Adk360Media>` in the project there's no `adkmedia.dll` ([Media playback](media.md)) |
| It fails on the console after an update | files of the old version are still there: the host loads every DLL beside `default.xex`. Copy to an empty folder, or delete what `files.txt` doesn't list |
| The controller does nothing | nothing has the focus. `FocusHelper.Focus(control)` gives it once the control is shown ([Focus](controls.md#focus)) |
| A timer stops | its `Tick` threw: Avalonia stops it without a word (below) |
| It starts slowly | the console compiles the app's code as it runs: a Debug build, or one with `Adk360Aot=false`. Build in Release, and record an [AOT profile](aot.md#compiled-from-a-profile) |
| The build warns `ADK1003` | a library the app references couldn't be compiled ahead of time; it runs through the JIT, and the app works as it did. The warning has the reason ([Ahead of time](aot.md#building-an-app-ahead-of-time)) |
| The first start shows "Compiling, please wait" | the PC couldn't compile the app's code (the build warned, `ADK1002`), so the console does, once ([Ahead of time](aot.md#when-the-pc-cant-compile-the-consoles-first-start)) |
| `dotnet run` says no xenia is set | `adk360 configure --xenia <path>` ([Run it](getting-started.md#3-run-it)) |
| Files can't be written in xenia | started by hand it needs `--allow_game_relative_writes=true`; `dotnet run` passes it |

An app can behave differently in xenia than on a console, so check there too before calling something the app's fault or the kit's.
[Report a problem](https://github.com/Digiex/Xbox360ADK/issues) with the log.

## Unhandled exceptions

An exception the app's code throws on the UI thread, and doesn't catch, ends the app by default: `XboxApp.Run` writes
it to the log as `XboxApp: unhandled: ...`, finishes the frame in flight, closes a media player that's still open,
tells the user in the console's message box ([below](#when-the-app-ends-by-itself)), and returns 1, and the host goes
back to the dashboard.

An app that should keep running handles such exceptions with Avalonia's `Dispatcher.UIThread.UnhandledException`
and sets `e.Handled`:

```csharp
static Control Start()
{
    // Here, in the content function: Avalonia is set up by now, not yet in Main before XboxApp.Run.
    Dispatcher.UIThread.UnhandledException += (_, e) =>
    {
        Console.WriteLine($"unhandled: {e.Exception}");
        e.Handled = true;
    };
    return new MainView();
}

public static int Main(string[] args) => XboxApp.Run<App>(Start);
```

The event sees every exception thrown on the UI thread:

- **In a dispatcher job:** a callback given to `Dispatcher.UIThread.Post`, a continuation after an `await` on the UI
  thread, and layout. Avalonia offers these to the event itself.
- **In a handler the frame loop calls:** `XboxApp.Frame`, `XboxApp.FirstPresented`, and the controllers' routed events
  (`GamePad.ButtonDown` and the others) that `XboxApp.Run` raises from the controllers' states. The kit catches these and
  rethrows each, with its stack trace, in a dispatcher job of the highest priority, which runs before the frame's other
  jobs (for `FirstPresented`, which is raised after them, in the next frame).
  The handler that threw doesn't stop the others: the rest of the frame's `Frame` handlers and the rest of the
  controller's events are still raised, and a press is raised once, not again every frame.

The event doesn't see an exception thrown by a `DispatcherTimer`'s `Tick` handler. Avalonia (12.2.1) keeps it in the
tick's task, which nothing awaits, and the timer stops for good. A `Tick` handler that may throw should catch its own
exceptions. To send one to the event, rethrow it in a posted job:
`Dispatcher.UIThread.Post(ExceptionDispatchInfo.Capture(e).Throw, DispatcherPriority.Send)`.

The event doesn't see exceptions on other threads. .NET's `AppDomain.CurrentDomain.UnhandledException` reports those,
but the process ends after them. `TaskScheduler.UnobservedTaskException` reports a failed task that nothing awaited.

A failed render (an exception on the render thread) still ends the app, with `XboxApp: render failed: ...` in the log.

### When the app ends by itself

The user sees why in the console's own message box, with an error icon: the app's name, the exception's type and
message, the first lines of where it was thrown, the exit code and where the log is.

- **An exception on the UI thread** that nothing handled, also one thrown as the app makes its content: the box comes at
  once, over the app's last frame, and the app ends when it's answered, or after two minutes. Nothing of the app's runs
  meanwhile but the drawing.
- **An end the host makes** (an exception on another thread, the JIT's pool full, a failed assertion or an abort in the
  runtime, an exit with another status than 0) can't show a box as it happens. Its reason is written to
  `game:\last-exit.txt`, by the host or the kit, and the box comes over the first frame of the app's next start. The file
  is deleted as it's read.
- **No box comes** after a fault in native code that stops the title in the console's own crash screen, a hang or the
  power switch, as nothing is written then. Nor does one when the app ends before its first frame at every start: the
  app itself shows the box, so the reason is in the file and the log only.
- **An app that ends again and again** soon after it starts shows the box three times in a row, and then ends without
  one until it has run for a minute (`game:\crash-boxes.txt` holds the count).

```csharp
XboxApp.ShowsCrashBox = false;                             // no box at all
XboxApp.CrashText.Title = "{0} on pysähtynyt";             // the texts, in the app's language (CrashText)
XboxApp.Crashed += (_, e) =>                               // before the box: e.Exception, or e.WasLastRun
    Log.Write($"{e.Reason}\n{e.Details}");                 // e.ShowsBox = false leaves this one out
```

All three are set in `Main`, before `XboxApp.Run`. `last-exit.txt` is `status=<decimal>`, `reason=<one line>`, then any
lines of details.
