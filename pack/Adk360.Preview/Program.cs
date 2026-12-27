// adk360-preview: draws an app's views on the PC, headless, as the XAML previewer makes them (docs/preview.md).
//
// The app's assembly is loaded beside the tool's own Avalonia (the kit's version, which the app references too). Its
// Application comes from BuildAvaloniaApp() on the entry point's class when it has one, as the previewer takes it,
// else from its Application class with the kit's Inter font, as XboxApp.Run sets it up; then the tool's headless
// window and Skia take the place of the console's. Each view is made in design mode (Design.IsDesignMode), so a
// view can show sample content, put in a 1280 by 720 window (the console's, or the view's d:DesignWidth and
// d:DesignHeight), run for a few frames and drawn to <view>.png; with --tree, its visual tree goes to <view>.txt, each
// element's place and text, with the texts that are cut short or outside the window marked.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Adk360.Preview;

static class Program
{
    const string Usage = """
        adk360-preview: draws an app's views on the PC, headless, as the XAML previewer makes them.

        usage: adk360-preview <app> [options]

          <app>              the app's project file or folder (its newest bin/<configuration>/net10.0 build), or its
                             assembly (.dll)
          --view <view>      a view to draw, any number of times:
                               a class (Namespace.Class or Class): made with a constructor without parameters, or else
                                 one whose parameters are all numbers, text, bools or optional (each its default)
                               Class.Method: a static method without parameters that returns the view
                               a .axaml file: compiled now, as the previewer does, so changes show without a build
                             Without --view: every view in the app (a UserControl, Window or class with
                             InitializeComponent, not abstract) that can be made.
          --out <folder>     where the pictures go (default: preview, beside the project or the assembly)
          --size <w>x<h>     the window (default 1280x720, the console's; a view's d:DesignWidth and d:DesignHeight win)
          --frames <n>       frames run before the picture is taken, 1/60 s apart (default 20), so timers and
                             animations started as the view is shown have run
          --navigate <addr>  the address a page of the kit (an AppPage) is navigated to, with its query (/tile?n=3):
                             a page is shown in an AppFrame and navigated to, at "/" when this isn't given, so its
                             OnNavigatedTo runs as in the app
          --tree             also writes <view>.txt: every element's place, size and text
          --no-design        makes the views out of design mode (Design.IsDesignMode false)
          --build            builds the project first (dotnet build -c Release)
          --list             lists the views found, and draws nothing

        Exit code: 0 when every view was drawn, else the number that failed (at most 100); 101 for a wrong command.
        """;

    static int Main(string[] args)
    {
        Options options;
        try
        {
            options = Options.Parse(args);
        }
        catch (ArgumentException e)
        {
            Console.Error.WriteLine("adk360-preview: " + e.Message);
            Console.Error.WriteLine("Run adk360-preview --help for its options.");
            return 101;
        }
        if (options == null)
        {
            Console.WriteLine(Usage);
            return 0;
        }
        try
        {
            return Run(options);
        }
        catch (PreviewException e)
        {
            Console.Error.WriteLine("adk360-preview: " + e.Message);
            return 101;
        }
    }

    static int Run(Options options)
    {
        string assemblyPath = FindAssembly(options);
        string appFolder = Path.GetDirectoryName(assemblyPath);
        // The app's own assemblies from its folder; Avalonia, Skia and HarfBuzz are the tool's (the same version).
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            string file = Path.Combine(appFolder, name.Name + ".dll");
            return File.Exists(file) ? context.LoadFromAssemblyPath(file) : null;
        };
        Assembly app = AssemblyLoadContext.Default.LoadFromAssemblyPath(assemblyPath);
        // AppContext.BaseDirectory is the app's folder, as on the console: an app reads its files (pictures, fonts) from
        // beside default.xex. The tool's own files were found before this.
        AppContext.SetData("APP_CONTEXT_BASE_DIRECTORY", appFolder.EndsWith(Path.DirectorySeparatorChar) ? appFolder : appFolder + Path.DirectorySeparatorChar);
        Console.WriteLine($"App: {assemblyPath}");

