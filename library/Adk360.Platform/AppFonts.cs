// An app's own fonts, from files beside default.xex, in place of the kit's default, Inter (Avalonia.Fonts.Inter.dll,
// 1.9 MB, Latin, Greek and Cyrillic only). The app's project sets Adk360InterFont to false, so Inter isn't packaged,
// puts its fonts in its output (a Fonts\ folder, say), and hands them to Avalonia from Run's configure:
//
//     XboxApp.Run<App>(() => new MainView(), builder => AppFonts.Use(builder, "MyApp", "Fonts", "Noto Sans",
//         new[] { "Noto Sans JP", "Noto Sans SC" }, new Dictionary<string, string> { ["Noto Sans SC"] = "NotoSansSC.ttf" }));
//
// The first family is every text's default; the fallbacks, in order, are where a character the default hasn't is
// looked for (Japanese in one font, Chinese in the next): put the console language's own first, as CJK fonts draw the
// same characters differently. A control names a font as fonts:<name>#<family>.
//
// The fallbacks go to Avalonia (FontManagerOptions.FontFallbacks) as a list that makes their FontFamily objects when
// it's first read, as a character needs one: making them as the app starts held the start up by half a second.
//
// Reading a font costs at the start: a megabyte of Chinese about 0.15 s on the console. A family given with its file
// in later is read when a text first needs it, not before (a Chinese game's name on an English console, say); every
// other font in the folder is read as the app starts, on a thread of its own, while the app makes its content: the
// collection waits for it only when a font is first asked for.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Fonts;

namespace Adk360.Platform;

public sealed class AppFonts : FontCollectionBase
{
    readonly Uri key;
    readonly string path;
    // The families read when first needed, by name, and their files; a family leaves once read.
    readonly Dictionary<string, string> later = new(StringComparer.OrdinalIgnoreCase);
    readonly object reading = new();
    // The folder's fonts, read and parsed on a thread of its own, which touches only the platform's font manager (Skia's);
    // Ready adds them to the collection on the thread that first asks for a font.
    readonly System.Threading.Tasks.Task<List<GlyphTypeface>> loaded;
    bool added;

    // Every .ttf and .otf file in folder (relative to the app's own) but later's, as the collection fonts:<name>.
    public AppFonts(string name, string folder, IReadOnlyDictionary<string, string> later = null)
    {
        key = new Uri("fonts:" + name, UriKind.Absolute);
        path = Path.Combine(AppContext.BaseDirectory, folder);
        if (later != null)
        {
            foreach (var family in later)
            {
                this.later[family.Key] = family.Value;
            }
        }
        if (!Directory.Exists(path))
        {
            Console.WriteLine($"AppFonts: no folder {path}");
            return;
        }
        var platform = AvaloniaLocator.Current.GetRequiredService<Avalonia.Platform.IFontManagerImpl>();
        loaded = System.Threading.Tasks.Task.Run(() => ReadFolder(platform));
    }

