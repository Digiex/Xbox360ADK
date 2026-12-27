# Third-party software

An app's package (`bin\<Configuration>\xbox`) holds software that isn't this kit's, each under its own license. Their
license texts go with an app that's handed out. A release has those of the runtime profile's builds in
`runtime\licenses`, and so does the `Adk360.Runtime.Xenon` NuGet package, in `licenses\` (with `Adk360.Media`'s
for `adkmedia.dll`); Avalonia's and SkiaSharp's come with their NuGet packages.

| Software | Where it is in a package | License |
|---|---|---|
| [.NET 10 runtime and libraries](https://github.com/dotnet/runtime), as built by [dotnet-runtime-xenon](https://github.com/Digiex/dotnet-runtime-xenon) | `default.xex` (the Mono runtime), `System.*.dll`, `Microsoft.*.dll` | MIT |
| [Avalonia](https://github.com/AvaloniaUI/Avalonia) | `Avalonia*.dll`, `MicroCom.Runtime.dll` | MIT |
| [Inter](https://github.com/rsms/inter) (in `Avalonia.Fonts.Inter.dll`) | `Avalonia.Fonts.Inter.dll` (not in an app that sets `Adk360InterFont` to false) | SIL Open Font License 1.1 |
| [SkiaSharp](https://github.com/mono/SkiaSharp) and [HarfBuzzSharp](https://github.com/mono/SkiaSharp) | `SkiaSharp.dll`, `HarfBuzzSharp.dll` | MIT |
| [Skia](https://skia.org) ([mono/skia](https://github.com/mono/skia)) | `default.xex` | BSD 3-Clause |
| [HarfBuzz](https://github.com/harfbuzz/harfbuzz) | `default.xex` | MIT ("Old MIT") |
| [xsdk](https://github.com/xenosworks/xsdk) (its C library, kernel interface and shader compiler) | `default.xex` | MIT |
| [vulkan4xenon](https://github.com/xenosworks/vulkan4xenon) | `default.xex` | MIT |
| [OpenSSL](https://www.openssl.org) (.NET's hashing and TLS) | `default.xex` | Apache License 2.0 |
| [Mozilla's root certificates](https://curl.se/docs/caextract.html), as extracted by curl | `ssl\cert.pem` (not in an app with a certificate file of its own, or `Adk360CertificateFile` set to `none`) | [MPL 2.0](https://www.mozilla.org/MPL/2.0/) |
| [zlib-ng](https://github.com/zlib-ng/zlib-ng) and [Brotli](https://github.com/google/brotli) (.NET's Deflate, GZip, Zip and Brotli) | `default.xex` | zlib License; MIT |
| [newlib](https://sourceware.org/newlib/) (the C library under xsdk's) | `default.xex` | BSD-style permissive licenses (its `COPYING.NEWLIB`) |
| [GCC](https://gcc.gnu.org)'s runtime libraries (libgcc, libstdc++) | `default.xex` | GPL 3 with the GCC Runtime Library Exception |
| [FFmpeg](https://ffmpeg.org), as built by [FFmpeg-xenon](https://github.com/Digiex/FFmpeg-xenon) | `adkmedia.dll`, in an app with `Adk360Media` (with `COPYING.LGPLv2.1` and `FFMPEG-NOTICE.txt` beside it) | LGPL 2.1 or later; linked into a DLL the app loads at run time, which a user can replace: see [Media playback](docs/media.md#licence) for what that asks |

Skia's own third-party code is linked into `default.xex` too, under its licenses: FreeType, libpng, zlib,
libjpeg-turbo, libwebp and Wuffs (skia-xenon's `xsdk/build_skia.sh` builds Skia with these).

The `Adk360.Preview` tool, which runs on the PC and isn't part of an app, holds Avalonia, Inter, SkiaSharp, Skia and
HarfBuzz for Windows, Linux and macOS: its package's own `THIRD-PARTY-NOTICES.md`
([`pack/Adk360.Preview`](pack/Adk360.Preview/THIRD-PARTY-NOTICES.md)) lists them.
