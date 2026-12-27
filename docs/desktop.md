# Running on a PC

The kit's platform and controls also run in a window on Windows, so one app can have a console build and a PC build. `XboxApp.RunDesktop` is the PC's `XboxApp.Run`: the app's content, its controls and its `GamePad` events are the same.

This is for shipping an app on a PC as well. To see a layout while writing it, use [the previewer](preview.md).

## A project for the PC

It's an ordinary .NET project that compiles the app's sources, references the kit's libraries and brings Avalonia's desktop platform. It doesn't import `Adk360.targets`, so it needs neither the console's runtime nor WSL.

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>WinExe</OutputType>
    <TargetFramework>net10.0-windows</TargetFramework>
    <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Avalonia.Desktop" Version="12.2.1" />
    <ProjectReference Include="..\Xbox360ADK\library\Adk360.Platform\Adk360.Platform.csproj" />
    <ProjectReference Include="..\Xbox360ADK\library\Adk360.Controls\Adk360.Controls.csproj" />
  </ItemGroup>
</Project>
```

```csharp
[STAThread]
static int Main() => XboxApp.RunDesktop<App>(() => new MainView(), builder => builder.UsePlatformDetect(),
    new DesktopOptions { Title = "My app" });
```

Avalonia's version is the one the kit is built against. `XboxApp.IsDesktop` says which of the two an app is running as.

## What's the same, and what isn't

- **The screen** stays 1280 by 720 (`XboxApp.Width` and `Height`), scaled to the window or, with F11 or Alt+Enter, to the whole display.
- **Controllers** come through XInput as the same `GamePad` events, up to four. They count only while the window is the active one, as XInput gives every program the same state: a game started from the app would otherwise drive the app too. `DesktopOptions.Controllers = false` reads none, for a run on Avalonia's headless platform (tests), whose window always counts as active.
- **The keyboard** types where the focused control takes text, and otherwise acts as the controller's buttons, with the keys a USB keyboard has on the console ([Input](input.md)). A `ButtonLegend` shows the keys once one is used, from the start on a PC.
- **The mouse** works in the kit's controls: pointing at a tile selects it, a click is A, the wheel moves, a hub's section names are clicked, and the right button or a mouse's Back button is B anywhere, except where a grid's page takes the right button on a tile for the tile's menu (`TileGrid.ItemMenu`). The [console](input.md#the-mouse) has the same.
- **The Guide**: messages show in the app, as `OverlayDialog` does. For text, set `Guide.DesktopKeyboard = OverlayKeyboard.ShowAsync`, an on-screen keyboard with small letters, capitals and symbols that a real one types into. `Guide.ShowNotification` shows nothing and returns false.
- **The language**: `ConsoleLanguage` gives Windows' display language and region ([The console's language](getting-started.md#the-consoles-language)). What Windows shows comes first, whatever the region.
- **`XboxApp.Restart`** starts the program again in a new process, with the same arguments.
- **HTTPS** trusts what Windows trusts: `ssl\cert.pem` is the console's. `ConsoleClock` never sets the PC's clock.
- **Media, sounds and native images** are the console's. Nothing plays on a PC through the kit.
