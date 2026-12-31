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

A `VideoView` without a `Width` and `Height` of its own asks for the video's size once its `Player` is set: no larger
than the video down a `StackPanel` or in an `Auto` row, scaled to fit when its room is limited both ways. Without a
player, or for sound alone, it asks for nothing. Stretched or given a size, it draws the video at the shape it's meant
to have inside, on black, with its subtitles over it ("The picture's shape" and "Audio and subtitle tracks" below).

Status: VideoApp's 18 checks pass on the devkit (2026-12-08, the GPU conversion included) and in xenia-edge, with
the DLL over FFmpeg-xenon e157248 (HEVC's faster motion compensation): the clip opens in 329 ms on the devkit, plays
with its sound and no frame dropped, pauses, seeks, ends and plays again, and closing a player gives the DLL's heap
back. On an RGH console it hasn't run yet. The Windows Media set and the other formats below (since 17dc4b7) have
played only in Xenia (FFmpeg-xenon's decode checks, and WMV and WMA playing in Silverdash360), but for WMV 8 at 480p,
WMV 9 and VC-1, whose decode checks pass on the devkit (2026-12-16), as HEVC's do; VC-1 with WMA 2 plays there too. The picture's shape, the tracks and subtitles, `MediaOptions`, the check for protected media and
`ScreenSaver` (2026-12-16) have been tried on a PC ("Trying it on a PC" below), a text subtitle file in xenia too (VideoApp, 2026-12-28), and none of it on a console yet.

## What plays

FFmpeg-xenon's build: H.264, HEVC, MPEG-4 Part 2, MPEG-1/2, VP8, VP9, WMV 7/8/9 and VC-1, Flash video (Sorenson),
Motion JPEG and Theora video; AAC, MP3, MP2, AC-3, E-AC-3, DTS, Vorbis, Opus, FLAC, WMA (1/2, Pro, Lossless), ALAC,
ADPCM and PCM sound; SubRip, ASS/SSA, MP4 timed text, WebVTT, Blu-ray (PGS), DVD (VobSub) and DVB subtitles; in MP4/MOV, Matroska/WebM, AVI, ASF (.wmv, .wma), xWMA, FLV, MPEG-TS/PS, MP3, Ogg, WAV, AIFF, CAF
and HLS playlists (no RealMedia), from a file (any drive:
`Assets/clip.mp4` in the app's folder, `usb:/Videos/a.mkv`, `hdd:/...`) or over `http://` (`https://` through callback I/O, below). Its
decoders decode bit-exactly as FFmpeg does on a PC, in Xenia (FFmpeg-xenon's `xsdk/README.md` has the checks and their
speeds).

**On the console** (2026-12-18; FFmpeg-xenon's `xsdk/README.md`, "Every decoder on the devkit", has the table): at
1080p with six threads, H.264 decodes 29.8 frames a second (interlaced 24.3), VP9 35.4 (10-bit 25.9), VP8 47.7,
VC-1 48.9, WMV 9 50.4, MPEG-2 76.9, MPEG-1 60.6, Theora 67.8, so these keep up with a film's 24 or 25. Below it at
1080p: 8-bit HEVC 20.6 (25.7 with the loop filter skipped, which the player does when it falls behind, below),
HEVC Main 10 15.8 (20.1 without the loop filter), interlaced VC-1 12-16, WMV 8 21 and Motion JPEG 17.4 (no
threading). MPEG-4 Part 2 from Xvid or DivX often packs a B-frame into the packet of the P-frame before it, which
keeps the decoder to one frame at a time (24.5); the player gives each frame its own packet again (FFmpeg's
`mpeg4_unpack_bframes`, run on the video thread), and it does 28.8: such a 1080p clip played at 24 frames a second
in VideoApp, 94 of 94 shown, none late. At 720p
every codec measured does 28 (HEVC Main 10) or more. Sound decodes 5 times real time or more on one thread.

Those are the speeds of that day's build and clips. The build of 2026-12-30 against the one before it, on other clips
(FFmpeg-xenon's `xsdk/README.md`, "Bitstreams and inverse DCTs"), at 1080p with six threads: HEVC 31 to 33 frames a second,
H.264 36 to 37 and a film's 32 to 33, VC-1 53 to 55, MPEG-2 82 to 91, MPEG-4 Part 2 82 to 99, VP9 the same 49; WMV 8, which has
no threading, 27 to 45. HEVC Main 10, VP8 and interlaced video weren't measured again.

A cover picture in a sound file (MP3, M4A, FLAC) isn't a video track: `Width` is 0 and the file plays as sound.

Over `http://`, the player asks for a 128 KB receive buffer on its connection (FFmpeg's `recv_buffer_size`): the TCP
window, which bounds a download per round trip. From a server 15 ms away a socket read 1.15 MB/s with XAM's 16 KB, 4.2
with 63 KB and 10.4 with 255 KB, the most the console gives a socket (dotnet-runtime-xenon's `src/mono/xsdk/CONSOLE.md`,
"Sockets"). It isn't 255 KB because of how XAM keeps what arrives: see "Network memory" below. FFmpeg's HLS demuxer
doesn't pass the option on to its segments, which get the title's own buffer. A URL on the console itself
(`127.0.0.1`, `localhost`) is left at the title's buffer. The DLL starts XAM's network with the host's settings too,
128 stream sockets, 32 datagram and 63 KB receive buffers, as it has its own xsdk and either of the two may start it
first.

## Setting it up

The app's runtime profile is the usual one (`runtime\xenon`); what plays media is the DLL. A release has it, built,
in `runtime\media`, so only step 3 is needed there. From source:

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
- **Its base** is 0x88000000, and the image (10.2 MB of file, 12.9 MB loaded, with FFmpeg's tables) ends at
  0x88CF0000 (0x88CC0000 before the subtitle decoders and zlib). The console's loader doesn't relocate a XEX: it maps one at its base or answers
  `STATUS_CONFLICTING_ADDRESSES` (0xC0000018), so the base has to be free in every app. At 0x8F000000, where xsdk's
  small `dll_target` loads, the devkit refused it: while an ADK app runs, 64 KB pages are mapped at 0x8C000000,
  0x8E000000 to 0x8E060000 and 0x8F040000 (XBDM's `walkmem`; none of them the app's own, and a Silverlight app's
  process has 0x8A, 0x8C and 0x8E taken too), and 0x8F040000 falls inside the DLL. From the end of
  the host's image (0x84350000 for VideoApp's) to 0x8C000000 nothing is mapped; 0x88000000 leaves the host's image
  room to grow to 96 MB. Which bases an RGH console's system takes is still to check.
- **It moves when its range is taken.** The link keeps its relocations (`-Wl,-q`, which leaves the DLL as it was), and
  `tools\xex-relocs.py` writes the 33,657 a move of whole 64 KB pages changes (addresses into the image, and their
  high halves) to `adkmedia.relocs`, 82 KB, which ships beside the DLL. When an app's package is made, and again after
  `adk360 aot` puts its host in, adk360 checks every native DLL beside `default.xex` (each `*.dll` that is a XEX)
  against the host's image, the system's pages above and each other (`msbuild\Adk360.Build\NativeDlls.cs`). A DLL
  whose range is taken and that has its `.relocs` moves to the highest free range below 0x8C000000, the AOT images
  going around it; one without stops the build, naming both ranges. The move (`XexRebase.cs`) changes those words and
  what elf2xex writes with the base in it (the entry point, the image base in the headers and the PE headers, the
  export table and its address, the import records' addresses) and works out the digests again: a move of the DLL
  from 0x88000000 to 0x84020000 and to 0x89350000, and back, gave the same file, byte for byte, as a link at that
  base. `adk360 rebase <dll> <relocs> <base> <out>` moves one by hand. A library of your own can ship the same way:
  [Native libraries](native-libraries.md). On the devkit (2026-12-10) VideoApp's 18 checks
  passed both with the DLL at 0x88000000 and moved to 0x8B340000 by an AOT host with an 80 MB JIT pool, whose image
  reached 0x884B0000.
- **It stays loaded** until the app ends, as the runtime keeps every DLL a P/Invoke loads. xsdk's DLL notes say to
  unload a DLL before the title exits: one run on a console that exited with a DLL still loaded ended in System Error
  E71, cause unknown. The kit closes a player still open as the app ends (`XboxApp.Run`), so the DLL's threads have
  ended, but doesn't unload the DLL; that's for the runtime to do, once a console can show whether it helps.

## How it plays

`adk_media.c` runs four threads of its own for a player beside FFmpeg's decoding threads:

- **The demuxer** reads packets ahead into a queue for each stream (up to 8 MB of video and 1 MB of sound), and seeks.
  The audio tracks not playing have a queue each too, so that a change of track has its sound at hand.
- **The audio thread** decodes, converts with libswresample to the console's audio frames (256 samples of 6 channels
  at 48 kHz, planar float; stereo goes to the front pair) and queues them through xsdk (`xsdk/audio.h`). The frames
  the console has taken say which samples are playing, and that sets the clock.
- **The video thread** decodes ahead of the clock into a queue of frames, waiting only while it's full: as many as
  48 MB holds, from 4 to 16 (16 at 1080p, two thirds of a second; 7 at 1080p and 10 bits), and no more than it has
  once the title has less than 40 MB free. A run of frames slower to
  decode than their rate, as a scene with a high bit rate is, comes out of that queue instead of late.
- **The present thread** waits for each queued frame's time on the clock and hands it out: as its Y, U and V planes
  for the GPU to convert (`MediaPlayer.Output` `Planes`, what `VideoView` asks for when the app draws on the GPU), or
  converted to BGRA with libswscale (`Bgra`, the default). A frame more than 40 ms late is dropped before either.

Subtitles have no thread: the demuxer decodes them as it reads them, into a list with their times, and
`adk_media_subtitle` looks up the clock's time in it.

The clock runs from the time it was last set at by the wall clock: the sound sets it as each frame plays, so the
pictures follow the sound, and it goes on by itself where there's no sound, or none left. Seeking goes to the key
frame at or before the time and drops what decodes before it.

**Threads.** The app's UI thread is on hardware thread 0 and its render on 2 (`XboxApp`). The demuxer, the audio and
the present thread go on 1; the video thread on 3; FFmpeg's decoding threads (6 of them, frame and slice threading) on
0 to 5, one each (`av_xsdk_set_hardware_threads`, which FFmpeg-xenon adds). While a video plays the UI does little, and
the render and the demuxer, sharing theirs with a decoding thread, little more. On the devkit, HEVC decoded 1.6 times
as fast on 1-5 as on 3-5 (FFmpeg-xenon's `xsdk/HEVC.md`), and 1080p H.264 (High profile, about 15 Mbit/s) at 25 frames
a second on 1-5 and 29 on all six.

**Keeping up.** A frame more than 40 ms late is dropped when a newer one is decoded already; with none newer it's
shown anyway, being newer than the one on the screen. Every late frame counts two and every frame on time takes one
away, so the count grows while more than a third come late. At 6 the decoder skips the loop filter (deblocking, and
SAO in HEVC). At 24 more it skips every other frame nothing refers to as well, so that the frames
shown miss one in three or four, evenly, not every other one: of H.264 and HEVC it knows those frames from their slices'
NAL headers, of other codecs it asks the decoder to skip them on every other packet. If 2 s of that don't bring the
frames 0.2 s nearer, it skips all of them, which halves the frame rate. Either only to catch up: until frames come on
time again, for as long as each 2 s brings them 0.2 s nearer. In HEVC the reference frames
left each wait for the one before, so frame threading has little to run at once and that may not catch up at all;
after a catch-up that didn't, the next waits 10 s, then twice as long each time, up to 60 s. Frames more than 0.75 s
late make the video thread jump to a key frame among the packets queued, up to 0.5 s past the clock and 0.5 s or more
past the next packet, dropping the rest and flushing the decoder: the picture holds a moment and then runs with the
sound again; with no key frame queued it asks again a second later. The loop filter comes back once the decoder has
kept the queue at least half full for 3 s; that wait doubles, up to 30 s, each time it has to be skipped again within
10 s. The present thread sets the level and the video thread gives it to the decoder before its next packet; the log
says each change, with the frames queued ahead, and each jump. `MediaPlayer.Details()` has the level (`skip`), the
frames ahead (`frames_ahead`), the jumps (`resyncs`) and the drops for want of a free buffer (`dropped_no_buffer`;
none so far: every drop has been a late frame).

On the devkit, a 1080p H.264 episode (High, about 15 Mbit/s, E-AC-3 5.1) over DLNA in Silverdash showed 11-24 frames
a second with 0-10 dropped (2026-12-08). With the queue, six decoding threads and these rules (2026-12-09): its
heaviest stretch, the first 80 s, 22.8 frames a second shown and 0.6 dropped; 50 s from 25 minutes in, after a seek,
22.9 and 0.2; after a pause, 24.0 and none. Shown counts late frames shown for want of a newer one (before, these
were dropped); in samples every 2 s the picture was at most 0.8 s behind the clock at the opening, 0.5 s after the
seek. In VideoApp: an 8-bit HEVC cut (1080p, 25 fps, AAC) showed 814 of 818 frames decoded, 4 late; a Main 10 cut
(1920x800, AC-3) 717 of 758; a heavier Main 10 cut (1920x802, about 4.5 Mbit/s, E-AC-3) about 16 frames a second,
the decoder at about 19 with the loop filter skipped where it needs 24, the picture kept within 2.5 s of the sound by
two jumps in 36 s (before: 24 frames shown in 36 s, the rest late).

The build of 2026-12-30 against the one before it, in VideoApp from a file, one run each: a 1080p HEVC film (8-bit, about
3 Mbit/s, AC-3, 36 s) showed all 850 frames, none late, with the loop filter skipped for 4.5 s; before, 4 were late
and it was skipped for 15.5 s. A 1080p H.264 film (about 10 Mbit/s, 28 s) still doesn't keep up: 632 of 672 frames shown and
40 late, the loop filter skipped from the third second on; before, 621 and 46.

**Frames on the screen.** When the app draws on the GPU (`XboxApp.Gpu`), `VideoView` sets the player's output to
planes and copies each new frame, once an app frame (`XboxApp.Frame`), into three one-channel Skia images (Y, and U
and V at half size: 1.5 bytes a pixel, 3.1 MB at 1080p). A custom draw operation draws them through a shader of
Skia's (SkSL, `SKRuntimeEffect`): it samples the three, bilinear, and applies the frame's matrix (BT.709, or BT.601;
the file's, or by its height when it doesn't say) and range, so the conversion to RGB costs the CPU nothing. A frame
the decoder gives in another format is converted to 8-bit 4:2:0 on the present thread first: 10-bit 4:2:0 on the
vector unit, anything else with libswscale. Without a
GPU, or with an `adkmedia.dll` older than planes, the video thread converts to BGRA on the CPU (libswscale: in Xenia
5-6 ms a 480p frame, 11-12 at 720p and 21-28 at 1080p) and `VideoView` copies that, 4 bytes a pixel, into a
`WriteableBitmap`. The first frame after opening or a seek keeps its planes beside its BGRA, so a view that switches to
planes right after opening shows it while paused. VideoApp checks the red corner of its clip both in the planes and
on the screen, read back from the GPU (`XsdkGpu.CaptureNext`). In Xenia that readback found the corner black once in three runs (2026-12-08), the next run
passing; on the devkit it has passed each time.

**Decoding on the GPU.** H.264, progressive, 8-bit and 4:2:0, is decoded on the GPU when the app draws on it: FFmpeg's
five threads read the bitstream, a sixth thread (hardware thread 5) makes the GPU's lists, and vertex shaders that write
memory make the samples (FFmpeg-xenon's `xsdk/gpu`, its `xsdk/README.md`; parts are from GOffrier-DEV's FFmpeg fork, used
with permission). The host has the console's one GPU ring open, not `adkmedia.dll`, so the host hands the DLL a table of
xsdk's functions (`native/media/adk_gpu.h`; `adk_native_gpu` in `native/xenon_display.c`, `adk_media_set_gpu`), and the DLL
holds vulkan4xenon's queue lock around each run of commands it writes: the app's drawing goes in between pictures.
`VideoView` copies nothing then: `MediaPlayer.TakeGpuFrame` holds the frame, `XsdkGpu.WrapPlane` makes each plane an image
over the decoder's memory (`VK_EXT_external_memory_host`), and the same shader samples them, past the frame's borders. The
frame is let go when its draw operation is, after the submit that sampled it, and the next picture written there comes later
in the ring. Up to 8 frames are decoded ahead.

On the devkit (2026-12-31) VideoApp's 21 checks pass that way, and it played 40 seconds of a 1080p film, 24 frames a second at about
10 Mbit/s, with all 961 frames shown, none late and nothing skipped, the app drawing 54 times a second and 87 to 95 MB of memory left
while it played. A cut of about 25 Mbit/s showed 958
of its 960 frames, 2 late; it fell behind twice and left out the loop filter for 4 and 7 seconds to catch up.

A stream the GPU doesn't decode (interlaced, 10-bit, 4:2:2, lossless) goes to the CPU's decoder, from the start or, when it only
shows later, from the key frame before the clock; so does one with 24 damaged frames in a row, or one there isn't the memory
for. The log says so, and `MediaPlayer.Details()` has `decoder` (`gpu` or `cpu`) and `free_bytes`. `MediaOptions.GpuDecoding =
false` keeps a video on the CPU: for an app that reads the frames itself (`CopyFrame`, `CopyPlanes`), as the CPU reads the
GPU's memory slowly.

**Planes a whole number of words wide.** Each plane's image is made a few texels wider than the video, up to a multiple
of 4, from the bytes past the width in the frame's own rows (FFmpeg pads them); the shader never samples past the
video's last texels. vulkan4xenon uploads a texture through xsdk, which tiles rows of whole words a run at a time and
any other row a texel at a time. With the 854x480 clip's planes as they were (rows of 854 and 427 bytes), Skia's flush
took 224 ms a frame on the devkit and the screen showed 7 frames in 2 s of play; padded, 53 ms and 39 frames, where the
BGRA path showed 31 (2026-12-08, all 18 checks passing).

**VC-1.** A 1080p VC-1 film (Advanced profile, about 10 Mbit/s, WMA 2, .wmv) decoded at 10 frames a second on the
devkit, and in Silverdash showed 9-10 with the picture jumping to keep up. With FFmpeg-xenon's frame threading for VC-1
and its VMX128 functions (its `xsdk/README.md`, "VC-1"; 2026-12-16) the decoder alone does 51, and VideoApp played its
first 19 seconds at the film's 24: 461 frames decoded, 461 shown, none late, nothing skipped, from a file and through
callback I/O alike. Interlaced VC-1 with frame threads decodes the same frames as on one thread (checked on the PC),
but slowly: 12-16 frames a second at 1080p, as a picture of two fields gains nothing from frame threading.

**Uploads from cached memory.** Most of what was left was the copies reading Skia's staging buffers: its memory
allocator (skia-xenon's `XenosMemoryAllocator` in `GrVkGpu.cpp`) put them in vulkan4xenon's write-combined memory,
which the CPU reads at about 21 MB/s, and vulkan4xenon draws an upload on the GPU only for an 8888 image with rows of
a multiple of 64 texels; every other upload its CPU copies. vulkan4xenon's profile had those copies at 24 ms a present,
all of it from write-combined memory. skia-xenon e3b2d14 stages the uploads the CPU copies in cached memory and keeps
the ones the GPU draws where they were (its `xsdk/README.md`, "Uploads"). On the devkit, with the same host either way
(`env:SKIA_XENOS_STAGING=wc` in `app.txt` gives the old staging): Skia's flush while VideoApp plays went from 42.8 and
41.6 ms a frame to 4.2 and 3.5 ms, and the frames presented in its 2 s of play from 41-42 to 117-118, all 18 checks
passing; the BGRA path's flush from 59 to 3.6 ms. VideoApp logs the flush's mean and longest while it plays. A
runtime profile has it once it's made from a Skia built at that commit (`tools\New-RuntimeProfile.ps1`); on the
devkit, the profile remade so (2026-12-09, the no-lha GCC) gave a 3.4 ms flush and 18 of 18 checks.

**Subtitles.** `VideoView` asks the player once a frame whether the subtitle has changed, which compares a number. Only
when it has, or the view's size, its margin or font, does it make a bitmap of it: the text in white over eight copies in
black, each moved outwards by 7% of its size, or the picture as it is. Each frame then draws that one bitmap, no wider
than the text, over the video.

**Memory.** A player holds up to three frames for the screen: the decoder's own, referenced, for planes, or BGRA at
the video's size (1.6 MB each at 480p, 8 MB at 1080p, allocated only once BGRA is asked for); the queue of frames
decoded ahead (up to 48 MB, the decoder's own frames, referenced); the packet
queues, with up to 4 MB for the audio tracks not playing and 4 MB for the subtitles, and FFmpeg's decoder with its reference frames for each decoding thread (FFmpeg-xenon's README has the peaks:
H.264 at 1080p with 6 threads, 54 MB). Closing the player frees all of it: VideoApp opens and closes it five times
and checks that the DLL's heap is back where it was (`MediaPlayer.NativeHeapKB`; in Xenia 15.9 MB with the 480p clip open, 0 KB after each close).

## The picture's shape

Video's pixels needn't be square: a widescreen DVD has 720x576 of them, meant to be seen 16:9. `MediaPlayer.AspectRatio`
is the shape the picture is meant to have, its width over its height, from the container or else the codec, and
`VideoView` draws the video so. It can change while playing, as in a broadcast recorded from one programme into the
next; the view follows, and asks for its new size if it has none of its own. `Width` and `Height` stay the pixels.

**A 4:3 television.** The console shows an app's 16:9 frame on a 4:3 screen between black bars above and below. A 4:3
video is then between bars on all four sides, on 56% of the screen. `VideoView` can't fill the screen with it: the app
draws a 1280x720 frame, and the bars are outside it, made by the console's scaler, whose window xsdk plans as it opens
the display. Showing a 4:3 video across the whole screen means changing that window while the app runs, with everything
else the app draws then stretched too unless it's laid out anew. xsdk has no call for it yet.

## Audio and subtitle tracks

```csharp
var player = await MediaPlayer.OpenAsync("usb:/Videos/a.mkv", new MediaOptions
{
    PreferredLanguages = ["fi", "en"],                    // the app's language first
    SubtitleFiles = ["usb:/Videos/a.fi.srt"],
}, cancellation);
foreach (MediaTrack track in player.SubtitleTracks)
    Console.WriteLine($"{track.Language} {track.Title} {track.Codec} forced: {track.IsForced}");
player.SubtitleTrack = 0;                                 // -1 for none
player.AudioTrack = 1;
```

`AudioTracks` and `SubtitleTracks` list what there is, the media's own tracks in the file's order and after them the
options' subtitle files. `AudioTrack` and `SubtitleTrack` are indexes into them, and can be set at any time.

- **Audio.** It starts with the first of `PreferredLanguages` there is a track for, else the one the file marks. "fi",
  "fin" and "fi-FI" are the same language. A track set while playing goes on from where the sound was, the picture not
  stopping: the player keeps the other tracks' packets too. Past 4 MB of those, which takes a file with many large
  tracks, and in an HLS stream with separate audio playlists, it reads again from the key frame before: the picture
  hesitates. A live HLS stream that can't seek changes once what's queued has played.
- **Subtitles** are off at the start, except a forced track in the audio's language when `PreferredLanguages` are
  given. Text keeps its line breaks and italics; ASS's positions, colours and other tags are dropped. A text file that
  isn't UTF-8 or UTF-16 is read as Windows-1252. A subtitle file's language comes from its name ("film.fi.srt", "film.forced.en.srt"), its title is the
  name. A VobSub .idx finds the .sub beside it. At most 32 tracks of each kind are listed.
- **A subtitle file and seeking (1.3.1 and before; fixed after):** when a subtitle file's first line starts later than 0:00, a seek to less
  than 30 seconds after that line doesn't take the file back, so the lines already read don't show again. Turning the track off
  and on doesn't help. Tracks inside the video aren't affected. In those versions, a file whose first line starts at
  `00:00:00,000` works, as VideoApp's does. (The fix was tried on a PC and in xenia on 2026-12-28, with a file starting at 0.2 s.)
- **On the screen** `VideoView` draws text at the bottom in the middle, white with a black outline, 37 high on a whole
  screen (`SubtitleFontSize` for another), in the font it inherits (`TextElement.FontFamily`), 5% of the view clear of
  its edges. Characters the app's fonts haven't got don't show. Pictures go where the disc or broadcast has them. Set
  `SubtitleBottomMargin` to the height of the controls while they're shown, and both kinds stay above them.
- **An app that draws its own** takes `MediaPlayer.Subtitle` (the text, its italics, or a picture's place, whose pixels
  `CopySubtitle` gives), or `SubtitleText`. They change with the frame (`XboxApp.Frame`).

In an HLS stream, WebVTT's times are taken to count from the stream's start; its `X-TIMESTAMP-MAP` isn't read.

## Waiting for a server

`OpenAsync(url, options, cancellation)` opens on a thread of its own. Cancelled, the task ends at once and another open
can start, even while the first still waits on its server. `MediaOptions.Timeout`, 15 seconds by default, is how long
the player waits for a server that sends nothing before it connects again; an open is given up at the latest after four
times that, and a player that's playing after three, with `Failed`. A connection that drops is made again from where it
was. `Dispose` doesn't wait for a server: what is still waiting is freed on a thread of its own a moment later.
`UserAgent` is sent with each http request. With callback I/O the options mean the same, the timeout being how long a
fetch may take to begin and to bring its next bytes; `Open(url, fetch)` without options leaves that to the fetch.

## Protected media

Encrypted media (Windows Media DRM in .wmv and .wma, common encryption and FairPlay in .mp4 and .m4v) can't be played.
Opening it throws a `MediaException` whose `IsProtected` is true, so the app can say that rather than "can't play". An
HLS stream encrypted by other than AES-128 isn't recognised as such: it fails as media that can't be played.

## Screen dimming

The console dims the screen after a few minutes without a button pressed, and can turn itself off after some hours. A
video needs neither:

```csharp
player.StateChanged += state => ScreenSaver.Suppressed = state == MediaState.Playing;
```

Set it false when the player is paused or closed, as the dimming protects the television from a still picture. It also
starts the time to the next dimming afresh then. The app's end sets it false by itself. It calls xam.xex by ordinal:
416 with (0, 0) and (0, 1) to hold the dimming off and let it back, and 417 to start the time afresh. 417 comes before
letting it back, or the screen would dim at once after a film.

## Network memory

XAM keeps what a title's sockets have received and not yet read in one pool for all of them, about 270 KB, loopback
connections included, and drops a segment that finds no room; the acknowledgements a socket sends come from the same
pool (xsdk's `docs/HARDWARE.md`, "XAM's network memory"). A socket's receive buffer is how much the sender may have in
flight to it, so a socket that isn't read fills the pool up to its buffer. On the devkit, with downloads at once from
a server on the LAN, each reader pausing 20 ms after each read as a slow disk would, for up to a minute (Silverdash's
`net.download`, 2026-12-12):

| Downloads | Receive buffer each | Result |
|---|---|---|
| 8 | 63 KB, the title's | all kept their readers' pace to the end of the minute; none stalled |
| 4 | 128 KB | all finished; with 60 ms pauses two of four starved, 0.04 MB/s against 1 MB/s |
| 8 | 128 KB | all reset within 20 s, 1.4 MB read each |
| 4 | 255 KB | all reset within 19 s, 0.3 MB read each |
| 4 | one 128 or 255 KB, three 63 KB | none stalled or reset; all kept their readers' pace, the 255 KB one waiting up to 0.9 s for a read |
| 4 | 255 KB, read without pauses | all finished, 11.3 MB/s together |

So keep the title's 63 KB on every socket but one: one socket with a larger buffer, read steadily, goes faster from a
far server (a window per round trip), but several stall each other as soon as their readers fall behind. From the LAN
63 KB is enough: since the runtime's event port wakes on a re-armed socket (2026-12-12), one HttpClient download reads
7 to 11 MB/s with it, a blocking `Socket` 11.3, the link. That was also why a server on loopback stalled: an app
that relayed a stream to the player held the upstream data it hadn't passed on yet, and the player's segments on
loopback found no room. Serve the player through callback I/O instead (below).

## Callback I/O

`MediaPlayer.Open(url, fetch)` opens media whose bytes the app fetches itself: url, and every playlist, segment and
key an HLS stream names, go to `fetch`, a `MediaFetch` each time the player opens one of them or seeks in it. The
fetch runs on a thread of its own, may block, and writes the bytes from `Offset` on:

```csharp
var player = MediaPlayer.Open(url, request =>
{
    using var response = http.Send(RangeRequest(request.Url, request.Offset, request.End),
                                   HttpCompletionOption.ResponseHeadersRead, request.Cancelled);
    request.Start(TotalSize(response));            // -1 if not known: then the player can't seek in it
    using var body = response.Content.ReadAsStream(request.Cancelled);
    var block = new byte[65536];
    int read;
    while ((read = body.Read(block)) > 0)
        request.Write(block.AsSpan(0, read));       // waits while the player's buffer is full
});
```

The player opens no socket, so nothing goes over loopback. It holds at most 256 KB of a stream it hasn't read, and
`Write` waits for room, so the app reads its source only as fast as the player plays, and the upstream connection
alone holds data in XAM's pool. `Write` throws `OperationCanceledException` once the player no longer wants the bytes
(it seeks elsewhere, or closes); `Cancelled` is cancelled then too. Returning ends the stream; throwing fails it,
`FileNotFoundException` as a missing file, and so does an `OperationCanceledException` of the app's own, such as an
HTTP timeout. A seek within what has come skips ahead; another seek asks for a new fetch from there. A
fetch that fails or ends early in a stream of known size is asked for again from where the player is, up to three
times in a row: a server may drop a connection the player, paused, hasn't read from. AES-128 HLS segments (`crypto+`
URLs) are decrypted by the player, so the fetch serves them as they are. Silverdash serves the streams it relays for its
plugins (https, HLS, request headers) to the player this way (its `LocalMediaServer.Fetch`).

## The API

| Member | Does |
|---|---|
| `MediaPlayer.Open(path)`, `OpenAsync(path)` | opens a file or an `http://` URL, paused at its start; `MediaException` if it can't, or while another player is open |
| `OpenAsync(path, options, cancellation)` | the same with `MediaOptions` (`UserAgent`, `Timeout`, `PreferredLanguages`, `SubtitleFiles`), and can be cancelled |
| `MediaPlayer.Open(url, fetch)`, `OpenAsync(url, fetch, options, cancellation)` | the same, with every byte fetched by the app (callback I/O, above) |
| `MediaException.Error`, `IsProtected` | FFmpeg's error, and whether it's that the media is protected |
| `Width`, `Height`, `FrameRate`, `AudioChannels`, `AudioRate`, `Duration`, `Codecs` | the streams (0 for a stream it hasn't) |
| `AspectRatio` | the picture's shape as it's meant to be seen, width over height; can change while playing |
| `AudioTracks`, `SubtitleTracks` | lists of `MediaTrack` (`Index`, `Language`, `Title`, `Codec`, `IsDefault`, `IsForced`) |
| `AudioTrack`, `SubtitleTrack` | the one playing and the one showing (-1 for none), changed by setting them |
| `SubtitleText`, `Subtitle`, `CopySubtitle(subtitle, pixels, stride)` | the subtitle showing now |
| `Play()`, `Pause()`, `Seek(time)`, `Position`, `Volume` (0-1) | the usual |
| `State` (`Paused`, `Playing`, `Ended`, `Failed`); `StateChanged`, `Ended`, `Failed` | read and raised on the UI thread, once a frame |
| `Output` (`Bgra`, `Planes`) | what the player makes of each frame: BGRA on the CPU (the default), or the planes for the GPU |
| `TakeGpuFrame(lastNumber, out frame)` | the newest frame when the GPU decoded it, to draw from where it is (`GpuVideoFrame`; `XsdkGpu.WrapPlane` makes an image of each plane); `VideoView` uses it |
| `CopyFrame(lastNumber, copy)`, `CopyPlanes(lastNumber, copy)` | the newest frame, BGRA or planes (`VideoPlanes`: the three planes, their rows, the matrix and range), for a view of the app's own; `VideoView` uses them |
| `GetSpectrum(bands)`, `GetSamples(samples)`, `Level` | what's heard now, for bars that move with music (below) |
| `Stats` | frames decoded, shown and dropped, the audio's frames queued, played and silent, the packets queued |
| `Dispose()` | stops and frees the player |
| `VideoView.SubtitleBottomMargin`, `SubtitleFontSize` | the room kept free of subtitles at the view's bottom, and their text's size |
| `ScreenSaver.Suppressed` | whether the console's screen dimming is held off |

With an `adkmedia.dll` older than `MediaOptions` media still opens, without them: no tracks are listed and pixels are
taken as square.

### Bars that move with music

`GetSpectrum` fills as many bands as it's given, from 40 Hz to 16 kHz, with how loud each is now, 0 to 1. It's of what the
speakers play at that moment, not of what's queued for them, and `Volume` doesn't change it. Bars look better falling slowly
than following each value down:

```csharp
readonly float[] bands = new float[32];
readonly double[] heights = new double[32];

void EachFrame(double seconds)
{
    player.GetSpectrum(bands);   // zeros while paused
    for (int i = 0; i < bands.Length; i++)
        bars[i].Height = 200 * (heights[i] = Math.Max(bands[i], heights[i] - 1.5 * seconds));
}
```

`Level` is the loudness of the whole, and `GetSamples` the samples themselves, mixed into one channel at 48 kHz, for a wave.
All of them need the `adkmedia.dll` of this version of the kit or a later one: with an older one they give nothing. In xenia a
spectrum of 32 bands takes 0.1 ms (2026-12-27); it hasn't been timed on a console.

## Sounds

`Sound` plays short sounds for a UI, a click or a swish, over whatever else plays, a player's sound included:

```csharp
Sound click = Sound.FromWav(File.ReadAllBytes("Assets/click.wav"));   // starts loading adkmedia.dll
click.Play();                                                        // returns at once
```

`FromWav` takes 16-bit PCM in one or two channels, at any rate (one not 48 kHz is resampled as it's read). Up to 8
play at once. They're played by `adkmedia.dll` (`adk_media_sound`, ordinal 19, and `adk_media_sound_volume`, 20), as
the title has one audio client and the DLL is it: while a player has the audio its audio thread mixes them in, and
otherwise a thread of their own opens the audio for them and closes it 128 ms after the last. A player opening stops
that thread and plays the rest of them. A player paused, or played to its end but not closed, holds the audio and
queues nothing, so a sound made meanwhile waits till it plays again or closes. The first `FromWav` starts loading the
DLL on a thread of its own, so make the sounds as the app starts, not just before they play: a sound played before
the DLL is loaded is dropped. `Sound.Preload()` starts loading it earlier still, before any sound is made. Making a
sound loads the DLL, and its 64 MB heap, even if the sound never plays. Where the DLL is missing or older than the sounds,
`Sound.Available` turns false and nothing plays.
`Sound.Volume` (0 to 1) is theirs apart from a player's.

Not checked yet beyond the DLL loading for them in Xenia: whether they're heard, in Xenia or on a console, is still to see.

## Trying it on a PC

`native\media\test` builds `adk_media.c` for Linux with a pretend console under it (its audio takes frames at the
real pace, and keeps what it's given), and plays files it makes up, from disk, from servers that stall, drop or
answer nothing, and through callback I/O:

```sh
~/build/ffmpeg-xenon/xsdk/tests/build_host.sh        # the same FFmpeg for the PC, as it is now: an old build lacks the subtitles
cd native/media/test && make FFMPEG_HOST=~/build/ffmpeg-host BUILD=~/build/mediatest
python3 run.py ~/build/mediatest/mediatest ffmpeg ~/build/mediatest/files        # a minute or more; names after it run only those
```

It's built with the address and undefined-behaviour sanitizers, and its `ffmpeg` needs the usual encoders. What it
doesn't reach is the console's own side: big-endian and vector code, XAM's audio, the display and the speed.

On 2026-12-16 all of it passed: the shape, also changing midway; tracks, languages and changing them while playing, with
no frame dropped and no gap in the sound; every subtitle format above but VobSub's .idx files; protected MP4 and WMV;
timeouts, cancelling and reconnecting; HLS with audio and subtitle playlists. So did
`native\media\test\windows`, which runs the kit's own `MediaPlayer` and `VideoView` on Windows with Avalonia's headless
platform, over the same code built for it (`build.sh` in WSL, with mingw-w64, then `dotnet run -c Release -- FILES SHOTS`
with the files `run.py` made), and saves pictures of the view to look at.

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

zlib, which FFmpeg unpacks some Matroska subtitles with, is linked in too. Its own licence asks for nothing in a build's
papers.

Whoever hands out an app with media still has to offer that source as the LGPL says (a link to the commits is the
usual way while they're public).
