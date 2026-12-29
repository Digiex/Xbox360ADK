# Console runs: Silverdash's controls

What the devkit showed for Silverdash's cover shelf and for its TileGrid, hub and page frame, ported to Avalonia
(`library/Adk360.Controls`), measured with AvaloniaBench (`docs/bench.md`). These sections were in
dotnet-runtime-xenon's `src/mono/xsdk/CONSOLE.md` until 2026-12-06, which keeps the runtime's, Skia's and the GPU's
findings. The file paths in them are the ones of the time: `tests/TileGrid.cs`, `tests/Hub.cs`, `tests/Pages.cs`,
`tests/GamePad.cs` and `tests/XsdkPlatform.cs` are now `library/Adk360.Controls/TileGrid.cs`, `Hub.cs` and
`Pages.cs`, and `library/Adk360.Platform/GamePad.cs` and `XsdkPlatform.cs`; SILVERDASH.md is Silverdash360's
`AVALONIA.md` (branch `avalonia-port`); CONSOLE.md is dotnet-runtime-xenon's.

## Silverdash's shelf: the `tiles` scene (2026-12-06)

SILVERDASH.md lists what Silverdash360's UI needs; its first step is TileGrid's scrolling. AvaloniaBench's `tiles`
scene is the library's cover view built as TileGrid builds it: 300 titles in two rows of 176 by 232 tiles on a
Canvas, moved by a TranslateTransform in 150 ms steps with Silverlight's exponential ease-out (exponent 5), a step
each 180 ms as a held D-pad repeats. Tiles are made as a scroll shows them and dropped as it leaves them, each as
CoverTileTemplate makes it: the box front (a JPEG decoded on hardware thread 3 into a cache of 120), a caption on a
gradient, two lines of text and the selection frame; every seventh tile is dimmed to 0.75. `tests/make_covers.py`
writes the 24 JPEGs, staged as `game:\covers`.

Avalonia centres a child that's wider than its slot when its alignment is Stretch: the 29130 px Canvas inside the
1184 px view started 14000 px to the left, off the screen. TileGrid's surface needs Left and Top alignment.

The first run, devkit, 15 s: **9.8 fps**, render 92 ms a frame; with the `alloc-reuse` load as well, 9.1 fps. The
covers took 6.2 ms each to decode (9.1 under the load). Silverdash's own comment in TileGrid gives Silverlight
75 ms a frame drawn and 29 ms with the tiles kept as bitmaps (`BitmapCache`) while moving.

