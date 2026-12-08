# Media playback

An app plays video and sound with `MediaPlayer` (`Adk360.Platform`) and shows the video with `VideoView`
(`Adk360.Controls`). Underneath is [FFmpeg](https://ffmpeg.org), built for the console by
[FFmpeg-xenon](https://github.com/Digiex/FFmpeg-xenon), and the kit's native playback, `native\adk_media.c`, linked
into the host XEX. [`samples/media/VideoApp`](../samples/media/VideoApp) plays a clip.

```csharp
var player = await MediaPlayer.OpenAsync("Assets/clip.mp4");   // off the UI thread; paused at the start
video.Player = player;                                         // a VideoView in the layout
player.Ended += () => ...;
player.Play();
...
player.Dispose();                                              // one player at a time
```

Status: **run in Xenia only** (VideoApp's 17 checks pass in xenia-edge). Nothing here has run on a console yet.

## What plays

FFmpeg-xenon's build: H.264, HEVC, MPEG-4 Part 2, MPEG-1/2, VP8 and VP9 video; AAC, MP3, MP2, AC-3, E-AC-3, Vorbis,
Opus, FLAC and PCM sound; in MP4/MOV, Matroska/WebM, AVI, MPEG-TS/PS, MP3, Ogg and WAV, from a file (any drive:
`Assets/clip.mp4` in the app's folder, `usb:/Videos/a.mkv`, `hdd:/...`) or over `http://` (no `https://`). Its
decoders decode bit-exactly as FFmpeg does on a PC, in Xenia (FFmpeg-xenon's `xsdk/README.md` has the checks and their
speeds). In Xenia, H.264 decoded 854x480 at about 450 frames a second and 1920x1080 at about 105 with 6 threads; the
console's speed is still to be measured.

## Setting it up

FFmpeg is linked into the host only for apps that play media: it adds 7.6 MB of code and 1.6 MB of tables to
`default.xex`. Those apps take a runtime profile of their own:

1. Build FFmpeg-xenon (in WSL; about a minute):

    ```sh
    git clone -b xenon https://github.com/Digiex/FFmpeg-xenon.git ~/build/ffmpeg-xenon
    XSDK=~/xsdk ~/build/ffmpeg-xenon/xsdk/build_ffmpeg.sh       # ~/build/ffmpeg-xsdk
    ```

2. Make the profile with media, under a name of its own:

    ```powershell
    .\tools\New-RuntimeProfile.ps1 -Name xenon-media -Media -JitAvoid84
    ```

    `-JitAvoid84` is for running in Xenia (below); leave it out for a console.

3. Point the app at it in its project, as VideoApp does:

    ```xml
    <Adk360RuntimeProfile>$(MSBuildThisFileDirectory)..\..\..\runtime\xenon-media</Adk360RuntimeProfile>
    ```

In a profile without media, `MediaPlayer.Open` throws a `MediaException` saying so.

**Xenia and 0x84000000.** With FFmpeg in it, the host is large enough that its JIT pool (16 MB, after the image's
code and data) holds 0x84000000. In xenia-edge, JIT code in the 64 KB from that address doesn't run: a call there
finds no function and the app crashes (`Code fetch fault at 84000000`). The same code runs from any other address
of the pool, and a title's own code runs there, so the cause is something about JIT code at that address; it isn't
known, nor whether a console does the same. `-JitAvoid84` (the runtime's `link_check.sh` `JIT_AVOID_84=1`) pads the
image's `.bss` so the pool starts past it: 2.9 MB more memory for the media profile. `link_check.sh` says so when a
pool holds that address.

## How it plays

`native\adk_media.c` runs three threads of its own for a player beside FFmpeg's decoding threads:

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
and checks that the C library's heap is back where it was (`MediaPlayer.NativeHeapKB`).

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

FFmpeg is licensed under the LGPL 2.1 or later, and is linked into the app's `default.xex` statically, so an app
that's handed out carries the LGPL's obligations (FFmpeg-xenon's `xsdk/README.md`, "Licence", has them in full).
A profile made with `-Media` puts two files in every package built with it:

- `COPYING.LGPLv2.1`, the licence's text;
- `FFMPEG-NOTICE.txt`, which says the app uses FFmpeg under the LGPL and where FFmpeg's source is, at the commit the
  libraries were built from.

What the kit doesn't make yet is the rest the LGPL asks of a statically linked app: the app's own object files and
the link command, so that a user can link it again with an FFmpeg of their own. Until it does, whoever hands out an
app with media has to provide them (the host's objects come from the runtime's `link_check.sh`, the app's assemblies
are in its package).
