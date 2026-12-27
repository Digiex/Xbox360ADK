# Licenses of Adk360.Runtime.Xenon

This package is software from several projects, each under its own license; the full texts are in `licenses\`. An
app's package (`bin\<Configuration>\xbox`) is made from these files, so an app that's handed out takes the texts with
it (THIRD-PARTY-NOTICES.md says which file is from what).

| Software | Files in `profile\` | License | Text in `licenses\` |
|---|---|---|---|
| .NET 10 runtime and libraries, as built by [dotnet-runtime-xenon](https://github.com/Digiex/dotnet-runtime-xenon), with its host (`src/mono/xsdk/tests/host.c`) | `package\default.xex`, `aot\*.xex` (the Mono runtime), `package\System.Private.CoreLib.dll`, `libraries\*.dll` | MIT | `dotnet-runtime.txt`, `dotnet-runtime-third-party.txt` |
| The Xbox 360 Homebrew App Development Kit's native platform (`native\` in [Xbox360ADK](https://github.com/Digiex/Xbox360ADK)) | linked into `package\default.xex` and `aot\host.xex` | PolyForm Noncommercial License 1.0.0, with its Additional Condition and App Permission | `Xbox360ADK.md` |
| [Skia](https://skia.org) ([skia-xenon](https://github.com/Digiex/skia-xenon)), with FreeType, HarfBuzz, libpng, zlib, libjpeg-turbo, libwebp and Wuffs | linked into `package\default.xex` and `aot\host.xex` | BSD 3-Clause; FreeType License; MIT; libpng; zlib; BSD-style (libjpeg-turbo); BSD 3-Clause (libwebp); Apache 2.0 (Wuffs) | `skia.txt`, `freetype.txt`, `freetype-ftl.txt`, `harfbuzz.txt`, `libpng.txt`, `zlib.txt`, `libjpeg-turbo.md`, `libwebp.txt`, `wuffs.txt` |
| [xsdk](https://github.com/xenosworks/xsdk) and [vulkan4xenon](https://github.com/xenosworks/vulkan4xenon) | linked into every `.xex` | MIT | `xsdk.txt`, `vulkan4xenon.txt` |
| [OpenSSL](https://www.openssl.org) | linked into every `.xex` | Apache License 2.0 | `openssl.txt` |
| [zlib-ng](https://github.com/zlib-ng/zlib-ng) and [Brotli](https://github.com/google/brotli), for .NET's compression | linked into every `.xex` | zlib License; MIT | `zlib-ng.md`, `brotli.txt` |
| [newlib](https://sourceware.org/newlib/) | linked into every `.xex` | BSD-style permissive licenses | `newlib.txt` |
| GCC's runtime libraries (libgcc, libstdc++) | linked into every `.xex` | GPL 3 with the GCC Runtime Library Exception | `gcc-gpl3.txt`, `gcc-runtime-library-exception.txt` |

Required Notice: Copyright 2026 Digiex (https://github.com/Digiex/Xbox360ADK)

The kit's native platform is linked into the hosts under the kit's license (`licenses\Xbox360ADK.md`).
Its App Permission lets an app that's handed out with them have any license and be commercial; the Additional
Condition, a visible reference to the kit, applies to the app.
profile\profile.json names the commit of each source the profile was built from.
