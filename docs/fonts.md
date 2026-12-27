# Fonts

By default an app gets Inter (Avalonia.Fonts.Inter, 1.9 MB), which covers Latin, Greek and Cyrillic, and few symbols: no
emoji, and only some of the arrows, stars and signs. A character no font has shows as an empty box, or nothing.

To keep Inter and add fonts for what it lacks, copy their .ttf or .otf files into the app's output, in a `Fonts\` folder say,
and name their families:

```csharp
XboxApp.Run<App>(() => new MainView(), builder => AppFonts.AddFallbacks(builder, "MyApp", "Fonts",
    new[] { "Noto Sans Symbols", "Noto Emoji" }));
```

Each character Inter hasn't is then looked for in them, in order. Google's Noto fonts have a family for nearly every script,
under the SIL Open Font License.

To replace Inter, an app sets `<Adk360InterFont>false</Adk360InterFont>`, so Inter isn't packaged and isn't used, even when
an older build left `Avalonia.Fonts.Inter.dll` in the app's folder on the console. It copies its .ttf or .otf
files into its output, in a `Fonts\` folder say, and hands them to Avalonia with `Adk360.Platform.AppFonts` from
`Run`'s configure:

```csharp
XboxApp.Run<App>(() => new MainView(), builder => AppFonts.Use(builder, "MyApp", "Fonts", "Noto Sans",
    new[] { "Noto Sans JP" }, new Dictionary<string, string> { ["Noto Sans JP"] = "NotoSansJP.ttf" }));
```

The first family is every text's default. The fallbacks, in order, are where a character the default lacks is
looked for. An app with one font leaves them out: `AppFonts.Use(builder, "MyApp", "Fonts", "Noto Sans")`. Put the
console language's own CJK font first, as Chinese, Japanese and Korean fonts draw the characters they share
differently. A family in the last argument is read the first time a text needs a character it has, not at the
start; the kit reads only each such file's table of characters, on a thread of its own, so a character that isn't in a
font doesn't have it read. `AppFonts.Preload("Noto Sans JP")`, in the configure function or later, reads one ahead on
that thread, for an app that knows its texts will need it: the first text doesn't wait then. Every other font in the folder is read at the start, and a megabyte of font costs about 0.15 s on the console.
Cut big fonts down to the characters the app shows (Silverdash360's `tools/avalonia_fonts.py` is one way). Keep each
font's license beside it in the package.
