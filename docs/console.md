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

After 1.3.1, the box can ask for a pass code instead: four presses of the controller's buttons, triggers and D-pad,
as the console's own parental controls take. The box shows a digit beside each button, and the answer is those four
digits. The app keeps and compares the code itself:

```csharp
string code = await Guide.ShowPasscodeAsync("Locked", "Enter the pass code.");
if (code == saved)                      // "9023" for X, Y, LB, RB; null: cancelled with B
    Unlock();
```

| Digit | 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 | 9 | 0 |
|---|---|---|---|---|---|---|---|---|---|---|
| Button | LT | LB | RB | RT | D-pad left | D-pad up | D-pad down | D-pad right | X | Y |

`verify: true` asks for the code twice and answers only when both are the same, for setting a new one.

## The keyboard

```csharp
string name = await Guide.ShowKeyboardAsync("Your name", "Shown beside your score.", "Player 1", maxLength: 20);
if (name != null)                       // null: cancelled
    SaveName(name);
```

[`OnScreenKeyboard`](controls.md#typing) is one that's part of the app's own screen, as a search page has.

After 1.3.1, a `KeyboardMode` says what is typed, and the keyboard opens with the keys for it:

```csharp
string pin = await Guide.ShowKeyboardAsync("PIN", "Four digits.", KeyboardMode.Numeric, maxLength: 4);
string password = await Guide.ShowKeyboardAsync("Password", "For your account.", KeyboardMode.Password);
```

The modes are `Default`, `Full`, `Email`, `Gamertag`, `Phone`, `IpAddress`, `Numeric`, `Alphabet` and `Password`,
which shows what is typed as dots.

Both throw `GuideAlreadyVisibleException` while the Guide or another dialog is open, and both answer to the controller that
last pressed a button, unless given a `userIndex`.

## Popups

```csharp
Guide.ShowNotification("Download finished");
```

The console's own popup, which takes no controller and goes by itself. It can be called from any thread. A user can have
notifications turned off, and the app isn't told.

After 1.3.1, the app says where on the screen popups come up, so they stay clear of its own content:

```csharp
Guide.NotificationPosition = NotificationPosition.TopRight;
```

The places are the four corners, the middle of each side and `Center`. The console keeps one position for the whole
app, and its own popups (a friend signing in) come up there too. A popup already on screen stays where it is; the ones
after it take the new place. `Guide.ShowNotification("New message", NotificationPosition.TopRight)` sets the position
and shows a popup in one call.

A popup can have another of the console's icons: `Guide.ShowNotification("New message", NotificationIcon.Message)`.
`NotificationIcon` has the six that show the app's text as it is: `Default`, `Message` (an envelope), `Music`, `Avoid`,
`Complaint` and `Profile`. The console's other kinds of popup put the text into a sentence of its own, in the
console's language, and `ShowNotification(text, number)` shows those:

| Number | Icon | What it reads |
|---|---|---|
| 12 | download | *text* downloaded |
| 31 | download | *text* Ready to play |
| 32 | download | Can't download *text* |
| 33 | download | Download stopped for *text* |
| 76 | download | Updating *text* |
| 7 | profile | *text* signed in |
| 6 | profile, signed out | *text* signed out |

While a download popup is up, the Guide button opens the console's own downloads. A number the console has no popup
for shows nothing, and stops the app at an assert on a development kit.

`Guide.DelayNotifications(TimeSpan.FromSeconds(10))` holds every popup back for that long, for a moment that mustn't be
covered; the ones asked for meanwhile come up afterwards.

## While the Guide is open

The kit lets go of every button, and holds the app's animations still. An app pauses its game or video itself:

```csharp
Guide.IsSystemUiOpenChanged += open => { if (open) player.Pause(); else player.Play(); };
```

[Input](input.md#the-guide) has the details.

## Profiles

After 1.3.1, `ConsoleProfile` says who is signed in: a name to greet, an id to keep a user's own settings under, and
the picture.

```csharp
foreach (ConsoleProfile profile in ConsoleProfile.SignedIn)
    Console.WriteLine($"{profile.Gamertag} on controller {profile.UserIndex + 1}");

ConsoleProfile user = ConsoleProfile.Get(XboxApp.GamePads.LastUserIndex);     // null: nobody signed in there
if (user != null && user.ReadPicture() is { } png)
    picture.Source = new Bitmap(new MemoryStream(png));                       // a PNG, 64 pixels a side
string settings = $"/game:/users/{user?.OfflineXuid:X16}.json";
```

- **`OfflineXuid`** is the profile's id on this console, the same whether or not it's signed in to Xbox LIVE: the one
  to keep data under. `Xuid` is the id Xbox LIVE knows it by while it's signed in there.
- **`ReadPicture`** reads from the profile's storage: read it once, not every frame.
- A `ConsoleProfile` is what was true when it was read. Read again when the sign-in changes:

```csharp
Guide.SigninChanged += controllers => Refresh();        // a bit for each controller whose sign-in changed
```

`await Guide.ShowSigninAsync()` opens the console's sign-in dialog, where the user picks a profile; the task is done
when the dialog has closed, whether or not anyone signed in. `localOnly: true` leaves Xbox LIVE out of it.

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

## Starting another title

After 1.3.1, `XboxApp.Launch` ends the app and starts another title in its place, for a launcher or an app that hands
over to another:

```csharp
XboxApp.Launch("/hdd:/Apps/Other/default.xex");
XboxApp.Launch("/game:/default.xex", Encoding.UTF8.GetBytes("open:settings"));     // with launch data, here to itself
```

The second argument is up to 1020 bytes the other title can read as its launch data; an app made with the kit reads
them from `XboxApp.LaunchData`. As with `Restart`, the other title starts before `XboxApp.Run` returns, so save first.
`Launch` throws `FileNotFoundException` when there is no file at the path. To go back to the dashboard, call
`XboxApp.Exit()`.

## Starting the app again

`XboxApp.Restart()` ends the app and starts it again, after an update of its own files, say. The app starts again before
`XboxApp.Run` returns, so what `Main` does after `Run` isn't run: save what's needed first.