    List<GlyphTypeface> ReadFolder(Avalonia.Platform.IFontManagerImpl platform)
    {
        var typefaces = new List<GlyphTypeface>();
        long bytes = 0;
        int files = 0;
        string[] all = Directory.GetFiles(path);
        Array.Sort(all, StringComparer.Ordinal);
        foreach (string file in all)
        {
            if ((file.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".otf", StringComparison.OrdinalIgnoreCase))
                && !IsLater(Path.GetFileName(file)))
            {
                // Read whole: Skia keeps the typeface's data for as long as it draws with it.
                byte[] data = File.ReadAllBytes(file);
                if (platform.TryCreateGlyphTypeface(new MemoryStream(data, writable: false), FontSimulations.None, out IPlatformTypeface typeface))
                    typefaces.Add(new GlyphTypeface(typeface, FontSimulations.None));
                else
                    Console.WriteLine($"AppFonts: {Path.GetFileName(file)} isn't a font Avalonia reads");
                bytes += data.Length;
                files++;
            }
        }
        XboxApp.Mark($"fonts read ({files} files, {bytes / 1024} KB, on a thread of their own)");
        return typefaces;
    }

    // Adds the folder's fonts, waiting for them if they aren't read yet, the first time a font is asked for.
    void Ready()
    {
        if (added || loaded == null)
            return;
        lock (reading)
        {
            if (added)
                return;
            long started = Environment.TickCount64;
            bool waited = !loaded.IsCompleted;
            foreach (GlyphTypeface typeface in loaded.Result)
                TryAddGlyphTypeface(typeface);
            added = true;
            XboxApp.Mark($"fonts added{(waited ? " after a wait" : "")} ({Environment.TickCount64 - started} ms)");
        }
    }

    public override Uri Key => key;

    public override bool TryCreateSyntheticGlyphTypeface(GlyphTypeface glyphTypeface, FontStyle style, FontWeight weight,
                                                         FontStretch stretch, out GlyphTypeface syntheticGlyphTypeface)
    {
        Ready();
        return base.TryCreateSyntheticGlyphTypeface(glyphTypeface, style, weight, stretch, out syntheticGlyphTypeface);
    }

    bool IsLater(string file)
    {
        foreach (string laterFile in later.Values)
        {
            if (string.Equals(laterFile, file, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    // Reads a font file into the collection; its size.
    long Read(string file)
    {
        // Read whole: Skia keeps the typeface's data for as long as it draws with it.
        byte[] data = File.ReadAllBytes(file);
        if (!TryAddGlyphTypeface(new MemoryStream(data, writable: false), out GlyphTypeface _))
        {
            Console.WriteLine($"AppFonts: {Path.GetFileName(file)} isn't a font Avalonia reads");
        }
        return data.Length;
    }

    // Reads a family of later's, the first time it's asked for.
    void ReadLater(string family)
    {
        if (family == null || later.Count == 0)
        {
            return;
        }
        lock (reading)
        {
            if (later.Remove(family, out string file))
            {
                long started = Environment.TickCount64;
                long bytes = Read(Path.Combine(path, file));
                Console.WriteLine($"AppFonts: read {family} ({bytes / 1024} KB) in {Environment.TickCount64 - started} ms");
            }
        }
    }

    public override bool TryGetGlyphTypeface(string familyName, FontStyle style, FontWeight weight, FontStretch stretch,
                                             out GlyphTypeface glyphTypeface)
    {
        Ready();
        ReadLater(familyName);
        return base.TryGetGlyphTypeface(familyName, style, weight, stretch, out glyphTypeface);
    }

    public override bool TryGetFamilyTypefaces(string familyName, out IReadOnlyList<Typeface> familyTypefaces)
    {
        Ready();
        ReadLater(familyName);
        return base.TryGetFamilyTypefaces(familyName, out familyTypefaces);
    }

    public override bool TryMatchCharacter(int codepoint, FontStyle fontStyle, FontWeight fontWeight, FontStretch fontStretch,
                                           string familyName, CultureInfo culture, out Typeface typeface)
    {
        Ready();
        ReadLater(familyName);
        return base.TryMatchCharacter(codepoint, fontStyle, fontWeight, fontStretch, familyName, culture, out typeface);
    }

    // Adds the fonts in folder as fonts:<name> and makes family the default, fallbacks where a character it hasn't is
    // looked for, in order; the families in later (family to file name) are read when first needed.
    public static AppBuilder Use(AppBuilder builder, string name, string folder, string family, string[] fallbacks,
                                 IReadOnlyDictionary<string, string> later = null)
    {
        string collection = "fonts:" + name + "#";
        return builder
            .ConfigureFonts(fonts => fonts.AddFontCollection(new AppFonts(name, folder, later)))
            .With(new FontManagerOptions { DefaultFamilyName = collection + family, FontFallbacks = new Fallbacks(collection, fallbacks) });
    }

    // FontManagerOptions.FontFallbacks, made when first read.
    sealed class Fallbacks : IReadOnlyList<FontFallback>
    {
        readonly string collection;
        readonly string[] families;
        FontFallback[] made;

        public Fallbacks(string collection, string[] families)
        {
            this.collection = collection;
            this.families = families;
        }

        FontFallback[] Made
        {
            get
            {
                if (made == null)
                {
                    var list = new FontFallback[families.Length];
                    for (int i = 0; i < list.Length; i++)
                    {
                        list[i] = new FontFallback { FontFamily = new FontFamily(collection + families[i]) };
                    }
                    made = list;
                }
                return made;
            }
        }

        public FontFallback this[int index] => Made[index];
        public int Count => families.Length;
        public IEnumerator<FontFallback> GetEnumerator() => ((IEnumerable<FontFallback>)Made).GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
