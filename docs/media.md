# Media playback

An app plays video and sound with `MediaPlayer` (`Adk360.Platform`) and shows the video with `VideoView`
(`Adk360.Controls`). Underneath is [FFmpeg](https://ffmpeg.org), built for the console by
[FFmpeg-xenon](https://github.com/Digiex/FFmpeg-xenon), and the kit's native playback, `native\media`, built into a
DLL of its own, `adkmedia.dll`, which goes beside the app's `default.xex` and is loaded the first time a player opens.
An app that plays nothing doesn't carry it, and the host XEX is the same for every app.
[`samples/media/VideoApp`](../samples/media/VideoApp) plays a clip.

```csharp
var player = await MediaPlayer.OpenAsync("Assets/clip.mp4");   // off the UI thread; paused at the start
video.Player = player;                                         // a VideoView in the layout
player.Ended += () => ...;
player.Play();
...
player.Dispose();                                              // one player at a time
```

Status: VideoApp's 17 checks pass on the devkit (2026-12-08) and in xenia-edge, with the DLL: the clip opens in
264 ms on the devkit, plays with its sound and no frame dropped, pauses, seeks, ends and plays again, and closing a
player gives the DLL's heap back. On an RGH console it hasn't run yet. That was the DLL over FFmpeg-xenon b0ab7ae;
the one over 17dc4b7, which adds the Windows Media set and the other formats below, has run only in Xenia (its decode
checks, and WMV and WMA playing in Silverdash360).

## What plays

FFmpeg-xenon's build: H.264, HEVC, MPEG-4 Part 2, MPEG-1/2, VP8, VP9, WMV 7/8/9 and VC-1, Flash video (Sorenson),
Motion JPEG and Theora video; AAC, MP3, MP2, AC-3, E-AC-3, DTS, Vorbis, Opus, FLAC, WMA (1/2, Pro, Lossless), ALAC,
ADPCM and PCM sound; in MP4/MOV, Matroska/WebM, AVI, ASF (.wmv, .wma), xWMA, FLV, MPEG-TS/PS, MP3, Ogg, WAV, AIFF, CAF
and HLS playlists (no RealMedia), from a file (any drive:
`Assets/clip.mp4` in the app's folder, `usb:/Videos/a.mkv`, `hdd:/...`) or over `http://` (no `https://`). Its
decoders decode bit-exactly as FFmpeg does on a PC, in Xenia (FFmpeg-xenon's `xsdk/README.md` has the checks and their
speeds). In Xenia, H.264 decoded 854x480 at about 450 frames a second and 1920x1080 at about 105 with 6 threads; the
console's speed is still to be measured.

## Setting it up

The app's runtime profile is the usual one (`runtime\xenon`); what plays media is the DLL:

1. Build FFmpeg-xenon (in WSL; about a minute):

    ```sh
    git clone -b xenon https://github.com/Digiex/FFmpeg-xenon.git ~/build/ffmpeg-xenon
    XSDK=~/xsdk ~/build/ffmpeg-xenon/xsdk/build_ffmpeg.sh       # ~/build/ffmpeg-xsdk
    ```

2. Build `adkmedia.dll` into `runtime\media` (`native\media\Makefile` in WSL; xsdk has to have title DLLs, which it
   has from its `dll-modules` work on):

    ```powershell
    .\tools\Build-MediaDll.ps1
    ```

3. Turn media on in the app's project, as VideoApp does:

    ```xml
    <Adk360Media>true</Adk360Media>
    ```

    The build then puts `adkmedia.dll`, `COPYING.LGPLv2.1` and `FFMPEG-NOTICE.txt` beside `default.xex`
    (`Adk360MediaDir` takes them from another folder).

Without the DLL beside `default.xex`, `MediaPlayer.Open` throws a `MediaException` saying so.

**Xenia and 0x84000000.** In xenia-edge, JIT code in the 64 KB from 0x84000000 doesn't run (`Code fetch fault at
84000000`); the cause isn't known, nor whether a console does the same. A host with FFmpeg linked in was large enough
for its JIT pool to reach that address in VideoApp's run, which is one reason FFmpeg is in a DLL now: the plain host's
pool starts at 0x83350000 and VideoApp's run used 3.6 MB of it. A host whose JIT code does reach it can be made with
`New-RuntimeProfile.ps1 -JitAvoid84` (the runtime's `link_check.sh` `JIT_AVOID_84=1`), which pads the image's `.bss`
so the pool starts past it.

## The DLL

`native\media` holds the DLL's source: `adk_media.c`, the playback, which exports its functions by ordinal
(`XSDK_EXPORT`, from 1, without gaps), and `runtime.c`, the C runtime it runs FFmpeg on. `MediaPlayer` P/Invokes the
ordinals (`[DllImport("adkmedia.dll", EntryPoint = "#2")]`), and the runtime loads the DLL from beside `default.xex`
(`XexLoadImage`) the first time one is called, `adk_media_init` (ordinal 1), which `MediaPlayer` calls once before any
other. In xenia-edge loading the DLL and starting its runtime took 74 ms.

- **Its own C runtime.** The DLL links its own xsdk and C library: the host has one, and the two share the process,
  nothing else. `adk_media_init` sets up what xsdk's title start would (its locks, pthreads, the C library's
  per-thread state, the constructors), as Https360's `https360.dll` does. Its heap is reserved apart, 64 MB of
  address space for small blocks; FFmpeg's frames and other blocks of 256 KB and more are mapped apart and given back
  as they're freed. `MediaPlayer.NativeHeapKB` is this heap's use.
- **Its log** goes to the app's (`default.log`): xsdk's log in the DLL would open the app's log file afresh, so its
  lines, and FFmpeg's errors, go through a function of the host's (`adk_native_log_sink`, `native\xenon_display.c`)
  that `MediaPlayer` hands to `adk_media_init`.
- **Its base** is 0x88000000, and the image (9.4 MB of file, 12.1 MB loaded, with FFmpeg's tables) ends at
  0x88C20000. The console's loader doesn't relocate a XEX: it maps one at its base or answers
  `STATUS_CONFLICTING_ADDRESSES` (0xC0000018), so the base has to be free in every app. At 0x8F000000, where xsdk's
  small `dll_target` loads, the devkit refused it: while an ADK app runs, 64 KB pages are mapped at 0x8C000000,
  0x8E000000 to 0x8E060000 and 0x8F040000 (XBDM's `walkmem`; none of them the app's own, and a Silverlight app's
  process has 0x8A, 0x8C and 0x8E taken too), and 0x8F040000 falls inside the DLL. From the end of
  the host's image (0x84350000 for VideoApp's) to 0x8C000000 nothing is mapped; 0x88000000 leaves the host's image
  room to grow to 96 MB, and is clear of `https360.dll` (0x8D000000) and unrar360 (0x8C000000), so an app can load all
  three. Which bases an RGH console's system takes is still to check.
- **It stays loaded** until the app ends, as the runtime keeps every DLL a P/Invoke loads. xsdk's DLL notes say to
  unload a DLL before the title exits: one run on a console that exited with a DLL still loaded ended in System Error
  E71, cause unknown. The kit closes a player still open as the app ends (`XboxApp.Run`), so the DLL's threads have
  ended, but doesn't unload the DLL; that's for the runtime to do, once a console can show whether it helps.

## How it plays

`adk_media.c` runs three threads of its own for a player beside FFmpeg's decoding threads:

- **The demuxer** reads packets ahead into a queue for each stream (up to 8 MB of video and 1 MB of sound), and seeks.
- **The audio thread** decodes, converts with libswresample to the console's audio frames (256 samples of 6 channels
  at 48 kHz, planar float; stereo goes to the front pair) and queues them through xsdk (`xsdk/audio.h`). The frames
  the console has taken say which samples are playing, and that sets the clock.
- **The video thread** decodes, waits for each frame's time on the clock, converts it to BGRA with libswscale and
  hands it out. A frame more than 40 ms late is dropped before its conversion.

The clock runs from the time it was last set at by the wall clock: the sound sets it as each frame plays, so the
pictures follow the sound, and it goes on by itself where there's no sound, or none left. Seeking goes to the key
frame at or before the time and drops what decodes before it.

**Threads.** The app's UI thread is on hardware thread 0 and its render on 2 (`XboxApp`). The demuxer and the audio go
on 1; the video thread on 3; FFmpeg's decoding threads (3 of them, frame and slice threading) on 3, 4 and 5
(`av_xsdk_set_hardware_threads`, which FFmpeg-xenon adds), the two cores the UI and the render leave.

**Frames on the screen.** `VideoView` copies each new frame, once an app frame (`XboxApp.Frame`), into a
`WriteableBitmap` that Skia draws scaled to the view. The conversion to BGRA is on the video thread, on the CPU: in
Xenia libswscale took 5-6 ms a 480p frame, 11-12 at 720p and 21-28 at 1080p. That's fine at 480p and close at 720p;
1080p needs the frames converted on the GPU instead (the three YUV planes as textures and a shader), which is the next
step. `MediaPlayer.CopyFrame` hands out the frame and its layout, so only the conversion changes.

**Memory.** A player holds three BGRA frames at the video's size (1.6 MB each at 480p, 8 MB at 1080p), the packet
queues, and FFmpeg's decoder with its reference frames for each decoding thread (FFmpeg-xenon's README has the peaks:
H.264 at 1080p with 6 threads, 54 MB). Closing the player frees all of it: VideoApp opens and closes it five times
and checks that the DLL's heap is back where it was (`MediaPlayer.NativeHeapKB`; in Xenia 15.9 MB with the 480p clip open, 0 KB after each close).

## The API

| Member | Does |
|---|---|
| `MediaPlayer.Open(path)`, `OpenAsync(path)` | opens a file or an `http://` URL, paused at its start; `MediaException` if it can't, or while another player is open |
| `Width`, `Height`, `FrameRate`, `AudioChannels`, `AudioRate`, `Duration`, `Codecs` | the streams (0 for a stream it hasn't) |
| `Play()`, `Pause()`, `Seek(time)`, `Position`, `Volume` (0-1) | the usual |
| `State` (`Paused`, `Playing`, `Ended`, `Failed`); `StateChanged`, `Ended`, `Failed` | read and raised on the UI thread, once a frame |
| `CopyFrame(lastNumber, copy)` | the newest frame (BGRA), for a view of the app's own; `VideoView` uses it |
| `Stats` | frames decoded, shown and dropped, the audio's frames queued, played and silent, the packets queued |
| `Dispose()` | stops and frees the player |

## Licence

FFmpeg is licensed under the LGPL 2.1 or later, so an app that's handed out with it carries the LGPL's obligations
(FFmpeg-xenon's `xsdk/README.md`, "Licence", has them in full). FFmpeg is linked into `adkmedia.dll`, not into the
app: the app uses it through the DLL, which it loads when it runs, so a user can swap in an `adkmedia.dll` of their
own build, with FFmpeg changed, without the app's own code (the LGPL 2.1's section 6(b), a library mechanism that uses
the copy present on the user's system at run time). The DLL keeps its ordinals across builds for that.
`tools\Build-MediaDll.ps1` writes two files beside the DLL, which go into every package with `Adk360Media`:

- `COPYING.LGPLv2.1`, the licence's text;
- `FFMPEG-NOTICE.txt`, which says the app uses FFmpeg under the LGPL, that `adkmedia.dll` can be replaced, and where
  the source of both is, at the commits they were built from: FFmpeg-xenon's, and the kit's `native\media`, which
  holds the playback code linked with it.

Whoever hands out an app with media still has to offer that source as the LGPL says (a link to the commits is the
usual way while they're public).
