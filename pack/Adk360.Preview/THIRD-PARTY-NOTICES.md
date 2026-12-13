# Third-party software in Adk360.Preview

The `adk360-preview` tool's package holds software that isn't this kit's, each under its own license. The kit's own
code (`Adk360.Preview.dll`) is under the kit's license, `LICENSE.md`.

| Software | Where it is in the package | License |
|---|---|---|
| [Avalonia](https://github.com/AvaloniaUI/Avalonia) | `Avalonia*.dll`, `MicroCom.Runtime.dll` | MIT ([its text](https://github.com/AvaloniaUI/Avalonia/blob/master/licence.md)) |
| [Inter](https://github.com/rsms/inter) (in `Avalonia.Fonts.Inter.dll`) | `Avalonia.Fonts.Inter.dll` | SIL Open Font License 1.1 ([its text](https://github.com/rsms/inter/blob/master/LICENSE.txt)) |
| [SkiaSharp](https://github.com/mono/SkiaSharp) and HarfBuzzSharp | `SkiaSharp.dll`, `HarfBuzzSharp.dll`, and the native `libSkiaSharp` and `libHarfBuzzSharp` under `runtimes\` | MIT (the text below) |
| [Skia](https://skia.org) ([mono/skia](https://github.com/mono/skia)) | `libSkiaSharp` under `runtimes\` | BSD 3-Clause ([its text](https://github.com/mono/skia/blob/skiasharp/LICENSE)) |
| [HarfBuzz](https://github.com/harfbuzz/harfbuzz) | `libHarfBuzzSharp` under `runtimes\` | MIT ("Old MIT") ([its text](https://github.com/harfbuzz/harfbuzz/blob/main/COPYING)) |

Skia's own third-party code (FreeType, libpng, zlib, libjpeg-turbo, libwebp and others) is linked into
`libSkiaSharp` too, under its licenses: mono/skia's [`DEPS`](https://github.com/mono/skia/blob/skiasharp/DEPS) names
each one's source, where its license text is.

## SkiaSharp and HarfBuzzSharp

```text
Copyright (c) 2015-2016 Xamarin, Inc.
Copyright (c) 2017-2018 Microsoft Corporation.

Permission is hereby granted, free of charge, to any person obtaining a copy of
this software and associated documentation files (the "Software"), to deal in
the Software without restriction, including without limitation the rights to
use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of
the Software, and to permit persons to whom the Software is furnished to do so,
subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR 
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS
FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR
COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER
IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN
CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
```