        List<View> views = options.Views.Count > 0
            ? options.Views.Select(v => View.Named(app, v, options.ProjectFolder)).ToList()
            : View.Found(app);
        if (views.Count == 0)
            throw new PreviewException("no views found in " + Path.GetFileName(assemblyPath) + ": name one with --view");
        if (options.List)
        {
            foreach (View view in views)
                Console.WriteLine(view.Name);
            return 0;
        }

        Setup(app, appFolder);
        if (options.Design)
            SetDesignMode(true);
        string outFolder = options.Out ?? Path.Combine(options.ProjectFolder ?? appFolder, "preview");
        Directory.CreateDirectory(outFolder);

        int failed = 0;
        foreach (View view in views)
        {
            try
            {
                Draw(view, options, outFolder);
            }
            catch (Exception e)
            {
                failed++;
                Exception inner = e is TargetInvocationException && e.InnerException != null ? e.InnerException : e;
                string at = inner.StackTrace?.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0);
                Console.WriteLine($"FAIL {view.Name}: {inner.GetType().Name}: {inner.Message.Split('\n')[0]}" + (at != null ? $" ({at})" : ""));
            }
        }
        Console.WriteLine($"{views.Count - failed} of {views.Count} drawn, into {outFolder}");
        return Math.Min(failed, 100);
    }

    // The app's assembly: the one given, or the project's newest build.
    static string FindAssembly(Options options)
    {
        string target = Path.GetFullPath(options.App);
        if (File.Exists(target) && target.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            return target;
        string project = Directory.Exists(target)
            ? Directory.GetFiles(target, "*.csproj").OrderBy(f => f, StringComparer.Ordinal).FirstOrDefault()
            : File.Exists(target) && target.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) ? target : null;
        if (project == null)
            throw new PreviewException(options.App + " is no project file, project folder or .dll");
        string folder = Path.GetDirectoryName(project);
        options.ProjectFolder = folder;
        if (options.Build)
        {
            Console.WriteLine($"Building {Path.GetFileName(project)}...");
            var build = Process.Start(new ProcessStartInfo("dotnet", $"build \"{project}\" -c Release -nologo -v:q -p:Adk360Aot=false") { UseShellExecute = false });
            build.WaitForExit();
            if (build.ExitCode != 0)
                throw new PreviewException("the build failed");
        }
        // The assembly's name: the project's AssemblyName when it says one, else the file's name.
        string name = Path.GetFileNameWithoutExtension(project);
        var assemblyName = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(project), "<AssemblyName>([^<$]+)</AssemblyName>");
        if (assemblyName.Success)
            name = assemblyName.Groups[1].Value.Trim();
        string bin = Path.Combine(folder, "bin");
        string found = Directory.Exists(bin)
            ? Directory.GetFiles(bin, name + ".dll", SearchOption.AllDirectories)
                       .Where(f => Path.GetFileName(Path.GetDirectoryName(f)).StartsWith("net", StringComparison.Ordinal))
                       .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault()
            : null;
        if (found == null)
            throw new PreviewException($"no build of {name}.dll under {bin}: build the project (or add --build)");
        return found;
    }

    // Avalonia, as the previewer sets it up for the app, with the headless window and Skia.
    static void Setup(Assembly app, string appFolder)
    {
        AppBuilder builder = null;
        MethodInfo build = app.EntryPoint?.DeclaringType?.GetMethod("BuildAvaloniaApp",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, Type.EmptyTypes);
        if (build != null && typeof(AppBuilder).IsAssignableFrom(build.ReturnType))
        {
            builder = (AppBuilder)build.Invoke(null, null);
            Console.WriteLine($"Avalonia: {build.DeclaringType.Name}.BuildAvaloniaApp()");
        }
        else
        {
            Type appType = app.GetTypes().FirstOrDefault(t => typeof(Application).IsAssignableFrom(t) && !t.IsAbstract
                                                              && t.GetConstructor(Type.EmptyTypes) != null);
            // AppBuilder.Configure<TApp>(), as XboxApp.Run calls it: it records the app's type too.
            MethodInfo configure = typeof(AppBuilder).GetMethods(BindingFlags.Public | BindingFlags.Static)
                .First(m => m.Name == nameof(AppBuilder.Configure) && m.IsGenericMethodDefinition && m.GetParameters().Length == 0);
            builder = (AppBuilder)configure.MakeGenericMethod(appType ?? typeof(Application)).Invoke(null, null);
            Console.WriteLine($"Avalonia: {(appType != null ? appType.FullName : "a plain Application")}");
            // Inter, as XboxApp.Run gives it: when the app has it (Adk360InterFont) and doesn't say it hasn't.
            bool noInter = app.GetCustomAttributes<AssemblyMetadataAttribute>().Any(a => a.Key == "Adk360.InterFont" && a.Value == "false");
            if (!noInter && File.Exists(Path.Combine(appFolder, "Avalonia.Fonts.Inter.dll")))
                builder = builder.WithInterFont().With(new FontManagerOptions { DefaultFamilyName = "fonts:Inter#Inter" });
        }
        builder.UseSkia().UseHarfBuzz()
               .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
               .LogToTextWriter(Console.Out, Avalonia.Logging.LogEventLevel.Warning)
               .SetupWithoutStarting();
    }

    // Runs the UI thread's loop for this many frames, 1/60 s apart, each one rendered: the app's timers and idle work
    // (DispatcherTimer, the kit's UiIdle) run as they would, which running the queued jobs alone doesn't do. A watch on
    // another thread ends it if the loop doesn't get round to the frames.
    static void RunFrames(int frames)
    {
        using var done = new System.Threading.CancellationTokenSource();
        int frame = 0;
        var tick = new DispatcherTimer(TimeSpan.FromMilliseconds(1000.0 / 60), DispatcherPriority.Render, (_, _) =>
        {
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            if (++frame >= frames)
                done.Cancel();
        });
        tick.Start();
        done.CancelAfter(TimeSpan.FromMilliseconds(frames * 1000.0 / 60 + 5000));
        Dispatcher.UIThread.MainLoop(done.Token);
        tick.Stop();
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
    }

    // The kit's AppFrame with the page registered at the address's path, navigated to the address: OnNavigatedTo gets
    // the address and its query, as in the app. Found by name, as the tool doesn't reference the kit.
    static Control InFrame(Control page, string address)
    {
        Type pageType = FindBase(page.GetType(), "Adk360.Controls.AppPage")
            ?? throw new PreviewException(page.GetType().FullName + " isn't a page of the kit (Adk360.Controls.AppPage): --navigate is for pages");
        Type frameType = pageType.Assembly.GetType("Adk360.Controls.AppFrame", true);
        var frame = (Control)Activator.CreateInstance(frameType);
        string path = address.Split('?')[0];
        Type make = typeof(Func<>).MakeGenericType(pageType);
        // () => (AppPage)page
        var factory = System.Linq.Expressions.Expression.Lambda(make,
            System.Linq.Expressions.Expression.Convert(System.Linq.Expressions.Expression.Constant(page), pageType)).Compile();
        frameType.GetMethod("Register").Invoke(frame, new object[] { path, factory });
        frameType.GetMethod("Navigate").Invoke(frame, new object[] { address });
        return frame;
    }

    static Type FindBase(Type type, string fullName)
    {
        for (Type t = type; t != null; t = t.BaseType)
        {
            if (t.FullName == fullName)
                return t;
        }
        return null;
    }

    static void SetDesignMode(bool on)
    {
        PropertyInfo designMode = typeof(Design).GetProperty(nameof(Design.IsDesignMode), BindingFlags.Public | BindingFlags.Static);
        MethodInfo set = designMode?.GetSetMethod(true);
        if (set == null)
            throw new PreviewException("this Avalonia has no Design.IsDesignMode to set: run with --no-design");
        set.Invoke(null, new object[] { on });
    }

    static void Draw(View view, Options options, string outFolder)
    {
        Control control = view.Make();
        // A page of the kit is shown in an AppFrame and navigated to (at "/" unless --navigate says), as the app shows
        // it, so its OnNavigatedTo runs. A page made with a constructor for the previewer only is drawn on its own, as
        // the previewer draws it, unless --navigate is given: it has nothing of the app behind it to navigate with.
        bool page = FindBase(control.GetType(), "Adk360.Controls.AppPage") != null;
        bool navigate = options.Navigate != null || (page && !view.PreviewOnly);
        Draw(control, navigate ? InFrame(control, options.Navigate ?? "/") : control, view, options, outFolder);
    }

    static void Draw(Control control, Control content, View view, Options options, string outFolder)
    {
        var window = new Window
        {
            Width = options.Width,
            Height = options.Height,
            Background = Brushes.Black,
            Content = content,
        };
        // d:DesignWidth, d:DesignHeight and d:DataContext, as the previewer applies them (they're kept in XAML compiled in
        // design mode: an .axaml file named with --view).
        if (options.Design)
        {
            if (Design.GetWidth(control) is > 0 and < double.PositiveInfinity)
                window.Width = Design.GetWidth(control);
            if (Design.GetHeight(control) is > 0 and < double.PositiveInfinity)
                window.Height = Design.GetHeight(control);
            if (Design.GetDataContext(control) is { } data)
                control.DataContext = data;
        }
        window.Show();
        try
        {
            Capture(window, view, options, outFolder);
        }
        finally
        {
            window.Close();
        }
    }

    static void Capture(Window window, View view, Options options, string outFolder)
    {
        RunFrames(options.Frames);
        string file = Path.Combine(outFolder, view.FileName);
        using (var frame = window.CaptureRenderedFrame())
        {
            if (frame == null)
                throw new PreviewException("nothing was drawn");
            frame.Save(file + ".png", Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        }
        string notes = "";
        if (options.Tree)
        {
            var outline = new Outline(window);
            File.WriteAllText(file + ".txt", outline.Text, new UTF8Encoding(false));
            if (outline.Trimmed + outline.Overflowing + outline.Outside + outline.Cut > 0)
                notes = $"  ({outline.Trimmed} cut short, {outline.Overflowing} overflowing, {outline.Outside} outside the window, " +
                        $"{outline.Cut} clipped: see {view.FileName}.txt)";
        }
        Console.WriteLine($"OK   {view.Name} -> {view.FileName}.png{notes}");
    }
}