Variants leave a part out or change it (`tiles-<variant>` as the third argument; they don't run otherwise):

| variant | fps | render (ms) |
|---|---|---|
| as Silverdash draws it | 9.8 | 92 |
| covers decoded at the tile's width (`small`) | 9.6 | 97 |
| covers at low interpolation (`low`) | 12.6 | 73 |
| covers unfiltered (`nearest`) | 16.5 | 55 |
| no covers (`noart`) | 21.1 | 42 |
| no captions (`nocaption`) | 19.6 | 46 |
| captions without text (`notext`) | 15.6 | 58 |
| no dimmed tiles (`noopacity`) | 13.5 | 68 |

A profile (xbdm_profile.py, 30 s) of the render thread: 22% `portable::gradient` (the captions), 30% bilinear image
scaling in Skia's legacy bitmap path (`S32_alpha_D32_filter_DX`, `filter_scale`), 4% LCD text, the rest blits. The
band workers were mostly idle: a tile's draws are each under the pool's two bands, and the legacy image path doesn't
go through it. The frame is drawn on one hardware thread.

### Tiles kept as bitmaps, and scrolled at whole pixels (2026-12-06)

Avalonia 12 has Silverlight's `BitmapCache` (`Visual.CacheMode = new BitmapCache()`): a cached visual is drawn into a
layer of its own (`CreateOffscreenRenderTarget`) when it changes, and each frame the layer is drawn with one
`DrawBitmap` (ServerCompositionVisualCache). More variants, devkit, 15 s:

| variant | fps | render (ms) |
|---|---|---|
| as Silverdash draws it | 9.8 | 92 |
| scrolled at whole pixels (`whole`, set from Update with the same ease) | 12.8 | 72 |
| dimmed tiles' art and caption at 0.75 rather than the tile (`dimparts`) | 12.8 | 71 |
| each tile a `BitmapCache` (`cached`) | 15.4 | 60 |
| both (`cached-whole`) | **24.2** | 37 |

`small` (covers decoded at the tile's width) is no help: `Bitmap.DecodeToWidth` at high quality took 47 ms a cover on
the decoding thread against 6 for a full decode. A profile of `cached-whole` (70 s run, 20.7 fps): the render thread
spent 30% in `blit_row_s32a_opaque`, drawing the tiles' layers onto the frame, and 8% in `rect_memset32`, clearing.

### TileGrid ported, with gamepad events (2026-12-06)

The `grid` scene is Silverdash's own TileGrid, ported (`tests/TileGrid.cs`), showing the library's 300 covers in two
rows. It has focus, and it's moved by `tests/GamePad.cs`'s routed events, as Silverdash's pages are. A script stands in
for the controller, in a 12-second round:
1. the D-pad held right for 4 s, a move each repeat;
2. a tap down and a tap up;
3. RT held 2 s, a page each of TileGrid's own repeats;
4. the left stick held left 3.5 s, with TileGrid's moves that speed up;
5. A.

`grid-pad` takes the console's controller instead: A doesn't skip it, BACK ends the run. Unlike `tiles`, whose
selection steps every 180 ms throughout, the script has pauses, pages and moves that don't scroll.

On the devkit, through the GPU, 15 s:
- `dk-grid1`: `tiles`, then `grid`, in one run;
- `dk-gridload1`: `grid` alone under `env:BENCH_LOAD=alloc-reuse`, the catalogue load of "UI under background load".

| Scene | Loop fps | Presented a second | Mean / 95% / max ms | Over 33 / 50 ms | Jobs / render / Skia's flush ms |
|---|---|---|---|---|---|
| `tiles` | 44.5 | 43.5 | 21.9 / 40.4 / 675 | 86 / 8 | 4.0 / 9.4 / 4.7 |
| `grid` | 49.7 | 32.3 | 19.7 / 33.2 / 196 | 38 / 17 | 3.1 / 5.9 / 2.8 |
| `grid`, background load (108 rounds/s) | 42.2 | 26.7 | 23.1 / 39.8 / 815 | 51 / 21 | 4.6 / 6.7 / 3.6 |

How to read it:
- The two scenes aren't the same work. A frame that changes nothing presents nothing, and `grid`'s script has pauses
  and moves that don't scroll. So a third of its loop passes present nothing, and its fps and its means of each part
  count those idle passes too. They're lower than a moving frame's, and not comparable with `tiles`'.
- In the run alone, `grid`'s max is the scene's first frame: the JIT and the first layout, 748 to 815 ms. In
  `dk-grid1`, `tiles` ran before it and took that frame.
- What the other slow frames (over 50 ms) are hasn't been profiled. The likely ones are an RT page, which makes a
  screen of tiles in one frame and asks for their covers, and a column scrolled in.

The scene itself, in `dk-grid1`:
- The grid kept focus.
- The pad's events: 5 downs, 35 repeats, 180 stick moves and 2 trigger moves.
- The selection went from 0 to 86 by 70 scrolls, with A invoking once.
- 218 tiles were made, in 251 ms in all, with 18 on the surface at a time. The covers' cache gave 84 and the thread
  decoded 134.
- Under the load, the same script ended at 92 with 68 scrolls: the repeats are timed, so the moves differ a little
  with the frame times.
- The capture shows the selection on title 86, grown, with its frame, and the margin column clipped at the view's edge.

The same scene runs on the PC build (`BENCH_PC`), focused, with the same button and trigger event counts. Its stick
counts differ, as the PC's unpaced loop polls the stick on every pass.

`grid-pad`, 6 s on the devkit (`dk-gridpad1`), read the console's controller through `xenon_pad_state`:
- The controller answered all 300 polls.
- 4 presses during the run moved the selection 4 columns.
- The left stick rests at -7807,503: just inside XInput's dead zone of 7849, so it raised nothing.

### The hub ported: section slides and wallpaper fades (2026-12-06)

The `hub` scene is Silverdash's hub, ported (`tests/Hub.cs`; SILVERDASH.md says what's left out). It has five sections,
each a ported TileGrid:
- home and apps: a row of big covers;
- games: two rows of 300;
- media: two rows of 60;
- settings: a vertical list of 40 rows, as wide as the grid (`TileWidth = 0`).

It also has four 1280x720 wallpapers, one a section by Silverdash's slots. Moving to a section:
1. the section's name turns bold;
2. the section slides 40 px in from its side in 160 ms, with Silverlight's exponential ease-out;
3. it fades in over 300 ms, kept as a bitmap while it does (Silverdash's `BitmapCache`);
4. its wallpaper fades in over the last one in 300 ms.

A section is built the first time the user stops on it for 300 ms, then faded in.

A script stands in for the controller in a 16-second round, starting at the hub's first poll (after its first frame):
1. RB four times, 1.5 s apart;
2. the D-pad held down in the settings list;
3. LB three times, 0.2 s apart, so two wallpaper fades are cut short;
4. the D-pad held right in games;
5. LB to home;
6. two D-pad taps, then the D-pad held right from home's second-last tile, whose repeats at the end stay in home
   (the hub's 400 ms edge cooldown), and a last tap past the end into games.

`hub-nocache` is the same without the bitmap while a section fades in.

The bench also counts the passes that presented a frame, and their own times ("presenting passes"). Without them,
a scene that stands still between presses has its idle passes in its means: three in five of the hub's.

On the devkit through the GPU, 18 s a scene, each after `grid` in its own run so both are equally warm (`dk-hub6`,
`dk-hub7`, `dk-hubload1`). The sections' grids didn't keep their tiles as bitmaps while scrolling, TileGrid's
default then ("Bitmaps on the GPU" below). The times are the presenting passes':

| Scene | Presented a second | Mean / 95% ms | Over 33 / 50 ms | Jobs / render / Skia's flush ms |
|---|---|---|---|---|
| `hub` | 21.8 | 20.4 / 32.9 | 17 / 8 | 2.7 / 4.6 / 2.6 |
| `hub-nocache` | 22.4 | 19.8 / 26.8 | 18 / 9 | 2.8 / 6.0 / 2.9 |
| `hub`, background load (114 rounds/s) | 21.2 | 20.9 / 32.6 | 17 / 8 | 3.0 / 4.9 / 2.7 |

Each run did the whole script:
- 15 presses and 23 or 24 repeats;
- 11 sections shown, 10 slides, and all 5 sections built;
- 1 move by an edge, with 4 edge pushes held back;
- 10 wallpaper fades, 8 ending and 2 cut short.

How to read it:
- The hub's moving frames average about 50 a second. Their 95th percentile is two vblanks (33 ms), and about one in
  25 takes longer.
- Keeping the fading section as a bitmap makes no clear difference on the GPU. Without it the render takes 1.4 ms
  longer a frame, as the section is drawn on each frame of its fade, but its 95th percentile was lower.
- The catalogue's background load changes nothing measurable here.
- What the 8 or 9 frames over 50 ms are hasn't been profiled. The five sections' builds are the likely ones: each
  makes a screen of tiles at once and asks for their covers.
- Making the four wallpapers, per pixel in managed code, took 1.5 s, before the scene's clock starts.

The capture (`dk-hub5`) shows games after the push past home's edge:
- the name in bold;
- the wallpaper under its shade;
- title 20 selected, as the D-pad left it.

A GPU capture used to be taken only if the scene's last frame drew something. A frame that changes nothing presents
nothing, so a still last frame wasn't captured. The bench now asks for one through the scene's last 100 ms and
changes the counter's box a little each of those frames, so one draws. `InvalidateVisual` on the stage didn't make
the compositor draw.

### Bitmaps on the GPU (2026-12-06)

Silverdash keeps its grids' tiles as bitmaps (`BitmapCache`) while they scroll. On the CPU that took Silverlight's
shelf from 75 to 29 ms a frame ("Tiles kept as bitmaps" above has Avalonia's). On the GPU it still pays. The times
are of the passes that presented a frame, each scene after `tiles` in its own run (`dk-tilesgpu1`, `dk-gridc1`,
`dk-gridc2`):

| Scene | Presented a second | Mean / 95% ms | Over 33 / 50 ms | Jobs / render / Skia's flush ms |
|---|---|---|---|---|
| `tiles` | 43.1 | 23.1 / 40.5 | 84 / 9 | 4.0 / 9.8 / 5.3 |
| `tiles-cached` (every tile kept) | 50.6 | 19.0 / 35.1 | 65 / 3 | 2.6 / 4.0 / 2.8 |
| `grid`, tiles kept while scrolling | 34.5 | 19.7 / 29.0 | 23 / 15 | 3.0 / 3.7 / 3.0 |
| `grid-nocache` | 32.4 | 21.0 / 40.0 | 36 / 14 | 3.5 / 9.0 / 4.6 |

So the ported TileGrid keeps its tiles as bitmaps while it scrolls, as Silverdash does (`Motion.CacheWhileScrolling`,
on). The `grid` and `hub` runs above, before this change, drew their tiles each frame. The hub's fading section is
the exception: there the bitmap made no clear difference.

### Tiles kept as bitmaps on the GPU, on Silverdash's shelf (2026-12-06)

On Silverdash's own games shelf (190 entries in three rows, the Avalonia port on the devkit) keeping the tiles as
bitmaps while scrolling was both slower and wrong, so `Motion.CacheWhileScrolling` is now off by default:
- **Torn tiles.** A screen capture mid-scroll showed the tiles cut into strips of other covers and captions;
  with the setting off the same scroll drew them whole. The grid's surface is cached too, and on that shelf it's about
  7000 px wide, past what one texture holds; which of the two layers tears isn't yet known.
- **Slower.** 40 D-pad steps right and back, alternating the setting, 12 passes each: 47.8 ms a frame and 14.2 frames
  over 50 ms a pass kept, against 32.9 ms and 4.2 drawn as they are. Each step makes new tiles there (about 70 a
  pass), and each new one got a layer of its own to draw into first.
The `grid` scene above scrolls tiles it has already made, which is where the bitmaps paid.

A held D-pad also outran the scroll: each move began its animation from the `TranslateTransform`'s value, which moves
only when the UI thread's animation ticks, and those waited while it made tiles; so each scroll started from about
where the last began, and the grid followed once the D-pad was let go. A scroll now starts from where the last one's
easing puts it by the clock (`TileGrid.ScrollNow`).

## Pages and navigation (2026-12-06)

The `pages` scene is Silverdash's frame, ported (`tests/Pages.cs`; SILVERDASH.md): the hub as its first page, with
stand-ins for a title's page and the settings pages. A opens a page afresh, and B goes back to the page before, made
again. The script, in a 20-second round from the first poll:
1. A on home's first cover; the D-pad held down in the title's list; B;
2. RB to games, two taps right, A on that cover, a tap down, B;
3. LB twice to settings, round the end; two taps down; A on that row; the D-pad held down; A; B; B;
4. RB round the end to home.

On the devkit through the GPU, 21 s, after `grid` (`dk-pages1`):
- **It went where the script went.** 10 pages were made: 6 opened afresh and 4 by B. It arrived at title 0, title 4,
  settings 2, settings 2.5, settings 2 again (back at row 5, as it was left: `BackSelection`), the hub again, and
  title 0 in the next round. The same as the PC build.
- **The hub came back as it was left.** It was made again each time B returned to it, with its section and
  selection, and the bumpers and edges kept working: its sections outlive its pages.
- **Times.** 11.7 frames a second presented, as most of the round stands still. The presenting passes: mean
  22.5 ms, 95th percentile 33.8 ms, 13 over 33 ms and 9 over 50 ms. Jobs took 3.6 ms, the render 4.3 ms and Skia's
  flush 3.8 ms. What the slow frames are hasn't been profiled. A page's first visit is likely, as its code is compiled
  by the JIT then and its controls laid out for the first time.
- The capture shows title 0's page: its box front, its name, and its list focused on the first row.

## XAM's toasts and the splash (2026-12-06)

XAM's notifications ("Player1 signed in") move, and go, only as the title presents frames: XAM draws them through
VdSwap, as it does the Guide. An Avalonia app presents nothing while nothing changes, so on Silverdash's still welcome
page the sign-in toast stayed up until something moved. `Guide.KeepsPresenting` is now true for 8 s after the app
starts and after each of XAM's notifications (as well as while the Guide or a dialog is up), and XboxApp presents
every frame while it is (a pixel of the overlay changes). On the devkit the toast then went as on other titles.

**Still open: the held splash.** While the app holds the splash (`SplashScreen.Hold`, as Silverdash did then while it
loaded; it no longer does, HelloApp and HelloXaml do), nothing is rendered, so a toast shown then stays until the
splash is dismissed. With a `splash.raw`, XboxApp now renders frames of the splash's image alone while
`KeepsPresenting` (the app's content at opacity 0 under it), so the screen looks the same and the toast moves;
untested on the console. Without one (Silverdash's case then: the host's vulkan4xenon logo shows) there's nothing
of the app's to draw that looks like the splash, and the toast still waits for the first frame. A fix would draw the
host's logo too, or have the host present its splash itself.

## The selected tile cut off at the grid's top (2026-12-06)

On Silverdash's games shelf the selected cover, grown by 6%, was cut flat along the grid's top edge. `ui.clips` (the
debug server's list of each ancestor's bounds and clips) showed it: Avalonia's `UserControl` and `ContentControl` clip
to their bounds (`ClipToBounds` true), so the TileGrid itself and the hub's section host cut off what its own clip,
`PadOutside` past the grid, let through. Both now set `ClipToBounds = false`. The hub's fade no longer keeps the section
as a bitmap either (`Hub.CacheWhileFading`, off): that bitmap ends at the section's edges too, and a fade cut short by
the next section kept it.

## Three swapchain images (2026-12-07)

A profile of Silverdash's render thread with call stacks (the runtime fork's `xbdm_profile.py --stacks`) had 40% of
its samples in `xenon_gpu_acquire`: `vkAcquireNextImageKHR` is `xsdk_present_begin`, which waits until every frame but
`buffer_count - 2` has flipped. With two swapchain images that was every queued frame, so each render waited for the
last frame to show, and a frame whose GPU work finished past a vblank held the next one back a whole refresh.
`native/xenon_display.c` now makes three: a frame renders while the last waits for its vblank. XboxApp's loop still
waits for a vblank each frame, so frames keep the display's pace, and Avalonia draws into a layer of its own and
copies it onto the swapchain image, so the third image needs nothing kept from the frame before.

Silverdash's held D-pad (a step each 180 ms, the devkit, the library read):

| | two images | three |
| --- | --- | --- |
| games | 37.7 / 41.4 fps, render 13.2 / 12.1 ms | 30.2 / 42.0 fps, 14.9 / 10.5 ms |
| apps | 23.2 / 24.9 fps, render 19.7 / 18.5 ms | 33.5 / 38.9 fps, 14.3 / 12.2 ms |

(right / left; the first pass in games warms the tiles up.) A frame now shows a vblank later than it would with two
when the render keeps up; Silverdash moves on input in the next frame either way.

Measuring: Silverdash reads its library for half a minute or more after it starts, and the footer's progress bar runs
all that time, redrawing the footer every frame. Measurements wait until `ui.state`'s `libraryProgress` is null.
Region dirty rects (`CompositionOptions.UseRegionDirtyRectClipping`) were tried too: 5 to 20 fps, since Ganesh clips
to the region on every draw.

## Gradients drawn as bitmaps (2026-12-07)

With call stacks, Silverdash's render thread spent about a tenth of its time in Avalonia's
`DrawingContextImpl.ConfigureGradientBrush`: its Skia backend makes a gradient shader (`SKShader.CreateLinearGradient`,
arrays across the P/Invoke) for every draw of a gradient brush, every frame it's redrawn, and each cover and caption on
the shelves had one or two. `Adk360.Controls.Gradients` makes a vertical gradient once, as a bitmap a pixel wide
cached by its colours, and `GradientFill` draws it stretched and filtered over its bounds; it asks for no size, so it
fills a panel as a Background would (an `Image` with `Stretch.Fill` sized its panel to the space offered). The bitmap
is written byte by byte in Bgra8888's order: an `int` written with `Marshal.WriteInt32` lands big-endian on the
console, and the first try showed blue covers purple.

Together with Silverdash's tiles keeping their cover and showing the next title on it, rather than making a new one
on each step, the apps shelf's held scroll went from 33.5 / 38.9 to 37.0 / 43.2 fps (right / left, three swapchain
images, the devkit); the games shelf, mostly box art, stayed at 33.8 / 44.3.

## Scrolling by whole pixels (2026-12-07)

The render thread's stacks showed Skia's `TextBlobRedrawCoordinator::findOrCreateBlob` under every text draw while a
shelf scrolled, an eighth of the thread: a text run drawn as glyphs straight from the atlas keeps its layout only
for moves by whole pixels, and the scroll's easing moved the tiles by fractions. TileGrid now rounds the scroll's
target and puts the animation's value on whole pixels (an easing, `WholePixels`, over Motion's), so the tiles, and
their text, move by whole pixels. Silverdash's held scroll on the devkit, render milliseconds a frame:

| | before | whole pixels |
| --- | --- | --- |
| games, right / left | 14.0 / 9.5 | 8.7 / 6.7 |
| apps, right / left | 12.4 / 10.8 | 9.3 / 7.4 |

Frames presented went down a little too (games 106 + 136 to 112 + 120 in the same 6 s): in an ease-out's last
frames the offset moves less than a pixel a frame, and a rounded value that doesn't change draws nothing new.

## Where a step goes: per-tick traces (2026-12-07)

`ui.scroll <steps> <dir> 0` (a step every frame) now returns a trace of each tick of the app's loop: its UI jobs, its
wait for the render, the render's start and the render, in tenths of a millisecond, then for a step `s` its own work and
`l` the layout it asked for (done there, with `UpdateLayout`, to time it). On the devkit, in the apps shelf, after the
selection had started scrolling the grid each tick was about 25 ms of UI with no wait (the UI thread was the frame's
limit: the render, about 19 ms, waited on it), of which the step 6–7 ms and the layout 13–14 ms. A step that moved the
selection without scrolling was 2.5 + 6 ms. The ticks that present nothing, which looked like lost frames, are the idle
ticks after the scroll has settled.

Avalonia logs every measure and arrange at Verbose in its "Layout" area; `ui.scroll ... layout` counts them by type
with a log sink. About 30 steps measured TextBlocks 76 times and Grids 155: few, but a TextBlock's measure lays its text
out (Unicode line breaking, bidi, HarfBuzz shaping, a TextLine), about 1.1 ms for a title's name on its own
(`ui.textbench`) and 2.3 ms on average among a step's other work. No garbage collection ran during the scrolls.

### Text laid out once

TextBlock makes its TextLayout in MeasureOverride, then throws it away and makes it again in ArrangeOverride, each
time it's arranged. `Adk360.Controls.TextLabel` is a TextBlock that keeps measure's layout when arranging can't change
it: plain text on one line, laid out from the left (as measure lays text out whatever the alignment), that fits the
size it's arranged in, no wider than the size it was measured in. Arranges went from a layout each to about 1 ms for
all of them in a pass; the kit's and Silverdash's TextBlocks are TextLabels.

### Marquees once the selection rests

A selected tile's Marquee started at once: its text laid out again untrimmed, measured at infinite width, and moved
into the scroll's canvas; the tile left had all that undone. It now starts once the selection has stayed on its tile
for `Marquee.Settle` (400 ms), and remembers the text and width it found to fit. A held D-pad does no marquee work.

### A cover drawn whole

A title's cover (Silverdash's `Covers.Cover`: the band, its label, the body, the initials or the icon) was a Grid of
eight controls, two of them TextBlocks laid out for each title. It is one control that draws its parts, its texts (the
kinds' labels and titles' initials, a few hundred at most) laid out once and kept. A pass over the apps shelf went
from about 1150 to 1070 ms, the UI from 7.4 to 6.1 ms a tick and the render from 7.6 to 7.0.

### Spares kept by item

A tile scrolled out of view is hidden and kept as a spare for the next tile of its kind, made to show another title
(the template's Reuse: its texts laid out again). In a scroll one way each spare went to the next tile at once, and a
scroll back made every tile show its title again. Now a spare remembers the item it showed and a tile scrolled back
to is that spare, shown as it was, without Reuse; a tile for another item takes the spare whose item is farthest
away, and only when that is `KeepDistance` (64) items or more, or a new tile is made. Making a tile is about 10 ms on
the console, four times showing a spare, so while the user is idle the grid makes the tiles `AheadLines` lines past
the view on either side, lays them out and parks them for their items, one a frame. Up to 128 spares are kept, and
making ahead stops at 128 less the grid's `Lines`. The table below was measured with `AheadLines` at 3. It is 10 now:
Silverdash's first 40-step scroll of games then made 32 tiles on the way, not 47, and averaged 37 ms a frame, not 40,
with the same memory free afterwards.

Silverdash's shelves, the devkit, `ui.scroll 40 <dir> 0` (a step a frame), average ms between frames presented:

| | before | text, marquees, cover | spares kept, made ahead |
| --- | --- | --- | --- |
| apps, later passes | 29–30 | 27–29 | 19–20 |
| games, later passes | 27–32 | 25–30 | 22–25 |
| apps, first pass after the section shows | 46–48 | 46 | 21 |

The suite's `ui.scroll` (40 steps each way) on its own, against Silverlight's NGen build on the same devkit
(silverlight-devkit-2.json): apps 20.2–20.8 ms (Silverlight 24.2), games 24.7–29.1 ms (33.3).

### Tiles raised only when they reach a neighbour (2026-12-08)

The selected tile had `ZIndex` 1 so that its growth drew over its neighbours, and the one left went back to 0, every
step. Avalonia keeps a panel's composition children in z-order. When a ZIndex change reorders them, it takes every
child's composition visual off and puts it back (`Visual.SynchronizeCompositionChildVisuals`). On a grid's surface
that is the hidden spares too, up to 128 tiles, each re-rooted with its whole subtree. That was a sixth of the UI
thread's samples in a warm scroll of the apps shelf. `TileGrid` now raises the selected tile only when its
`ScaleTransform`, from its `RenderTransformOrigin`, takes it past half the spacing into a neighbour's room. A tile
with another kind of transform is raised as before. Silverdash's shelves grow by 5–8 px against 9–14 px of
half-spacing, so their tiles stay in the surface's order. `TileGrid.SelectedTile` gives the selected tile.

Silverdash, the devkit, warm `ui.scroll 40` each way, ms between frames presented, builds A/B'd in one session:

| | ZIndex every step | raised when reaching a neighbour |
| --- | --- | --- |
| apps | 16.8–17.8 | 13.9–15.2 |
| games | 21.3–25.3 | 15.0–16.9 |

## Startup (2026-12-07)

`XboxApp.Mark` writes `startup: <what> at <ms> ms` to the log, on the clock the runtime's test host writes its own
marks on (`host: main at`, `host: .NET initialized at`, `host: <assembly> opened at`). The kit marks Run's start,
Avalonia set up, the window's content made and shown, and the first frame begun and presented, when it also raises
`XboxApp.FirstPresented`. Silverdash adds marks in `Dashboard.Start` and writes the first frame to the debug channel.
`tools\Run-OnDevkit.ps1` brings the log back when the run ends (Silverdash's `ui.exit` ends one).

Silverdash on the devkit, from the host's `main`, in seconds:

| step | JIT | AOT from a profile | the same, the splash fading on its own thread |
|---|---|---|---|
| to `XboxApp.Run` | 0.76 | 0.30 | 0.30 |
| Avalonia set up | 4.6 | 1.9 | 1.31 (the GPU 0.44, `SimpleTheme` 0.49) |
| the dashboard's services, modules, hub page | 2.4 | 0.45 | 0.45 |
| `Window.Show` (the first measure and arrange) | 4.2 | 0.6 | 0.6 |
| the first frame begun, then presented | 2.3, 2.7 | 0.6, 0.4 | 0.72, 0.32 |
| **`main` to the first frame presented** | **17.0** | **4.3** | **3.7** |

**The splash.** vulkan4xenon's `vkCreateDevice` puts xsdk's splash up, and xsdk used to fade the logo in there and
wait the half second out: the device took 685 ms, all but 90 of them the fade. xsdk now fades it in on hardware
thread 3, and the first frame waits for the fade (it's long over by then). Opening the GPU went from 1.04 s to 0.44 s.
The ADK's `xenon_gpu_open` writes how long the device and the swapchain took (`xenon_gpu: the device made in`).

**The theme.** `SimpleTheme` took 0.49 s to add: it makes a theme for each of Avalonia's controls. Silverdash uses
three templated controls (the window, `ContentControl`, `UserControl`), so it now adds the kit's `XboxTheme`, which
makes only those: 0.11 s. Screenshots of the hub, its sections and five pages came out the same. With the AOT profile
recorded again over the new theme, `main` to the first frame is 3.4 s, and the launch to it 5.4–5.6 s.

**The console.** The first `Console.WriteLine` sets .NET's console up, 0.32 s with System.Console left to the JIT
(the kit's "console written" mark, right after `XboxApp.Run`'s, times it; before it, that time showed up in the next
step, so the GPU's 0.44 s above is 0.12 s of the GPU). With System.Console in Silverdash's `aot-assemblies.txt` it
takes 0.09 s. All twenty images compiled afresh (2026-12-07), `main` to the first frame is 3.16 s, and the launch to it
5.1–5.3 s.

From the launch, the first frame comes at 18.4 s with the JIT and 5.1–5.3 s ahead of time (docs\aot.md, "Compiled
from a profile"). Before `main` the console loads the XEX, about 2 s for the AOT build's 43 MB. Silverlight's NGen
build answers with its hub page 4.5 s after the launch: its small XEX loads in 0.8 s, its native images by 2.5 s, and
its own code starts at 3.3 s.

How it's timed: the devkit is rebooted, the title launched with XBDM's `magicboot`, and the time taken from the
launch to the app's "first frame presented" line on the debug channel (XBDM's own timestamps); polling the app's
debug server for the hub page with a frame presented agrees within 0.1 s. Silverlight's build has no frame count, so
its figure is when its debug server first answers with the hub page up.

What's left of Avalonia's setup (1.3 s, besides the GPU and the theme) is mostly the runtime loading AOT code: on each method's first call,
resolving its patches and making the vtables of its classes, plus the static constructors that run, and Mono's AOT
loader opening the assemblies each image refers to. A sampling profile of it (`xbdm_profile.py sample --refresh
--threads Main`) has the JIT itself at under a fifth now. The same profile showed Mono looking for symbolic links
along each assembly's path (`mono_path_resolve_symlinks`, a `stat` a part through xsdk's `readlink`); built with
`HOST_NO_SYMLINKS` the runtime skipped that, and every mark up to Avalonia's setup came within 30 ms of before, so it
was left as it is.

**Smaller hosts.** The host is linked with `--gc-sections` (the runtime's link_check.sh), which leaves out Skia's
unused code: 2 MB less.

**.NET's hashing and TLS.** The runtime profile's host now links the runtime's crypto shim over OpenSSL (`CRYPTO=1`).
Without it, `SHA1Managed` and the rest of `System.Security.Cryptography` threw "The type initializer for 'Crypto'
threw an exception", which cost Silverdash its Marketplace art. The XEX is 4 MB larger. On this devkit art over https
still fails, in the Silverlight build as well: mbedTLS reports the certificates' validity as starting in the future,
because the devkit's clock is wrong.

## Sections kept attached (2026-12-07)

Silverdash360's section changes were three to four times Silverlight's (RB: 43 ms in the handler and 96 ms to the
first frame, against 17 and 30 ms), and grew with each press: eleven RBs in a row went from 95 to about 500 ms to the
first frame. Sampling the UI thread over XBDM during RB presses (dotnet-runtime-xenon's
`src/mono/xsdk/xbdm_profile.py --threads Main --stacks`) put 36% of it under
`InputElement.OnAttachedToVisualTreeCore`: the hub set the section shown as its `ContentControl`'s content, so each
change took the old section out of the visual tree and put the new one in, styling each of its tiles again and making
their composition visuals. 14% more was the nursery collections those allocations brought.

`Hub` now keeps each section it has shown in a `Panel` in its place, with only the one shown visible. The first visit
to a section still attaches it (about 100 ms to the first frame); after that a change only flips `IsVisible`. On the
devkit, with the performance suite:

| | before | after | Silverlight |
|---|---|---|---|
| RB: handler, first frame | 43, 96 ms | 8, 42 ms | 17, 30 ms |
| LB back: handler, first frame | 99, 220 ms | 5, 33 ms | 19, 55 ms |
| Scrolling the games shelf, average frame | 42 ms | 33 ms | 33 ms |

The functional suite passes (15 of 15). A hub page made again (after going to another page and back) attaches the
sections once more as they're shown, as before.

## An app's own fonts (2026-12-07)

Silverdash's Avalonia build now uses its own fonts, not Inter: Noto Sans for Latin, Greek and Cyrillic, and Noto Sans
SC, JP and KR, cut down to the characters it shows (`AppFonts`, getting-started.md "Fonts"). On the devkit, from the
assembly opened to the first frame presented: 3.02 s with Inter, 3.00 s with Noto Sans (385 KB of Latin read at the
start; the CJK fonts, 3.1 MB, left until needed).

- **Fallbacks made late.** `FontManagerOptions.FontFallbacks` takes `FontFamily` objects, and making them as the app
  started took 0.5 s on a cold runtime: `AppFonts.Use` held Avalonia's setup up by 535 ms. AppFonts now hands
  Avalonia a list that makes them when it's first read. Avalonia asks the collection for a fallback only when
  FontFallbacks is set, so it can't be left empty: without it every Chinese, Japanese and Korean character drew as a
  box.
- **Read when needed.** A CJK font given to AppFonts as read-later is read when a text first asks for its family: on
  a Chinese console the 1.3 MB Chinese font took 17 ms, as the hub was first measured.
- **A font's width class.** Avalonia picks a face by weight and by stretch. A font made narrower (Noto Sans's `wdth`
  axis at 92.5, so its letters take Segoe's widths) and left with width class 4 made every text pick the bold face,
  whose class was nearer. A font's `usWidthClass` must say 5 (normal) for the faces of one family.
- **Read on a thread of their own.** AppFonts reads and parses the folder's fonts on a thread-pool thread, through
  the platform's font manager (Skia's) alone, and adds them to the collection the first time a font is asked for, on
  that thread. Silverdash's services and hub page are made meanwhile, and by the first measure the fonts are in
  (adding them took 1 ms). Launched five minutes apart on the same devkit, three times each, the hub was drawn at
  5.40–5.50 s, against 5.82–5.89 s with the fonts read as Avalonia was set up. Most of the gain came after the
  window was shown (0.46 s from there to the first frame begun, against 0.81 s), more than the reading itself took,
  so adding a parsed typeface left work undone that adding one from a stream did. Screenshots of the hub came out
  pixel for pixel the same, and Silverdash's functional tests passed.

## Native 1080p (2026-12-07)

The console's output on a 1080p TV is 1920x1080. Drawn at 1280x720, the app's frames went through the console's 2-tap
scaler, and Noto Sans came out soft beside the Silverlight build of Silverdash, which draws at 1080p. The app now draws
at the output's own size where it can:

- vulkan4xenon offers a second display mode, 1920x1080, where the output is 1920x1080, progressive and widescreen.
  xsdk shows a front buffer that size 1:1, the scaler off.
- `xenon_gpu_open(full)` takes that mode when asked and it is there; `xenon_gpu_size` gives the size taken.
- `XsdkGpu.Open(full)` draws at that size, and the window keeps its 1280x720 layout with a render scaling of 1.5
  (`XsdkWindowImpl`): controls lay out as before and draw at the display's resolution.
- `XboxApp.Native1080p`, on by default, asks for it; `env:ADK360_DISPLAY=720p` in `app.txt` turns it off.

On the devkit at 1080p, Silverdash360's first frame came as soon as at 720p: launched three times each in one
session, the hub was drawn at 5.88–5.93 s at 1920x1080 and 5.88–5.97 s at 1280x720. Scrolling the hub's first row, Skia's
render took 14.3 and 9.0 ms a frame right and left at 1920x1080 against 10.8 and 7.0 ms at 1280x720, the median frame
28 and 17 ms against 20 and 17 ms. Silverdash's `ui.screenshot` reads a frame back from the GPU at the size drawn
(`tools/screenshot.py` in Silverdash360); at 1920x1080 its text matched the Silverlight build's for sharpness.

## A still screen presents a frame a second (2026-12-15)

Turning the devkit off from Silverdash360 stopped it in the debugger: XAM printed "Detected UI hang on power-down of 5
seconds" and raised an exception from its power-down task, before it told the console to power off. When the console is
turned off, XAM checks when the title last presented (the kernel's swap tells it of each frame) and takes a title with
no frame for 5 s as hung. An app on the kit presents only when something changes, so a still screen went 10–19 s
without a frame (XAM's last-swap time read over XBDM, on Silverdash360's hub).

`XboxApp.Run` now presents a frame when a second has gone by without one, through the same one-pixel overlay that keeps
frames coming while the Guide is up; a held splash shows a frame of itself alone. On the devkit XAM's last-swap time then
changed at every read for three minutes on the still hub.

## Changing the output's mode while the app runs (2026-12-15)

A dashboard changes the resolution, the screen format and the like without starting again, and the Guide follows the
new mode. `XsdkGpu.ResetDisplay()` does the same for an app:

- The app writes the console setting, and sets a mode override of its own where it wants one (a resolution on trial,
  an HDMI timing), then calls it, on the UI thread or any thread but the render thread.
- It takes the GPU's lock, so the change comes between frames, and calls the host's `xenon_gpu_reset_display`. That
  calls xsdk's `xsdk_present_reset` with `XSDK_DISPLAY_MODE_CURRENT` (xsdk 9c38cb5): the app's override stays as it set
  it, the kernel sets the output's mode (`VdSetDisplayMode`, with the output's own flag; the one a dashboard's graphics
  passes blacked out the screen), and xsdk plans its scaler and XAM's surface for the new output. The screen is black for
  a moment.
- The swapchain stays, so Skia's surfaces stay valid. Frames keep the size they're drawn at and the console scales them:
  a move on or off 1080p with `XboxApp.Native1080p` gives `DisplayReset.ChangedSizeKept`, and the app draws at the new
  output's own size from its next start.
- Without a display (Xenia), or at a monitor size the kit scales itself, nothing changes (`DisplayReset.Unavailable`),
  and the app starts again to show the new mode, as before.

On the devkit over HDMI, Silverdash360 went through six resolutions, 640x480 to 1680x1050, and between widescreen and
normal, each on screen at once with no restart; the picture looked right in each.

## The CPU framebuffer made only when drawn into (2026-12-08)

`XsdkWindowImpl` allocated and cleared a framebuffer the screen's size when the window was made, for Skia to draw
into on the CPU. Drawing on the GPU (`XsdkGpu`) never touches it, and at 1080p it's 8.3 MB. It's now made the first
time something draws into it. Silverdash on the devkit, drawing at 1280x720, two runs each, interleaved: the title's
virtual page memory 3.0–3.3 MB lower and its available memory as much higher.

The start also marks `window made` between `content made` and `window shown`. In Silverdash, making the Window
takes about 350 ms and showing it about 450. A profile puts most of the Window's construction in loading AOT methods
on their first call (`load_method`, patches resolved, vtables made, classes initialized), not in the JIT.

## Threads' stacks (2026-12-08)

The console holds every thread's whole stack in memory, with no paging. The runtime's host now gives the threads
.NET starts 512 KB, not 1 MB (dotnet-runtime-xenon's CONSOLE.md, "Threads' stacks: 512 KB"). Silverdash's stacks
went from 14.9 to 6.9 MB. An app whose threads recurse deeply can ask for more with `env:XSDK_THREAD_STACK=<bytes>`
in `app.txt`, or give a thread its own size (`new Thread(start, maxStackSize)`).

## Skia's unused textures given back (2026-12-23)

Skia keeps the textures and buffers it drew with, up to its budget (64 MB, `XsdkGpu.ResourceCacheBytes`), and nothing
left it before that: every cover of every page visited stayed on the GPU, whose memory is the title's own. After a
frame, every two seconds, the kit now frees what Skia hasn't drawn with for ten seconds
(`XsdkGpu.PurgeUnusedAfterMs`; 0 keeps them as before). `env:ADK360_GPU_CACHE_MB` and `env:ADK360_GPU_PURGE_MS` in
`app.txt` set the two without a build, and `XsdkGpu.ResourceCacheUsage()` says what the cache holds.

Silverdash on the devkit at 1080p, one run each of the same build (the hub, both shelves scrolled twice, a tour of
its pages, 25 s idle, the shelves again):

| | hub | after the shelves | after the tour | idle | 
|---|---|---|---|---|
| kept until the budget: GPU cache | 17 MB | 28 MB | 47 MB | 47 MB |
| title memory available | 284 MB | 248 MB | 195 MB | 198 MB |
| freed after 10 s: GPU cache | 9 MB | 20 MB | 11 MB | 8 MB |
| title memory available | 291 MB | 254 MB | 240 MB | 243 MB |

The shelves scrolled as before: games 19.4 ms a frame the first pass and 17.0–18.5 warm either way, apps 23.6–24.0 and
17.3–17.7. A 32 MB budget alone held the cache at 32 MB after the tour (212 MB available), and a 24 MB budget with
the ten seconds did no better than the ten seconds alone, so the budget stays at 64 MB.

## The nursery and the stacks, left as they are (2026-12-23)

Two settings an app can make in `app.txt` were measured on Silverdash (devkit, 1080p, one run each of the same build:
the hub, both shelves scrolled twice, a tour of its pages) and left at their defaults:

| | hub drawn | available at the hub / after the tour | collections to the hub, young / full | longest frame, first scroll of games / apps |
|---|---|---|---|---|
| nursery 4 MB (the default) | 5.30 s | 288 / 235 MB | 13 / 9 | 66 / 96 ms |
| `env:MONO_GC_PARAMS=nursery-size=8m` | 5.32 s | 282 / 234 MB | 6 / 5 | 50 / 155 ms |
| `env:MONO_GC_PARAMS=nursery-size=16m` | 5.22 s | 270 / 221 MB | 4 / 3 | 50 / 146 ms |
| 8 MB and `env:XSDK_THREAD_STACK=262144` | 5.26 s | 286 / 232 MB | 6 / 5 | 51 / 90 ms |

A larger nursery is collected less often and each collection takes longer: the average frame was the same (19.1-19.5
ms on games, 21.7-24.4 on apps, 17.0-18.4 warm), fewer frames went over 50 ms on the first pass through apps (9, 5,
5, 2), and the warm passes got a frame of 117-131 ms they didn't have. Three interleaved launches of an earlier build
put 8 MB 60 ms and 16 MB 135 ms ahead from `main` to the first frame. That isn't worth 6 or 18 MB and the longer
frames. Stacks of 256 KB gave back 4 MB; Silverdash's threads used at most 55 KB in a tour, but plugins' code runs on
them too, so they stay 512 KB.

## From a slow drive, and what compressing the XEX files does (2026-12-23)

Silverdash from a slow USB stick (about 9 MB/s read, against the hard drive's 23 MB/s that the XEX loader's own
checking allows), the same package and the same saved data, devkit at 1080p, three interleaved launches each:

| | launch to `main` | `main` to .NET started | .NET started to the first frame | hub drawn |
|---|---|---|---|---|
| hard drive | 1.1 s | 0.62 s | 3.6 s | 5.34 s |
| hard drive, `default.xex` and the images compressed | 1.6 s | 0.79 s | 3.7 s | 6.10 s |
| USB stick | 2.3 s | 2.43 s | 6.3 s | 11.1 s (11.04-11.16) |
| USB stick, `default.xex` and the images compressed | 1.8 s | 1.79 s | 6.5 s | 10.1 s (9.46-10.95) |

Compressed means the XEX format's LZX, which the console's loader expands itself: `default.xex` went from 20.7 to
8.4 MB and the 20 `.ni.dll` images from 13.3 to 3.5 MB. On the stick that saved about a second, half of it in each;
on the hard drive it cost 0.76 s, 0.54 of it in `default.xex` and 0.17 in the images, since the loader is bound by the
CPU there and expanding is more work for it. The images alone are the better half of the trade: 0.17 s slower from
the hard drive, 0.64 s faster from the stick.

The kit can't make such files: `elf2xex.py` and `NiDll.cs` write the format's other kind, which only leaves out runs
of zeros, and the test's files were made with a third-party tool that isn't part of any build. An app meant for a USB
drive would need an LZX compressor in `Adk360.Build`. The larger part of what the stick costs is after .NET starts
(6.3 s against 3.6): the assemblies, which Mono reads whole (26.9 MB in Silverdash's package, about half of them by
the first frame; 10.4 MB deflated), the fonts and the pictures. Compressing the assemblies would need the runtime to
expand them as it reads them, and wasn't tried.

## The render's wait for its batch without reflection (2026-12-08)

`RenderThread.Begin` waits for the render to take the batch the UI thread committed. It read Avalonia's private
`Compositor._pendingBatch` with `FieldInfo.GetValue` each frame. That checks the field's declaring type by its
name, a new string each call. It's an `UnsafeAccessor` now, which reads the field directly. On Silverdash's games
shelf the first 40-step pass had one nursery collection instead of two, at 35.0 ms a frame (36.1 before).

## A page kept in the frame when left (2026-12-08)

Silverdash's hub was made again on each visit, as its Silverlight pages are. Its sections' views outlive it, so B back
to it put the shelves back in the visual tree, and A on a title took them out. Attaching was the biggest part. Each
`InputElement` attached walks its descendants again (`UpdateIsEffectivelyEnabled`), and the kit's `Hub` re-added its
section on attach after clearing its panel on detach. An `AppPage` with `KeepWhenLeft` is now hidden in the frame
when left instead of taken out. The factory returns the same page to come back to it, and a different one replaces
it. A kept page hears it's left and shown from `OnNavigatedFrom` and `OnNavigatedTo`, not from being attached. `Hub`
has `Leaving` and `Returning` for its page to call. The frame's pages are now in a `Panel` (its `Content`).

Later (2026-12-13), the frame tells a `Hub` on a kept page itself: `Leaving` after the page's `OnNavigatedFrom` when it
hides it, `Returning` after its `OnNavigatedTo` when it shows it again. The page needn't call them. Calling them as
well does nothing more, so Silverdash's calls stay.

On the devkit, games shelf, five rounds each:

| | A on a title: first frame, ready | B back: first frame, ready |
|---|---|---|
| hub made again | 119-120, 185-193 ms | 129-151, 195-234 ms |
| hub kept | 93-95, 169-197 ms | 30-32, 161-169 ms |

With the hub made again but its parts made once (Silverdash's factory kept the page), B's first frame had been
155-181 ms. A theme change makes Silverdash's hub again (its parts took the theme's brushes). That path and the
functional tests (15) ran as before.

## The render thread on a core of its own (2026-12-08)

`XboxApp.RenderHardwareThread` is now 2. On 1 the render thread shared the UI thread's core, and while both were
busy each got about half of it. The runtime now spreads the threads it starts over 4, 5, 1 and 3, leaving 2 out
(the fork's CONSOLE.md, "The runtime's threads spread over the hardware threads"); before, every thread but the
render thread ran on 0 with the UI thread. `ADK360_RENDER_HW` in the environment (an `env:` line in app.txt) sets
another hardware thread.

Silverdash on the kit, two runs each alternated, the old placement against the new: text laid out while the games
shelf scrolled into new tiles took 128-133 ms for 152 layouts against 300-331, and 50 titles' names laid out on the
UI thread 27 ms against 33-40. The shelf's frames averaged 31.2-31.6 ms against 33.4. The functional tests (15)
passed.

## The samples on the devkit (2026-12-08)

Each sample's check (`Build-XboxApp.ps1 -Arguments 20`, VideoApp 60) on the devkit, through `Run-OnDevkit.ps1`: all
pass, as in xenia-edge. InputApp 5 of 5, ListApp 5, TextApp 1, ImagesApp 3, AnimationApp 4, HubApp 12, StorageApp 2,
NetworkApp 1, BindingXaml 5, GuideApp 3 (XAM's message box and keyboard over the app), VideoApp 17.

- **VideoApp** failed at first: `adkmedia.dll` didn't load at 0x8F000000 (`STATUS_CONFLICTING_ADDRESSES`); at
  0x88000000 it does ([Media playback](media.md), "The DLL"). The XEX conversion `Run-OnDevkit.ps1` did then (xextool
  `-r a -m d`) wasn't needed: see "XEX files on the devkit, unconverted" below.
- **XAM's toasts over the host's splash.** At 1920x1080 (`XboxApp.Native1080p`) a sign-in toast shown while the app
  started stayed on the vulkan4xenon logo until the first frame: xsdk stopped the splash's frames when the app opened
  its display, as it told XAM of the 1920x1080 front buffers then. Fixed in xsdk (xenosworks/xsdk#16): the splash's
  frames go on until the first frame, and XAM is told of the front buffers then. With a host linked against it,
  ListApp's toast came and went over the logo on the devkit; the kit's `runtime\xenon` profile gets the fix when it's
  made again against that xsdk.

## The Silverlight runtime's repeats (2026-12-08)

Silverdash's hub on the Silverlight runtime scrolled more pleasantly with a held D-pad than the ADK did with GamePad's
350 / 180 ms repeat. The runtime makes its gamepad repeats itself, in its native `npctrl.dll`, not through XAM's
keystrokes: a thread reads each controller every 16 ms, and an input tick every 16 ms counts each held input down.

- A held D-pad direction repeats `GamePadButtonDown` after 375 ms, then every 30 ms, without speeding up (on the 16 ms
  tick, about 384 ms and then every 32 ms). No other button repeats.
- A trigger, or a stick, repeats every 375 - 345 x (how far it's pulled or pushed, 0 to 1 past its dead zone) ms,
  worked out again for each repeat: every 30 ms all the way.

GamePadInput now repeats the D-pad as the runtime did, and TileGrid moves with the stick and a held trigger as often as
the runtime repeated them (GamePadInput.AnalogRepeatMs). A step every 30 ms, each scroll of 150 ms taking over from the
one before, glides rather than stepping: what made the Silverlight build's shelves feel smooth was the repeat rate,
not the scroll.

## Skia's uploads from cached memory (2026-12-08)

skia-xenon e3b2d14 stages the texture uploads vulkan4xenon copies on the CPU in its cached memory instead of its
write-combined memory, which the CPU reads at about 21 MB/s ([media.md](media.md), "Uploads from cached memory").
AvaloniaBench on the devkit, one host with `env:SKIA_XENOS_STAGING=wc` for the old staging, before and after: no scene
slower; the scenes of covers faster, grid 44.4 -> 49.5 fps (95th percentile 68.6 -> 37.2 ms), tiles 53.3 -> 55.6
(29.4 -> 21.4 ms), pages 53.6 -> 54.4 and hub 55.9 -> 56.6; the static scene's last frame the same to the byte. grid's
presenting passes took 34.6 ms on average before (GPU 13.0 ms of it) and 25.4 after (GPU 3.8): vulkan4xenon copies an
upload in the submit, which the bench counts as the GPU's.

## XEX files on the devkit, unconverted (2026-12-09)

The XEX files the kit writes (`default.xex` from elf2xex.py, the `.ni.dll` images from `Adk360.Build nidll`,
`adkmedia.dll`) are unencrypted and unsigned. Sent as they are to the RGLoader devkit (kernel 17559), HelloApp's
title, its ten `.ni.dll` images and VideoApp's `adkmedia.dll` all loaded and ran, the video playing. So
`Run-OnDevkit.ps1` (now `adk360 devkit`) sends the package as it is, with no xextool and no Python.

What the conversion changed, compared byte for byte: it compressed the image (basic compression, no encryption),
added an empty `XEX_HEADER_CHECKSUM_TIMESTAMP` header, set a fixed file key, wrote an RSA signature and recomputed
the header digest (SHA-1 over the headers, as elf2xex.py computes it). A file with the signature and key zeroed
loaded too: the devkit's kernel doesn't check them. The earlier failure blamed on unconverted files was
`adkmedia.dll`'s base address.

## All four controllers (2026-12-13)

`XboxApp` read only the controller in the first slot (`xenon_pad_state`, `XamInputGetState(0, ...)`), so a controller
in slots 2 to 4 did nothing. It now reads all four each frame through XAM's `XamInputGetState`, P/Invoked by ordinal
(`xam.xex` #401) as `Guide`'s calls are, with no change to the host; `GamePadInputs` keeps a `GamePadInput`, the
Guide's hold and the BACK and START timer for each controller.

On the devkit, a probe app with a controller idle in slot 1 and XBDM's `autoinput` driving slots 2 and 4
(`autoinput user=1 bind`, `connect`, then `setpacket` with a little-endian `XINPUT_GAMEPAD`):
- Slot 2's A, D-pad down, a held D-pad right (seven repeats), the left stick and the right trigger, and slot 4's B and Y,
  each reached the focused element with its `UserIndex` (1 and 3), and `GamePadInputs.LastUserIndex` followed the
  last press.
- BACK held on slot 2 and START on slot 4 together for 1.5 s didn't end the app; BACK and START on slot 2 for 1.6 s
  did (status 0).
- Reading all four slots took 33 us a frame on average over the first 120 frames, the first calls' lookup included.

That was the third run, its presses held 300 ms and sent 12 s after the app started. In the first two, presses of
150 ms sent 4 s after the start mostly didn't reach the handler, and one run's first event was an up with no down
before it; the probe also read the four slots itself each frame then. Not explained yet. In xenia-edge (20261129.1)
slot 1 reads as connected and slots 2 to 4 as not, as InputApp's check logs.

## Keystrokes, dead zones and the Guide's pause (2026-12-16; not run on a console yet)

What [input.md](input.md) describes, checked on a PC with scripted input (`tests\InputCheck`, 116 checks), not yet with a
real remote, keyboard or chatpad. What it's built on, from reading how the console gives its input:

- **Keystrokes.** The media remote, USB keyboards and chatpads come through one call, which also gives the controllers'
  buttons unless it's asked only for the others: the kit asks for keyboards and remotes, so a press comes once. A
  stroke is a key's code, its character, whether it went down, repeats or came up, the modifiers, and the controller. A
  chatpad's has the controller it's on; a USB keyboard's and the remote's have the one that was asked for.
- **Repeats** come from the console, for the last key pressed: after 400 ms, then every 100 ms, or 150 ms on the remote.
  The remote's button comes up 150 ms after its last signal, so the kit uses the console's repeats for it, where the
  D-pad's every 30 ms would run on for five steps.
- **The remote's codes.** A stroke has the button's infrared code beside its key. Two codes make most of the keys that
  matter: X is 0x68 on an Xbox remote and 0x13, channel down, on a Media Center one; the same goes for A (0x66, 0x12). B
  and Live TV are both 0x25, Y and Guide both 0x26, and the code is all a title gets, so those don't tell the remotes
  apart. The Xbox remotes' channel buttons are 0x6C and 0x6D; the four colours are 0x5B to 0x5E.
- **The console acts on some buttons too**, whatever the title does: Play, Pause, Next and Previous also work the
  background music.
- **An unplugged keyboard** gives no up for a key that's down: the kit lets go of one that has had no repeat for 1 s.
- **While the console's UI has the input** a title gets no strokes, and its controllers read as at rest.
- **The message box** takes 42 characters of title, 42 of a button and 383 of text.

**The controllers' thread.** Reading between frames takes the reading (33 us for four controllers, above) off the UI
thread, which copies what changed under a lock once a frame. 1,000 polls and frames at rest allocate nothing.

**The animations' pause** stops the one stopwatch Avalonia 12.2.1 takes every animation's time from. On the PC a
transition stood still for 0.6 s, the frames going on, and then went on from there.

**The 8 s of frames after a notification** (`Guide.KeepsPresenting`) now follow only the ones that can come with a toast:
the console's UI, a sign-in, a storage or input device, the connection to Xbox LIVE, an invitation, finished content, a
friend's request. A friend's presence or the music's state no longer has a still screen present every vblank.

**Fonts.** Avalonia asks each fallback font in turn for a character, which read each from the disk first. The kit now
reads the characters each read-later font has from its cmap table (0.5 ms a font on the PC; the Chinese fonts of
Silverdash have 2,600 to 3,700 ranges) and gives Avalonia those, until the font is read. Remembering the characters no
font has isn't possible from outside Avalonia, whose lookup doesn't ask the app's collection; with the ranges it reads no
file, and took 13 us on the PC with both fonts read, 56 with ranges to go through.

To check on a console:
- an Xbox remote's and a Media Center remote's every button, and one held, with the legends following;
- a USB keyboard's letters, shifted, with AltGr and another layout, and its function keys; a chatpad's with both
  coloured keys; a keyboard unplugged with a key down;
- typing in a `TextBox` and in `OnScreenKeyboard`, with the Guide opened in the middle;
- the press that closes the Guide or a dialog not reaching the app;
- the Guide over an animation, and a dialog given to the second controller;
- the box after an exception, unanswered for two minutes, with the Guide open as it's thrown, and as the app starts; the
  box at the next start after a full JIT pool and after an exception on another thread; a crash while a video plays; four
  quick ends in a row;
- how long a fallback lookup takes with all of Silverdash's read-later fonts unread (about 12,000 ranges to go through).

## Methods resolved ahead, and what else a start is made of (2026-12-23)

Silverdash on the devkit, AOT from its profile, the console's output at 640x480 (comparisons within the session
only). `main` to the first frame with no debug server, launches taken in turn:

| | `main` to the first frame |
|---|---|
| before | 3.47-3.66 s |
| the images' methods resolved ahead on a thread of the host's, CoreLib first | 3.21-3.23 s |
| the app's assembly first, CoreLib last (the order the build writes to `ahead.txt`) | 3.12-3.14 s |
| and xsdk's locks trying 100 times before they wait | 2.93-3.00 s |
| the locks alone, no thread | 3.38-3.39 s |

The thread resolves 11 000 to 14 000 methods in 1.2-1.7 s (docs\aot.md, "Resolved ahead"). Memory available at the
hub is 10 MB less (325.5 to 315.5 MB), for the classes it sets up that a session wouldn't have reached that early;
after a tour of the app the two are 1.6 MB apart.

What didn't help:

- Two or three threads resolving ahead: 3.31-3.42 s without the locks' change (they queue on the runtime's locks),
  2.90-2.99 s with it against 2.93-2.95 for one.
- Trying a lock 400 or 1500 times: the same as 100. 6000 times: 3.00-3.02 s.
- Two or three threads loading the images: 622-627 and 642-681 ms against 601-609 for one. The console loads one
  image at a time, about 36 ms a megabyte of file.
- The splash picture drawn faster (xsdk: `xsdk_splash_begin` 50 to 28 ms for a 1280x720 picture): nothing at the
  start, where the images' loading runs beside it and takes longer.

A start sampled over XBDM has no hot function: half the main thread's samples are the runtime loading compiled
methods and setting classes up, spread over hundreds of functions. Moving that work to another core is what paid.

Without a splash picture the first frame came 1.7 s later in one comparison (the window shown to the first frame 2.5 s
instead of 0.75): not looked into.

HubApp in xenia with the same host, which gets no `ahead.txt` (its images are whole assemblies): 12 of 12 in two
runs of three; the third, a run 1.6 times slower from its first line, missed seven of the input checks.

## Large objects, and what a collection of everything costs (2026-12-23)

An app's first scroll through pictures it reads from files ran at 28-32 ms a frame in most runs, 19-21 in some.
The difference was three or four collections of the whole heap, each stopping the app twice for 15-40 ms, and what
asked for them was `FileStream`: opened with a 64 KB buffer, it allocates that buffer anew for every file, and an
array of 8 000 bytes or more is a large object, freed only by a collection of everything. 280 files opened that way
are 18 MB, and the collector starts such a collection when the large objects since the last pass a third of the heap
(16 MB at least).

For an app that reads many files: open the stream with a buffer of 1 (which turns `FileStream`'s own off) and read
through a buffer from `ArrayPool<byte>.Shared`, given back when the stream is closed; or read a small file whole
into a pooled array. Silverdash's `XboxFileSystem.OpenStream` does the first: 28.4-32.1 ms a frame to 20.4-24.1 at
1080p over four runs each, with no collection of everything during the scroll.

To see an app's collections, put `env:XSDK_GC_LOG=1` in app.txt: as the app returns from `Main` the host lists each
with what asked for it, how long it stopped the app, and for a collection of everything the large objects allocated
before it by class and size. `env:XSDK_ALLOC_TRACE=<bytes>` adds the managed stacks that allocate arrays of one size
(dotnet-runtime-xenon's CONSOLE.md, "Collections listed").

Other figures from the same runs, Silverdash at its hub at 1080p: 88 MB of virtual pages (the C heap 25 MB and 20 MB
more in large blocks; the collector 31 MB for 15 MB of live objects; its card table 8 MB, whatever the app), 47 MB
of images (the XEX 30 MB, of which the JIT's pool is 8; the .ni.dll files 17), 296 MB free. A collection of the
nursery, 4 MB, stops the app for 20-35 ms; smaller nurseries stopped it for less, more often, and scrolled slower.

HubApp in xenia with the host these runs used: 12 of 12.

## Who holds an app's memory (2026-12-24)

Silverdash at its hub has about 45 MB in the C heap, which until now had no owners. A host linked to count them
(dotnet-runtime-xenon's CONSOLE.md, "Who holds the C heap") says:

- **22 MB is the app's assemblies**, 53 of the package's 94 by the hub. The console maps no files, so each assembly
  is read whole into memory at its load and stays: `System.Private.CoreLib.dll` 4.9 MB, `System.Private.Xml.dll`
  3.1 MB, `Avalonia.Base.dll` 2.6 MB. An AOT image doesn't replace its assembly, whose metadata the runtime still
  reads, and a package isn't trimmed, since plug-ins may call anything. An assembly the app doesn't reference isn't
  loaded; one it references is, soon after start, whether its code runs or not (loading them at first use was tried
  in the runtime and gained nothing). So the cheap megabytes are in the references: a package reference used on one
  rare page costs its DLL's size from the start.
- **19 MB is the runtime's own data** about the classes and methods in use, 3.8 MB of it the tables that answer
  "does this class implement that interface".
- **Skia has 2.6 MB** at the hub and 14.6 MB after a tour of the pages; vulkan4xenon under 1 MB.

The JIT pool's use is in [aot.md](aot.md), "Sizing it".

For an app's own large objects, `xsdk_host_large_objects` (`[DllImport("__Internal")]`, a byte buffer, its size, and
1 to reset the count) gives what was allocated since the last reset by class. The runtime counts them from the first
call on, so call it once with reset where the count should begin. Silverdash's were the pixels of its
tiles' pictures, an `int[]` of 262 KB each: borrowed from a small `ArrayPool<int>` of the app's own now, since the
shared pool keeps what it is given for each thread and core (32 arrays a size and core), which is no bound
at all for arrays this size.

## A start, step by step (2026-12-24)

To see where an app's start goes, put `env:XSDK_START_TRACE=1` in its `app.txt` and read `default.log` after a run.
Every `startup:` line (`XboxApp.Mark`) then names its thread and carries the host's counters, and the kit marks more
of its own steps: the window opened and the first layout done, the frame loop entered and its first jobs run, the
render thread's first two frames begun, drawn and past their vertical blank, and the splash released, faded and
gone. When the splash has faded the host writes `start-files.txt` beside `default.xex`: each file opened, looked for
or listed, with when, how long, on which thread and what was read from it (`XboxApp.WriteStartFiles` for an app that
holds no splash). `XboxApp.StartTrace` tells an app the trace is on, for marks of its own. The runtime port's
CONSOLE.md, under the same heading, has the counters' order and what the host prints. The trace costs a start about
70 ms; without the line in `app.txt` nothing is counted.

What a start of Silverdash showed, which holds for any app (its AVALONIA.md has the whole table):

- **A held splash hides the first frame.** With `SplashScreen.Hold`, "first frame presented" is a frame of the
  splash alone: the app is on screen when the splash is released. Time that, not the first frame.
- **Showing a page counts as a move.** `Hub` and `Pages` call `UiIdle.Input` when they show something, the first
  time too, so background work that waits with `UiIdle.WaitWhileMoving` stands still for its quiet time right after
  the start. Work the first screen needs shouldn't wait there: Silverdash's library took a second longer to appear
  for it.
- **Read files whole.** A read call costs 0.03–0.12 ms whatever its size; a 3.7 MB picture read 1 KB at a time was
  450 ms, in one read 40 ms. An open or a stat is 0.1–0.3 ms on the hard drive, and 25–30 ms on an empty DVD drive.
- **Most of a start is first calls.** On the main thread, 4 000 compiled methods were called for the first time
  before the hub showed, 0.8 s with everything they set off (classes brought in, an assembly read), against 0.14 s
  in the JIT and 0.27 s reading files; the first figure holds part of the last, so they don't add up.
  The main thread waits for the native images (0.6 s for 14 MB) before the runtime starts.

Since then (2026-12-24, the same day's second pass; Silverdash's AVALONIA.md, "A fifth round", has the figures):

- **The runtime starts while the images load**, and each assembly waits for its own image (the runtime port's
  CONSOLE.md, "The runtime starts while the images load"). Nothing to do in an app.
- **A held splash's first frame is rendered before the app's first jobs.** The first render of all takes about
  0.2 s whatever it draws, as Skia and the GPU start up. The frame loop used to run the dispatcher's jobs first,
  which build the app's first page, and then wait for that render. Now, with `SplashScreen.Hold`, it runs only what
  lays out and commits the splash's image, begins the frame, and runs the jobs while the render thread works:
  Silverdash's splash was released 0.2 s sooner. An app that holds no splash starts as before. `FirstPresented` can
  therefore come while the first page is still being built: work meant for "once the app is on screen" belongs on
  `SplashScreen.Dismissed` when a splash is held. The mouse stays blocked until the splash is dismissed, as it is
  before the first frame.
- **`splash.raw` is read once, off the main thread**, into native memory (`SplashScreen.Hold` starts the read), in
  place of a 3.7 MB managed array on the large object heap. The pixels are freed where nothing takes them too: with
  `FadeOutMs` at 0, or when `Run` ends before it has made the window.
- **Under a held splash nothing is on screen to disturb**: work that stands aside for the user
  (`UiIdle.WaitWhileMoving`) can skip its wait until `SplashScreen.Dismissed`. Silverdash's covers did, 0.25 s each
  batch, and decoded only when the UI was idle.

## Popups

`tests/NotifyCheck` shows a popup at each corner and in the middle, seven seconds apart, and ends. The console shows a
popup in the display's overlay, which no screenshot holds, so the app reads the overlay's place from the display's
registers and writes it to its log beside the frame's size.

- **In 1.4.0 the popups kept to the top left of the screen** where the app's frames are the size of the output
  (1920x1080 at 1080p, 1280x720 at 720p): the console places them by its own record of the display, which the runtime
  left as the system before the app had it, 1280x720 or 640x480. The four corners made a rectangle ending near the
  middle of the screen ([issue 3](https://github.com/Digiex/Xbox360ADK/issues/3)). xsdk now writes that record for the
  app's frames (xsdk `adk` a6dfcf0).
- **With that xsdk, on the devkit over HDMI (2026-12-29),** the console set to each mode in turn: at 1080p the popups
  ran from (0, 80) top left, (1280, 80) top right, (0, 864) bottom left and (1280, 864) bottom right, to (1775, 999) at
  the far corner, in the 1920x1080 frame, and the middle one from (768, 472) to (1110, 607); at 720p from (0, 54),
  (768, 54), (0, 576) and (768, 576) to (1183, 666) in the 1280x720 frame; at 480p, the frame letterboxed, from (0, 0),
  (768, 0), (0, 564) and (768, 564) to (1184, 684). A popup's left edge is on a multiple of 256 pixels where it isn't
  at the frame's own.
- At 1080p, another copy of the app started over the running one three times in a row came up each time.
- The places were read from the registers, not looked at on a screen.
