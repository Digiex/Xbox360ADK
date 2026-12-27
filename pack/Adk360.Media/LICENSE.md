# Licenses of Adk360.Media

`media\adkmedia.dll` is the Xbox 360 Homebrew App Development Kit's media player (`native\media` in
[Xbox360ADK](https://github.com/Digiex/Xbox360ADK)) with [FFmpeg](https://ffmpeg.org)'s libraries, as built by
[FFmpeg-xenon](https://github.com/Digiex/FFmpeg-xenon), linked into it.

- FFmpeg is licensed under the GNU Lesser General Public License, version 2.1 or later: `media\COPYING.LGPLv2.1`.
  `media\FFMPEG-NOTICE.txt` names the sources as built and how a user can build a `adkmedia.dll` of their own to
  replace this one. An app with `Adk360Media` gets both files beside its `default.xex`, and must keep them there when
  it's handed out (the kit's docs/media.md, "Licence").
- The kit's own code in it is licensed under the PolyForm Noncommercial License 1.0.0, with its Additional Condition
  and its App Permission, which lets it go out in an app under the app's own license: `licenses\Xbox360ADK.md`.

Required Notice: Copyright 2026 Digiex (https://github.com/Digiex/Xbox360ADK)