sealed class PreviewException(string message) : Exception(message);

sealed class Options
{
    public string App;
    public string ProjectFolder;
    public readonly List<string> Views = new();
    public string Out;
    public double Width = 1280;
    public double Height = 720;
    public int Frames = 20;
    public string Navigate;
    public bool Tree;
    public bool Design = true;
    public bool Build;
    public bool List;

    // Null for --help.
    public static Options Parse(string[] args)
    {
        var options = new Options();
        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException(arg + " needs a value");
            switch (arg)
            {
                case "-h" or "--help" or "-?": return null;
                case "--view": options.Views.Add(Next()); break;
                case "--out": options.Out = Path.GetFullPath(Next()); break;
                case "--size":
                    string[] size = Next().ToLowerInvariant().Split('x');
                    if (size.Length != 2 || !double.TryParse(size[0], NumberStyles.Float, CultureInfo.InvariantCulture, out options.Width)
                        || !double.TryParse(size[1], NumberStyles.Float, CultureInfo.InvariantCulture, out options.Height))
                        throw new ArgumentException("--size is <width>x<height>, as 1280x720");
                    break;
                case "--frames":
                    if (!int.TryParse(Next(), out options.Frames) || options.Frames < 1)
                        throw new ArgumentException("--frames is a number from 1");
                    break;
                case "--tree": options.Tree = true; break;
                case "--navigate": options.Navigate = Next(); break;
                case "--no-design": options.Design = false; break;
                case "--build": options.Build = true; break;
                case "--list": options.List = true; break;
                default:
                    if (arg.StartsWith('-'))
                        throw new ArgumentException("no option " + arg);
                    if (options.App != null)
                        throw new ArgumentException("one app at a time: " + arg);
                    options.App = arg;
                    break;
            }
        }
        if (options.App == null)
            return null;
        return options;
    }
}

