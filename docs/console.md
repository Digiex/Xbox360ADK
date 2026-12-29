# The console's own features

What an app can take from the console itself: its language, its dialogs and popups, its profiles, its screen dimming.
[GuideApp](samples.md#guideapp) shows the most of it in one small app.

## The console's language

`ConsoleLanguage` gives the console's language and region, and the language they suggest:

```csharp
ConsoleLanguage.Language                                   // the menus' language: en
ConsoleLanguage.Region                                     // the region: FI
ConsoleLanguage.Suggested                                  // from both: fi
ConsoleLanguage.Choose(new[] { "en", "fi", "pt-BR" })      // the best of the languages the app has; else the first
```

The console has no menus in Finnish, Danish, Greek, Hungarian, Slovak or Czech, so in those countries the region's language comes
first, and so it does in Sweden and Norway. Elsewhere it's the menus' language: as spoken in the region (`pt-BR`), then
alone (`pt`). `Candidates` is the whole list, best first. .NET's own `CultureInfo.CurrentUICulture` is always the
invariant culture on the console. On a PC, these are Windows' language and region.

To pick the app's texts with it:

```csharp
static readonly Dictionary<string, string> hello = new() { ["en"] = "Hello", ["fi"] = "Hei", ["pt-BR"] = "Olá" };

string language = savedLanguage ?? ConsoleLanguage.Choose(new[] { "en", "fi", "pt-BR" });
title.Text = hello[language];
```

Let the user change it too: `savedLanguage` here is what they picked, from a file of the app's own.

## Message boxes

The console's message box, over the app, with one to three buttons:

```csharp
int? pressed = await Guide.ShowMessageBoxAsync("Delete the save?", "This can't be undone.",
    new[] { "Delete", "Keep" }, focusButton: 1, icon: MessageBoxIcon.Warning);
if (pressed == 0)
    DeleteSave();                       // null: cancelled with B
```

The box takes 42 characters of title, 42 of each button and 383 of text. For more buttons, or the app's own look, the kit has
[`OverlayDialog`](controls.md#a-dialog), which the app draws itself.

## The keyboard

```csharp
string name = await Guide.ShowKeyboardAsync("Your name", "Shown beside your score.", "Player 1", maxLength: 20);
if (name != null)                       // null: cancelled
    SaveName(name);
```

[`OnScreenKeyboard`](controls.md#typing) is one that's part of the app's own screen, as a search page has.

Both throw `GuideAlreadyVisibleException` while the Guide or another dialog is open, and both answer to the controller that
last pressed a button, unless given a `userIndex`.

## Popups

```csharp
Guide.ShowNotification("Download finished");
```

The console's own popup, which takes no controller and goes by itself. It can be called from any thread. A user can have
notifications turned off, and the app isn't told.

After 1.3.1, a popup can be given a place on the screen, so it stays clear of the app's own content:

```csharp
Guide.ShowNotification("New message", NotificationPosition.TopRight);
// or once, for every popup after it:
Guide.NotificationPosition = NotificationPosition.BottomRight;
```

The places are the four corners, the middle of each side and `Center`. The console keeps one position for the whole
app, its own popups (a friend signing in) included, so the one given stays for the popups after it, and a popup still
waiting behind others comes up where the position is by then.

## While the Guide is open

The kit lets go of every button, and holds the app's animations still. An app pauses its game or video itself:

```csharp
Guide.IsSystemUiOpenChanged += open => { if (open) player.Pause(); else player.Play(); };
```

[Input](input.md#the-guide) has the details.

## Profiles signing in and out

```csharp
Guide.SigninChanged += controllers => Console.WriteLine($"sign-in changed: 0x{controllers:X}");   // a bit for each controller
```

## Keeping the screen from dimming

The console dims the screen after a few minutes without a button pressed, also during a film:

```csharp
XboxApp.Frame += () => ScreenSaver.Suppressed = player?.State == MediaState.Playing;
```

Setting the same value again costs nothing, and this way it's let go when the player is closed too: closing one raises no
`StateChanged`. [Media playback](media.md#screen-dimming) has more.

## Leaving the app

BACK and START held together for a second end the app, wherever it is. `XboxApp.ExitOnBackAndStart = false` turns that off, and
`XboxApp.Exit()` ends the app from code.

## Starting the app again

`XboxApp.Restart()` ends the app and starts it again, after an update of its own files, say. The app starts again before
`XboxApp.Run` returns, so what `Main` does after `Run` isn't run: save what's needed first.
