# Samples

Two sample apps in [`samples/ui`](../samples/ui), each an ordinary .NET 10 project that imports
`msbuild\Adk360.targets`. Build one, then run it on a console, a devkit or xenia-edge as
[Getting started](getting-started.md) says.

## HelloApp

[`samples/ui/HelloApp`](../samples/ui/HelloApp): the smallest app on the kit.

- **What it shows:** a heading, a row of tiles the controller moves through, and a line saying what the controller
  last did. A picks a tile.
- **The splash:** it has a `SplashScreenImage.png` beside the project, and holds it until its view has been laid out
  ([The splash screen](getting-started.md#the-splash-screen)).
- **The theme:** `XboxTheme`, the kit's own, as it draws everything from the kit's controls, panels and text.

```powershell
.\tools\Build-XboxApp.ps1 -Project samples\ui\HelloApp\HelloApp.csproj
```

Given a number of seconds (`-Arguments 30`), it ends by itself after that long, for a test run.

The whole app is one file, [`App.cs`](../samples/ui/HelloApp/App.cs).

## HubApp

[`samples/ui/HubApp`](../samples/ui/HubApp): a dashboard-shaped app, putting the kit's [controls](controls.md)
together.

- **A hub of three sections:** LB and RB, or the D-pad past a section's edge, move between them.
    - *colours*: a `TileGrid` of tiles, two lines. A opens a page about the tile (`/tile?n=7`).
    - *list*: `RowTemplate` rows with an icon, two lines of text and a detail. A asks, in an `OverlayDialog`, whether
      to mark the row done.
    - *type*: the `OnScreenKeyboard`, with what's typed above it.
- **Pages by address:** an `AppFrame` with B for back.
- **The legend:** a `ButtonLegend` in the footer that follows the focus.

```powershell
.\tools\Build-XboxApp.ps1 -Project samples\ui\HubApp\HubApp.csproj
```

Given a number of seconds (`-Arguments 40`), it runs a short script through all of that instead, raising the
controller's events itself, and logs PASS or FAIL for each step.

The app is [`App.cs`](../samples/ui/HubApp/App.cs).

## Tests that are apps too

[`tests`](../tests) holds apps that measure and check the kit on a console:

- **AvaloniaBench**: how fast Avalonia animates on the console ([AvaloniaBench](bench.md)).
- **ControlsCheck**: checks the controls on the console and logs PASS or FAIL for each ([Controls](controls.md)).
- **LongNames**: checks that an app and an assembly whose file names were cut to the console's 42 characters still
  start and load by their names.