// A view to draw: how it's made, and its name.
sealed class View
{
    public string Name;
    public string FileName;
    public Func<Control> Make;
    // Made with a constructor marked [Obsolete(..., true)]: one for the previewer only, with nothing of the app behind it.
    public bool PreviewOnly;

    // Every class in the app that's a view and can be made.
    public static List<View> Found(Assembly app)
    {
        Type[] types;
        try
        {
            types = app.GetTypes();
        }
        catch (ReflectionTypeLoadException e)
        {
            types = e.Types.Where(t => t != null).ToArray();
        }
        return types.Where(t => !t.IsAbstract && !t.IsGenericTypeDefinition && typeof(Control).IsAssignableFrom(t)
                                && (typeof(UserControl).IsAssignableFrom(t) || typeof(Window).IsAssignableFrom(t)
                                    || t.GetMethod("InitializeComponent", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                                                   Type.EmptyTypes) != null))
                    .Select(t => FromType(t, false)).Where(v => v != null)
                    .OrderBy(v => v.Name, StringComparer.Ordinal).ToList();
    }

    public static View Named(Assembly app, string name, string projectFolder)
    {
        if (name.EndsWith(".axaml", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase))
            return FromXaml(app, Path.GetFullPath(name), projectFolder);
        Type[] types = app.GetTypes();
        Type type = types.FirstOrDefault(t => t.FullName == name) ?? Single(types.Where(t => t.Name == name), name);
        if (type != null)
            return FromType(type, true);
        // Class.Method
        int dot = name.LastIndexOf('.');
        if (dot > 0)
        {
            string typeName = name.Substring(0, dot), method = name.Substring(dot + 1);
            type = types.FirstOrDefault(t => t.FullName == typeName) ?? Single(types.Where(t => t.Name == typeName), typeName);
            MethodInfo make = type?.GetMethod(method, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, Type.EmptyTypes);
            if (make != null && typeof(Control).IsAssignableFrom(make.ReturnType))
                return new View { Name = name, FileName = Safe(name), Make = () => (Control)make.Invoke(null, null) };
        }
        throw new PreviewException($"no view {name} in {app.GetName().Name}: a class, Class.Method or .axaml file");
    }

