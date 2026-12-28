# XAML or code

An app's views can be laid out in XAML, as Avalonia apps usually are, or built in code. Both work with the kit; the
samples have both ([Samples](samples.md)). This page says how each is built and what each costs at the start.

## Laid out in code

[`samples/ui/HelloApp`](../samples/ui/HelloApp) and the other code-only samples split a view into two halves of a
`partial class`, as a XAML view and its code-behind are:

- `MainView.Layout.cs`: the elements, the ones the code needs as fields, and `InitializeLayout()`, which builds the
  tree and sets `Content`. It's what the `.axaml` file would hold.
- `MainView.cs`: what the view does: its items, its events, its state. The constructor calls `InitializeLayout()`
  where a XAML view calls `InitializeComponent()`.

Nothing is made at run time but the controls themselves: the constructors and property setters the layout calls.
Silverdash360's pages are built this way, from what were Silverlight XAML pages, for the start (below).

Keep lambdas out of the layout half in an app compiled ahead of time from a profile ([Ahead of time](aot.md)): the
compiler names a lambda after the method it's in and that method's place in the class, so moving one between the halves
renames it, and the profile no longer lists it.

## Laid out in XAML

[`samples/xaml/HelloXaml`](../samples/xaml/HelloXaml) is HelloApp with its view in `MainView.axaml`, and
[`samples/xaml/BindingXaml`](../samples/xaml/BindingXaml) a XAML view bound to a view model, with styles and resources,
and [`samples/xaml/WeatherApp`](../samples/xaml/WeatherApp) a whole app in XAML: lists from data templates, vector
icons, styles picked by bound classes ([Samples](samples.md#weatherapp)).
The project needs nothing more than any app:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <AvaloniaUseCompiledBindingsByDefault>true</AvaloniaUseCompiledBindingsByDefault>
  </PropertyGroup>
  <Import Project="..\..\..\msbuild\Adk360.targets" />
</Project>
```

The Avalonia package that `Adk360.targets` brings takes every `*.axaml` as an `AvaloniaResource` and compiles it when
the app builds:

- **The XAML compiler** (Avalonia's XamlIl) rewrites the app's assembly after the C# compiler: each XAML file becomes
  a method, `!XamlIlPopulate`, that makes the elements and sets their properties in IL, with a little context the
  markup extensions use (`CompiledAvaloniaXaml.XamlIlContext`). HelloXaml's assembly is 23 KB where HelloApp's is
  11 KB. Nothing is parsed on the console.
- **The source generator** writes `InitializeComponent()` and a field for each `x:Name`, so the code-behind uses
  `Tiles` and `Status` as HelloApp uses its fields.
- **Compiled bindings** (`x:DataType`, and `AvaloniaUseCompiledBindingsByDefault`) are checked at build time and read
  the view model's properties through generated code, without reflection.

The kit's controls are used in XAML like Avalonia's, with an `xmlns` for their namespace:

```xml
xmlns:adk="clr-namespace:Adk360.Controls;assembly=Adk360.Controls"
...
<adk:TileGrid x:Name="Tiles" TileWidth="200" TileHeight="200" Lines="1" Direction="Horizontal">
  <adk:TileGrid.TileTemplate>
    <local:ColourTiles />
  </adk:TileGrid.TileTemplate>
</adk:TileGrid>
```

A grid scrolling sideways is as tall as its lines of tiles (`Lines` times `TileHeight`, with `Spacing` between) unless
it's given a `Height`, so this one shows in a `StackPanel` as it is; across, it takes the width it's given.

`App.axaml` adds the theme as `<adk:XboxTheme />` in `Application.Styles`. Under `XboxTheme` a XAML view has the same
rule as one built in code: `ItemsControl` shows its items, laid out by its `ItemsPanel`, so lists bound to data work;
Avalonia's own `Button`, `CheckBox`, `Slider`, `ListBox`, `ComboBox`, `TabControl`, `TextBox` and some more have the kit's
look and work with a controller, and the others take `SimpleTheme`'s template by themselves
([Avalonia's own controls](controls.md#avalonias-own-controls)). In 1.3.1 and before none of them has a template: they
draw nothing, and an app that wants them adds `SimpleTheme` ([Getting started](getting-started.md#your-own-app)).
Text is `Palette.Text`, white, unless an element or a style gives it a colour: the window's `Foreground` is set by the
theme and inherited, so a plain `<TextBlock Text="Hello" />` shows on the black window.

`Avalonia.Markup.Xaml.dll`, which compiled XAML calls into, is in every app's package already.

**Previews.** Avalonia's XAML previewer (the VS Code and Visual Studio extensions) shows a view while it's written.
It finds the project as the first `.csproj` above the `.axaml` file, and makes the view with a constructor without
parameters, in design mode. `adk360-preview` draws the same views from the command line, with an outline of each
element's place and text ([Previewing layouts](preview.md)). Both set `Design.IsDesignMode`, so a view can show sample
content in place of what it fetches. A view with a static `BuildAvaloniaApp()` beside its `Main` is set up from it by
both; without one, they set up the app's `Application` class.

## What each costs at the start

HelloApp and HelloXaml show the same view, with the same splash screen. Both ran on the devkit (2026-12-08), three
runs each, one after the other in the same session, timed by the kit's `startup:` marks from the host's `main`.
HelloXaml adds marks around loading `App.axaml` and around `InitializeComponent`.

Compiled ahead of time (`-p:Adk360Aot=true`, the default assemblies, no profile):

| step | HelloApp (code) | HelloXaml (XAML) |
|---|---|---|
| `XboxApp.Run` to Avalonia set up | 1.12 s | 1.12 s, of which `App.axaml` (the theme with it) 0.21 s |
| to the view made | 0.27 s | 0.28 s, of which `InitializeComponent` 0.11 s |
| to the window shown | 0.83 s | 0.82 s |
| to the first frame presented | 0.38 s | 0.38 s |
| **`main` to the first frame presented** | **3.025–3.026 s** | **3.013–3.014 s** |

With `Avalonia.Markup.Xaml` and `Avalonia.Markup` compiled too (`aot-assemblies.txt`), HelloXaml took 3.049–3.051 s:
the larger images cost more to load than the loader's code saved, so they're best left to the JIT.

With the JIT:

| step | HelloApp (code) | HelloXaml (XAML) |
|---|---|---|
| `XboxApp.Run` to Avalonia set up | 2.64 s | 2.66 s, of which `App.axaml` 0.48 s |
| to the view made | 0.90 s | 0.93 s, of which `InitializeComponent` 0.29 s |
| to the window shown | 3.10 s | 3.10 s |
| to the first frame presented | 3.01 s | 3.02 s |
| **`main` to the first frame presented** | **10.40–10.41 s** | **10.45–10.47 s** |

So for a view this size, compiled XAML costs nothing measurable ahead of time and about 0.05 s with the JIT. It isn't
the XAML Silverlight had: Silverlight parsed its XAML on the console as a page loaded, which is why Silverdash360's
pages were moved into code; Avalonia's is compiled to IL before the app ships. What a view costs is mostly its
elements, how many there are and what laying them out takes, and that is the same either way.

These are two small views. A large view in XAML hasn't been measured against the same view in code on the console:
measure before moving a view on a start that counts (Silverdash360's hub is one), with the marks above
(`XboxApp.Mark`) and [Console runs](console-runs.md#startup-2026-12-07)'s method.

## Which to use

- **XAML** for views that are mostly layout, with styles, resources and bindings to a view model: they're shorter and
  read as the screen looks, the compiler checks names and bindings, and the start costs the same.
- **Code** for views built from data or changed a lot at run time (a hub's sections, tiles made by a template), and
  where everything a frame does should be in plain sight, as in Silverdash360. Keep the layout in its own
  `.Layout.cs`, so it reads like the XAML it stands for.
- Both in one app is fine: a XAML page can hold controls made in code, and the kit's controls are used in XAML like
  any other.
