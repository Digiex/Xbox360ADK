# Controls

The Xbox Silverlight platform gave apps the console's UI in `Microsoft.Xbox.dll`: `XboxApplicationFrame` and its
pages, `Pivot`, `Legend`, `MediaTransport`, `ContinuousList` and the rest. Apps on this kit don't have it, so it has
its own controls, written for Avalonia. Most start as ports of [Silverdash360](https://github.com/Digiex/Silverdash360)'s
controls, which were written to look and move like the console's dashboard.

Status:
- **Run on a console**: run on a devkit or an RGH console;
- **Ported**: written and building, but not yet run on a console;
- **Planned**: not written yet.

## In the kit

| Control | What it is | In place of (Silverlight) | Status |
|---|---|---|---|
| `XboxApp` (`Adk360.Platform`) | an app's main loop: one full-screen window, Skia on the GPU, the controller, BACK and START to leave | `XboxApplication`, the host | Run on a console (HelloApp) |
| `GamePad`, `GamePadInput` (`Adk360.Input`) | the controller as routed events: buttons (D-pad repeating), sticks and triggers, on the focused control | `UIElement.GamePadButtonDown` and the others | Run on a console |
| `TileGrid` | a scrolling grid or list of tiles, moved through with the D-pad or stick, paging with the triggers, one line or many, horizontal or vertical | `ContinuousList`, `VirtualizingGrid` | Run on a console |
| `Hub`, `HubSection` | the dashboard's hub: sections side by side, LB and RB or the D-pad at an edge to move, each section sliding in, wallpapers crossfading | `Pivot`, `PivotItem` | Run on a console |
| `AppFrame`, `AppPage` | pages by address with a query string, a back stack, B for back, the page sliding in | `XboxApplicationFrame`, `XboxApplicationPage`, `TransitionService` | Run on a console |
| `BackSelection` | a list's row selected again when B comes back to its page | — | Run on a console |
| `FocusHelper` | gives a control focus once it can take it | `GridFocusHelper` | Run on a console |
| `Motion`, `UiIdle` | the kit's timings and easing; work that waits until the user stops moving | — | Run on a console |

"Run on a console" for `TileGrid`, `Hub` and `AppFrame` means their behaviour on a devkit, with stand-in content, in
dotnet-runtime-xenon's AvaloniaBench (`grid`, `grid-pad`, `hub` and `pages` scenes). These parts haven't been run
yet:
- a grid's `Items` replaced while keeping its tiles (`TileKey`);
- `ShowItems`;
- a grid losing focus mid-scroll.

## Planned

From Silverdash360 (written for Silverlight; to port):

| Control | What it is | In place of |
|---|---|---|
| `ButtonLegend` | the row of controller buttons and what they do, at the foot of a page | `Legend`, `LegendButton` |
| `OnScreenKeyboard` | text entry with the controller | `Guide.BeginShowKeyboardInput` |
| `Marquee`, `ScrollingText` | text too long for its space, scrolling | — |
| `Tiles`, `Covers` | the dashboard's tile and box-art templates for `TileGrid` | `RuneTile` |
| `Theme` | colours and wallpapers, the console's themes | — |

New, for what Silverlight apps used:

| Control | What it is | In place of |
|---|---|---|
| `MessageDialog` | a message with buttons over the page | `Guide.BeginShowMessageBox` |
| `MediaTransport` | play, pause and seek for media | `MediaTransport`, `TransportBar` |
| Button glyphs | the controller's buttons as images, drawn by the kit | `GamePadButtonToImageSourceConverter` |

Kinect and voice (`Nui*`, `Vui*`, `Kinect`) aren't planned.