    static Type Single(IEnumerable<Type> matches, string name)
    {
        Type[] all = matches.ToArray();
        if (all.Length > 1)
            throw new PreviewException($"{name} is more than one class ({string.Join(", ", all.Select(t => t.FullName))}): give the namespace");
        return all.FirstOrDefault();
    }

    // A constructor without parameters (obsolete ones too: a view may keep one for the previewer only), or else one
    // whose parameters all have a default or are numbers, text or bools.
    static View FromType(Type type, bool named)
    {
        if (!typeof(Control).IsAssignableFrom(type))
            throw new PreviewException(type.FullName + " isn't a control");
        ConstructorInfo[] constructors = type.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        ConstructorInfo constructor = constructors.FirstOrDefault(c => c.GetParameters().Length == 0 && !c.IsPrivate)
            ?? constructors.Where(c => !c.IsPrivate && c.GetParameters().All(Defaultable)).OrderBy(c => c.GetParameters().Length).FirstOrDefault();
        if (constructor == null)
        {
            if (named)
                throw new PreviewException($"{type.FullName} has no constructor to make it with: give it one without parameters, " +
                                           "or name a static method that makes it (Class.Method)");
            return null;
        }
        object[] values = constructor.GetParameters().Select(DefaultOf).ToArray();
        string shown = type.FullName + (values.Length > 0 ? "(" + string.Join(", ", values.Select(v => v == null ? "null" : Convert.ToString(v, CultureInfo.InvariantCulture))) + ")" : "");
        bool previewOnly = constructor.GetCustomAttribute<ObsoleteAttribute>() is { IsError: true };
        return new View { Name = shown, FileName = Safe(type.FullName), Make = () => (Control)constructor.Invoke(values), PreviewOnly = previewOnly };
    }

