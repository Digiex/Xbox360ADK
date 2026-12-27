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
// An app that wants Inter, and only the characters it hasn't from fonts of its own, calls AddFallbacks instead, and leaves
// Adk360InterFont alone.
//
// The fallbacks go to Avalonia (FontManagerOptions.FontFallbacks) as a list that makes their FontFamily objects when
// it's first read, as a character needs one: making them as the app starts held the start up by half a second.
//
// Reading a font costs at the start: a megabyte of Chinese about 0.15 s on the console. A family given with its file
// in later is read when a text first needs it, not before (a Chinese game's name on an English console, say); every
// other font in the folder is read as the app starts, on a thread of its own, while the app makes its content: the
// collection waits for it only when a font is first asked for.
//
// Avalonia looks for a character in the fallbacks one after the other, and each one it looks in has to be read. So that
// a character the first three don't have doesn't read all three, and one no font has none, the thread that reads the
// fonts then reads which characters each of later's files has (FontCoverage.cs: its cmap table alone), and each
// fallback is given to Avalonia with those: it passes over the fonts without the character. Avalonia goes through the
// ranges one by one, 2,000 to 4,000 of them in a Chinese font, so a font that has been read is given without them: to
// look in its own table is quicker.
//
// A font of later's that the app knows it will need is read ahead on the same thread with Preload, so that the first
// text in it doesn't wait for it on the UI thread.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Fonts;
using Avalonia.Platform;

namespace Adk360.Platform;

