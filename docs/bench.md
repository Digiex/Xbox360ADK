# AvaloniaBench

`tests\AvaloniaBench` measures how fast Avalonia animates on the console. It runs on the kit's own platform and
controls (`library\Adk360.Platform`, `library\Adk360.Controls`), as an app does. It has a frame loop of its own,
though, to time each part of a frame.

## Building and running

```powershell
dotnet run --project tests\AvaloniaBench\AvaloniaBench.csproj -c Release -p:Adk360RunOn=Devkit -p:Adk360RunSeconds=500
```

**Arguments** (`-p:Adk360Arguments=...`, `;`-separated, or `Adk360Arguments` in the project):
1. the out folder (default `/game:/out`);
2. the seconds each scene runs (default 8);
3. optionally, the scenes to run, comma-separated (`slide,scroll`), variants included (`tiles-cached`,
   `grid-pad`, `grid-nocache`, `hub-nocache` and the rest; `AvaloniaBench.cs` lists them).

**Environment variables:** an `env:NAME=VALUE` line in `app.txt` sets one. The bench reads:
- `BENCH_RENDER_HW`: the render thread's hardware thread;
- `BENCH_OVERLAP=0`: the UI thread waits for each render;
- `BENCH_COVERS_HW`: the covers' decode thread;
- `BENCH_HUB_TRACE=1`: where each of the hub script's buttons went.

**Controls:** A skips to the next scene and BACK ends the run.

The box fronts the tiles, grid, hub and pages scenes show are `tests\AvaloniaBench\covers`: 24 JPEGs that
`make_covers.py` wrote. The package carries them as `game:\covers`.

## The scenes

Each runs for the given seconds:
1. `static`: a window of common controls standing still;
2. `spin`: 8 squares turning;
3. `slide`: 5 cards sliding;
4. `fade`: an 800x440 card fading;
5. `scroll`: a 300-row list scrolling;
6. `full`: the whole window's gradient changing;
7. `dots`: 120 dots circling;
8. `tiles`: Silverdash's shelf of 300 covers stepping a column every 180 ms;
9. `grid`: the kit's `TileGrid` of 300 covers, moved by scripted gamepad events;
10. `hub`: the kit's `Hub`, with sections sliding in and wallpapers fading, moved by scripted gamepad events; its
    footer is the hub's own, a legend following the focus since 2026-12-13 (a plain text label in the runs before);
11. `pages`: the kit's `AppFrame`, holding the hub, a title's page and settings pages, with A opening and B going back.

`spin`, `slide` and `fade` move by Avalonia animations; the other scenes are driven from code.

`scroll-transform`, a variant, scrolls `scroll`'s list by a `TranslateTransform` on a clipping `Canvas`, as the kit's
`TileGrid` does, instead of by a `ScrollViewer`'s offset.

## Where the time goes in scroll and dots

A devkit profile (2026-12-09) found both scenes spending their time in Avalonia's managed code, not in Skia:
- **scroll:** a `ScrollViewer`'s offset arranges the whole `StackPanel` again each frame, all 300 rows: 63% of the UI
  thread was that arrange pass. `scroll-transform` arranges nothing while it scrolls. On the devkit, averaged over two
  runs: jobs 10.4 ms to 2.1 ms a frame and render 8.9 ms to 6.8 ms, so 36 fps became 53. The kit's `TileGrid` already
  scrolls this way and makes only the tiles in view, so prefer it, or a transform, for long lists over a
  `StackPanel` in a `ScrollViewer`.
- **dots:** about half the UI thread is Avalonia's property system handling the 240 transform values set each frame.
  Setting one `MatrixTransform.Matrix` a dot instead of a `TranslateTransform`'s X and Y changed nothing measurable
  (jobs 18.9 ms against 18.8 ms), so the cost is in each change's notification and invalidation, not in the count of
  properties.

**The counter:** in the top right, drawn by Avalonia in every frame. It shows the frame rate over the last second,
the last frame's time and the means of each part:
- jobs: input, layout and animation;
- render: Skia drawing what changed;
- acquire;
- GPU;
- present.

**The log:** has the same numbers for each scene, plus the 95th percentile and the longest frame. It ends with
`PASS 11 scenes`.

**Probes:** before the scenes, the log times a frame's building blocks one at a time: fills, Skia's clears,
image draws, a blurred shadow, a layer at half opacity, 120 antialiased circles and the counter's text layout.

**Last frames:** each scene's last frame is written to `out\<scene>.raw`.

## Where it came from

The bench began in dotnet-runtime-xenon's `src/mono/xsdk/tests`, where `CONSOLE.md` keeps its history: every run, what
changed and what it found. That copy built against copies of the platform and controls kept beside it, and moved here
with them. The PC build (`BENCH_PC`) and the CPU-drawn build stayed behind: this one always draws on the GPU
(`XSDK_GPU`). The runs of Silverdash's shelf and of the ported TileGrid, hub and pages moved here too:
[console-runs.md](console-runs.md).