    static bool Defaultable(ParameterInfo p) =>
        p.HasDefaultValue || p.ParameterType.IsPrimitive || p.ParameterType == typeof(string) || p.ParameterType == typeof(decimal);

    static object DefaultOf(ParameterInfo p) =>
        p.HasDefaultValue ? p.DefaultValue : p.ParameterType.IsValueType ? Activator.CreateInstance(p.ParameterType) : null;

    // An .axaml file compiled at run time, in design mode, as the previewer loads one.
    static View FromXaml(Assembly app, string file, string projectFolder)
    {
        if (!File.Exists(file))
            throw new PreviewException("no file " + file);
        string relative = projectFolder != null && file.StartsWith(projectFolder, StringComparison.OrdinalIgnoreCase)
            ? Path.GetRelativePath(projectFolder, file).Replace('\\', '/')
            : Path.GetFileName(file);
        bool compiledBindings = app.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Any(a => a.Key == "AvaloniaUseCompiledBindingsByDefault" && bool.TryParse(a.Value, out bool on) && on);
        return new View
        {
            Name = relative,
            FileName = Safe(Path.GetFileNameWithoutExtension(file)),
            Make = () =>
            {
                using var stream = new MemoryStream(File.ReadAllBytes(file));
                object loaded = AvaloniaRuntimeXamlLoader.Load(
                    new RuntimeXamlLoaderDocument(new Uri("avares://" + app.GetName().Name + "/" + relative), stream),
                    new RuntimeXamlLoaderConfiguration { LocalAssembly = app, DesignMode = Design.IsDesignMode, UseCompiledBindingsByDefault = compiledBindings });
                return loaded switch
                {
                    Control control => control,
                    // Resources and styles: shown on their Design.PreviewWith control, as the previewer shows them.
                    ResourceDictionary dictionary when Design.GetPreviewWith(dictionary) is { } preview
                        => With(preview, c => c.Resources.MergedDictionaries.Add(dictionary)),
                    Avalonia.Styling.Styles styles when Design.GetPreviewWith((Avalonia.Styling.IStyle)styles) is { } preview => With(preview, c => c.Styles.Add(styles)),
                    Avalonia.Styling.Style style when Design.GetPreviewWith((Avalonia.Styling.IStyle)style) is { } preview => With(preview, c => c.Styles.Add(style)),
                    ResourceDictionary or Avalonia.Styling.IStyle => throw new PreviewException(
                        relative + " has resources or styles: give it a Design.PreviewWith control to show them on"),
                    _ => throw new PreviewException(relative + " isn't a control (" + loaded?.GetType().Name + ")"),
                };
            },
        };
    }

    static Control With(Control control, Action<Control> add)
    {
        add(control);
        return control;
    }

    static string Safe(string name) => string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
}

// The window's visual tree as text: each element's type, name, place and size in the window, and its text; texts cut
// short (an ellipsis shown) and texts outside the window are marked and counted.
sealed class Outline
{
    readonly StringBuilder text = new();
    readonly Window window;
    public int Trimmed;
    public int Outside;
    public int Overflowing;
    public int Cut;

    public Outline(Window window)
    {
        this.window = window;
        text.AppendLine($"# {window.Content?.GetType().FullName} in a {Num(window.Bounds.Width)}x{Num(window.Bounds.Height)} window");
        text.AppendLine("# type #name [x,y widthxheight] \"text\"  (marks: cut-short, overflows, outside-window, clipped, hidden)");
        if (window.Content is Visual root)
            Add(root, 0);
    }

    public string Text => text.ToString();