/// <summary>
/// An app's own fonts, read from a folder beside default.xex, in place of the kit's default font, Inter (Latin, Greek
/// and Cyrillic only). An app sets <c>Adk360InterFont</c> to false in its project, so Inter isn't packaged, puts its
/// fonts in its output, and hands them to Avalonia with <see cref="Use"/> from <see cref="XboxApp.Run{TApp}"/>'s
/// <c>configure</c>.
/// </summary>
/// <remarks>
/// A control names a font as <c>fonts:&lt;name&gt;#&lt;family&gt;</c>. Reading a font costs at the start (a megabyte of
/// Chinese about 0.15 s on the console), so the folder's fonts are read on a thread of their own while the app makes its
/// content, and the families given in <c>later</c> are read only when a text first needs a character they have;
/// <see cref="Preload"/> reads one ahead of that, on the same thread.
/// An app that keeps Inter and adds fonts for the characters it hasn't calls <see cref="AddFallbacks"/> instead.
/// </remarks>
/// <example>
/// <code>
/// XboxApp.Run&lt;App&gt;(() => new MainView(), builder => AppFonts.Use(builder, "MyApp", "Fonts", "Noto Sans",
///     new[] { "Noto Sans JP", "Noto Sans SC" }, new Dictionary&lt;string, string&gt; { ["Noto Sans SC"] = "NotoSansSC.ttf" }));
/// </code>
/// </example>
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
    readonly Avalonia.Platform.IFontManagerImpl platform;
    // The characters each of later's families has, read after the folder's fonts; a family whose file can't tell is
    // left out.
    readonly System.Threading.Tasks.Task<Dictionary<string, UnicodeRange>> coverage;
    // Preload's fonts, by family, being read or read and not yet asked for, and the last of them, as they're read one
    // after the other.
    readonly Dictionary<string, System.Threading.Tasks.Task<GlyphTypeface>> ahead = new(StringComparer.OrdinalIgnoreCase);
    System.Threading.Tasks.Task lastRead;

    // The app's collection, and the families Preload was given before it was made, which is when Avalonia is set up.
    static readonly object current = new();
    static AppFonts collection;
    static readonly List<string> waiting = new();
    static Fallbacks fallbacks;

    /// <summary>
    /// Makes the collection <c>fonts:&lt;name&gt;</c> of every .ttf and .otf file in <paramref name="folder"/>, and
    /// starts reading them on a thread of its own. Most apps call <see cref="Use"/> instead.
    /// </summary>
    /// <param name="name">The collection's name, as in <c>fonts:&lt;name&gt;</c>.</param>
    /// <param name="folder">The fonts' folder, relative to the app's own.</param>
    /// <param name="later">Families read only when a text first needs them: family name to file name in
    /// <paramref name="folder"/>. Their files aren't read as the app starts.</param>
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
        platform = AvaloniaLocator.Current.GetRequiredService<Avalonia.Platform.IFontManagerImpl>();
        loaded = System.Threading.Tasks.Task.Run(ReadFolder);
        var files = new Dictionary<string, string>(this.later);
        coverage = loaded.ContinueWith(_ => ReadCoverage(files), System.Threading.Tasks.TaskScheduler.Default);
        lastRead = coverage;
        lock (current)
        {
            collection = this;
            foreach (string family in waiting)
                ReadAhead(family);
            waiting.Clear();
        }
    }

    Dictionary<string, UnicodeRange> ReadCoverage(Dictionary<string, string> files)
    {
        long started = Environment.TickCount64;
        var ranges = new Dictionary<string, UnicodeRange>(StringComparer.OrdinalIgnoreCase);
        foreach ((string family, string file) in files)
        {
            try
            {
                if (FontCoverage.Read(Path.Combine(path, file)) is { Count: > 0 } segments)
                    ranges[family] = new UnicodeRange(segments);
            }
            catch (Exception e)
            {
                // The font is looked in for every character, as any other.
                Console.WriteLine($"AppFonts: the characters of {file}: {e.GetType().Name}: {e.Message}");
            }
        }
        if (files.Count > 0)
            XboxApp.Mark($"fonts' characters read ({ranges.Count} of {files.Count} files, {Environment.TickCount64 - started} ms)");
        return ranges;
    }

    /// <summary>
    /// Reads a family given in <c>later</c> now, on the fonts' own thread, so that the first text that needs it doesn't
    /// wait for it on the UI thread: the fonts of the console's language, say. A text that needs it sooner waits for
    /// what's left of the read. It can be called before the fonts are in use, in <see cref="XboxApp.Run{TApp}"/>'s
    /// <c>configure</c>, and from any thread; a family that isn't one of <c>later</c>'s, or has been read, is left
    /// alone.
    /// </summary>
    /// <param name="family">The family's name, as given in <c>later</c>.</param>
    public static void Preload(string family)
    {
        if (family == null)
            return;
        lock (current)
        {
            if (collection == null)
                waiting.Add(family);
            else
                collection.ReadAhead(family);
        }
    }

    // For the check of the fonts (tests/InputCheck): the app's collection, and whether a family of later's hasn't been
    // needed yet.
    internal static AppFonts Current => collection;
    internal bool IsUnread(string family) => later.ContainsKey(family);

    void ReadAhead(string family)
    {
        lock (reading)
        {
            if (lastRead == null || ahead.ContainsKey(family) || !later.TryGetValue(family, out string file))
                return;
            var read = lastRead.ContinueWith(_ =>
            {
                long started = Environment.TickCount64;
                GlyphTypeface typeface = ReadFile(Path.Combine(path, file), out long bytes);
                XboxApp.Mark($"{family} read ahead ({bytes / 1024} KB in {Environment.TickCount64 - started} ms, on the fonts' thread)");
                return typeface;
            }, System.Threading.Tasks.TaskScheduler.Default);
            ahead[family] = read;
            lastRead = read;
        }
    }

    // A font's file, read and parsed; null when it isn't a font. It touches only the platform's font manager (Skia's),
    // so any thread may.
    GlyphTypeface ReadFile(string file, out long bytes)
    {
        // Read whole: Skia keeps the typeface's data for as long as it draws with it.
        byte[] data = File.ReadAllBytes(file);
        bytes = data.Length;
        if (platform.TryCreateGlyphTypeface(new MemoryStream(data, writable: false), FontSimulations.None, out IPlatformTypeface typeface))
            return new GlyphTypeface(typeface, FontSimulations.None);
        Console.WriteLine($"AppFonts: {Path.GetFileName(file)} isn't a font Avalonia reads");
        return null;
    }

    List<GlyphTypeface> ReadFolder()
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
                if (ReadFile(file, out long size) is GlyphTypeface typeface)
                    typefaces.Add(typeface);
                bytes += size;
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

    /// <summary>
    /// The collection's key, <c>fonts:&lt;name&gt;</c>.
    /// </summary>
    public override Uri Key => key;

    /// <summary>
    /// Makes a typeface with simulated style or weight from <paramref name="glyphTypeface"/>, as the base collection
    /// does, once the folder's fonts are in.
    /// </summary>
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

    // Reads a family of later's, the first time it's asked for.
    void ReadLater(string family)
    {
        if (family == null || later.Count == 0)
        {
            return;
        }
        lock (reading)
        {
            if (!later.Remove(family, out string file))
                return;
            long started = Environment.TickCount64;
            try
            {
                GlyphTypeface typeface;
                if (ahead.Remove(family, out var read))
                {
                    bool waited = !read.IsCompleted;
                    typeface = read.GetAwaiter().GetResult();
                    if (waited)
                        Console.WriteLine($"AppFonts: waited {Environment.TickCount64 - started} ms for {family}, being read ahead");
                }
                else
                {
                    typeface = ReadFile(Path.Combine(path, file), out long bytes);
                    Console.WriteLine($"AppFonts: read {family} ({bytes / 1024} KB) in {Environment.TickCount64 - started} ms");
                }
                if (typeface != null)
                {
                    TryAddGlyphTypeface(typeface);
                    fallbacks?.Read(family);
                }
            }
            catch (IOException e)
            {
                // A file that's gone: the text is drawn without it, not the app ended.
                Console.WriteLine($"AppFonts: {family}: {e.Message}");
            }
        }
    }

    /// <inheritdoc/>
    public override bool TryGetGlyphTypeface(string familyName, FontStyle style, FontWeight weight, FontStretch stretch,
                                             out GlyphTypeface glyphTypeface)
    {
        Ready();
        ReadLater(familyName);
        return base.TryGetGlyphTypeface(familyName, style, weight, stretch, out glyphTypeface);
    }

    /// <inheritdoc/>
    public override bool TryGetFamilyTypefaces(string familyName, out IReadOnlyList<Typeface> familyTypefaces)
    {
        Ready();
        ReadLater(familyName);
        return base.TryGetFamilyTypefaces(familyName, out familyTypefaces);
    }

    /// <inheritdoc/>
    public override bool TryMatchCharacter(int codepoint, FontStyle fontStyle, FontWeight fontWeight, FontStretch fontStretch,
                                           string familyName, CultureInfo culture, out Typeface typeface)
    {
        Ready();
        ReadLater(familyName);
        return base.TryMatchCharacter(codepoint, fontStyle, fontWeight, fontStretch, familyName, culture, out typeface);
    }

    /// <summary>
    /// Adds the fonts in <paramref name="folder"/> to the app as the collection <c>fonts:&lt;name&gt;</c>, and makes
    /// <paramref name="family"/> every text's default font.
    /// </summary>
    /// <param name="builder">The app's builder, as <see cref="XboxApp.Run{TApp}"/>'s <c>configure</c> gets it.</param>
    /// <param name="name">The collection's name, as in <c>fonts:&lt;name&gt;#&lt;family&gt;</c>.</param>
    /// <param name="folder">The fonts' folder, relative to the app's own.</param>
    /// <param name="family">The default font family.</param>
    /// <param name="fallbacks">Families where a character the default hasn't is looked for, in order; none by default.
    /// Put the console language's own first, as CJK fonts draw the same characters differently.</param>
    /// <param name="later">Families read only when a text first needs them: family name to file name in
    /// <paramref name="folder"/>.</param>
    /// <returns><paramref name="builder"/>.</returns>
    public static AppBuilder Use(AppBuilder builder, string name, string folder, string family, string[] fallbacks = null,
                                 IReadOnlyDictionary<string, string> later = null)
    {
        string collection = "fonts:" + name + "#";
        return builder
            .ConfigureFonts(fonts => fonts.AddFontCollection(new AppFonts(name, folder, later)))
            .With(new FontManagerOptions { DefaultFamilyName = collection + family, FontFallbacks = AppFonts.fallbacks = new Fallbacks(collection, fallbacks ?? Array.Empty<string>()) });
    }

    /// <summary>
    /// Adds the fonts in <paramref name="folder"/> to the app as the collection <c>fonts:&lt;name&gt;</c>, to be looked in
    /// for the characters the default font hasn't: symbols, emoji, another script. The default font stays as it is, the
    /// kit's Inter or another. An app calls it once; one that changes the default font too calls <see cref="Use"/>, which
    /// has fallbacks of its own.
    /// </summary>
    /// <param name="builder">The app's builder, as <see cref="XboxApp.Run{TApp}"/>'s <c>configure</c> gets it.</param>
    /// <param name="name">The collection's name, as in <c>fonts:&lt;name&gt;#&lt;family&gt;</c>.</param>
    /// <param name="folder">The fonts' folder, relative to the app's own.</param>
    /// <param name="fallbacks">The families looked in, in order. Put the console language's own first, as CJK fonts draw
    /// the same characters differently.</param>
    /// <param name="later">Families read only when a text first needs them: family name to file name in
    /// <paramref name="folder"/>.</param>
    /// <returns><paramref name="builder"/>.</returns>
    /// <example>
    /// <code>
    /// XboxApp.Run&lt;App&gt;(() => new MainView(), builder => AppFonts.AddFallbacks(builder, "MyApp", "Fonts",
    ///     new[] { "Noto Sans Symbols" }));
    /// </code>
    /// </example>
    public static AppBuilder AddFallbacks(AppBuilder builder, string name, string folder, string[] fallbacks,
                                          IReadOnlyDictionary<string, string> later = null)
    {
        ArgumentNullException.ThrowIfNull(fallbacks);
        return builder
            .ConfigureFonts(fonts => fonts.AddFontCollection(new AppFonts(name, folder, later)))
            // Once the options are in place, whoever gave them and in whatever order: they name the default font.
            .AfterPlatformServicesSetup(_ =>
            {
                FontManagerOptions options = AvaloniaLocator.Current.GetService<FontManagerOptions>();
                if (options == null)
                    AvaloniaLocator.CurrentMutable.Bind<FontManagerOptions>().ToConstant(options = new FontManagerOptions());
                options.FontFallbacks = AppFonts.fallbacks = new Fallbacks("fonts:" + name + "#", fallbacks);
            });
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
                    // Read by now, but for a text that needs a fallback in the app's first frames.
                    Dictionary<string, UnicodeRange> coverage = AppFonts.collection?.coverage?.Result;
                    var list = new FontFallback[families.Length];
                    for (int i = 0; i < list.Length; i++)
                    {
                        list[i] = new FontFallback { FontFamily = new FontFamily(collection + families[i]) };
                        // One read by its name before the first fallback needs no ranges either.
                        if (AppFonts.collection?.IsUnread(families[i]) == true && coverage != null &&
                            coverage.TryGetValue(families[i], out UnicodeRange characters))
                            list[i].UnicodeRange = characters;
                    }
                    made = list;
                }
                return made;
            }
        }

        /// <summary>
        /// A family has been read: looked in for every character from now on.
        /// </summary>
        public void Read(string family)
        {
            int at = made == null ? -1 : Array.FindIndex(families, name => string.Equals(name, family, StringComparison.OrdinalIgnoreCase));
            if (at >= 0)
                made[at].UnicodeRange = UnicodeRange.Default;
        }

        public FontFallback this[int index] => Made[index];
        public int Count => families.Length;
        public IEnumerator<FontFallback> GetEnumerator() => ((IEnumerable<FontFallback>)Made).GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