    void Add(Visual visual, int depth)
    {
        var line = new StringBuilder(new string(' ', depth * 2));
        line.Append(visual.GetType().Name);
        if (visual is Control { Name: { Length: > 0 } name })
            line.Append(" #").Append(name);
        Point? at = visual.TranslatePoint(new Point(0, 0), window);
        Rect bounds = at.HasValue ? new Rect(at.Value, visual.Bounds.Size) : new Rect(visual.Bounds.Size);
        line.Append($" [{Num(bounds.X)},{Num(bounds.Y)} {Num(bounds.Width)}x{Num(bounds.Height)}]");
        string shown = TextOf(visual);
        if (shown != null)
        {
            line.Append(" \"").Append(shown.Replace("\n", "\\n")).Append('"');
            if (visual is TextBlock block && block.TextLayout?.TextLines.Any(l => l.HasCollapsed) == true)
            {
                line.Append("  cut-short");
                Trimmed++;
            }
            else if (visual is TextBlock wide && wide.TextLayout != null && wide.TextLayout.Width > wide.Bounds.Width + 0.5)
            {
                // Wider than its place, neither wrapped nor cut short: what doesn't fit isn't seen.
                line.Append("  overflows");
                Overflowing++;
            }
            if (visual.IsEffectivelyVisible && bounds.Width > 0 && !new Rect(window.Bounds.Size).Contains(bounds) && !Clipped(visual))
            {
                line.Append("  outside-window");
                Outside++;
            }
        }
        // Grown or moved by a transform of its own (the kit's selected tile) past what clips it: a part isn't drawn.
        if (visual.IsEffectivelyVisible && visual.RenderTransform is { } transform && (transform.Value.M11 > 1.001 || transform.Value.M22 > 1.001)
            && visual.TransformToVisual(window) is { } toWindow)
        {
            Rect drawn = new Rect(visual.Bounds.Size).TransformToAABB(toWindow);
            Rect? clip = ClipOf(visual);
            if (clip is { } c && drawn.Intersects(c) && !c.Inflate(0.5).Contains(drawn))
            {
                line.Append($"  clipped (drawn [{Num(drawn.X)},{Num(drawn.Y)} {Num(drawn.Width)}x{Num(drawn.Height)}], " +
                            $"clip [{Num(c.X)},{Num(c.Y)} {Num(c.Width)}x{Num(c.Height)}])");
                Cut++;
            }
        }
        if (!visual.IsVisible)
        {
            line.Append("  hidden");
            text.AppendLine(line.ToString());
            return;
        }
        text.AppendLine(line.ToString());
        foreach (Visual child in visual.GetVisualChildren())
            Add(child, depth + 1);
    }

    // What the ancestors' clips leave of the window: ClipToBounds and Clip geometries, in the window's coordinates.
    Rect? ClipOf(Visual visual)
    {
        Rect? clip = null;
        for (Visual v = visual.GetVisualParent(); v != null && v != window; v = v.GetVisualParent())
        {
            if (v.TransformToVisual(window) is not { } toWindow)
                continue;
            Rect? own = null;
            if (v.ClipToBounds)
                own = new Rect(v.Bounds.Size).TransformToAABB(toWindow);
            if (v.Clip is { } geometry)
            {
                Rect g = geometry.Bounds.TransformToAABB(toWindow);
                own = own is { } o ? o.Intersect(g) : g;
            }
            if (own is { } r)
                clip = clip is { } c ? c.Intersect(r) : r;
        }
        return clip;
    }

    // Inside something that clips it (a scrolled list, say), being outside the window is the list's business.
    bool Clipped(Visual visual)
    {
        for (Visual v = visual.GetVisualParent(); v != null && v != window; v = v.GetVisualParent())
        {
            if (v.ClipToBounds && v is not Avalonia.Controls.Presenters.ContentPresenter)
                return true;
        }
        return false;
    }

    static string TextOf(Visual visual)
    {
        if (visual is TextBlock block)
            return block.Text ?? block.Inlines?.Text;
        // Controls of their own with a Text (the kit's TextLabel, say).
        PropertyInfo property = visual.GetType().GetProperty("Text", BindingFlags.Public | BindingFlags.Instance);
        return property != null && property.PropertyType == typeof(string) && property.GetIndexParameters().Length == 0
            ? property.GetValue(visual) as string
            : null;
    }

    static string Num(double value) => Math.Round(value).ToString(CultureInfo.InvariantCulture);
}
