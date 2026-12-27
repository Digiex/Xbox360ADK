# The splash screen

As in a Silverlight app, put a `SplashScreenImage.png` beside the project. It has to be a PNG (a JPEG is refused: save it as a PNG first). It's shown from the moment
the app starts until its first frame. On a devkit, HelloApp's was up for about 15 seconds while the runtime and
Avalonia started.

- **Size:** up to 1280x720. A larger image is scaled down to fit, and a smaller one is centred on black.
- **Another file:** to use a different image, set `Adk360SplashScreen` in the project to its path.
- **How it's packaged:** the build converts the image to `splash.raw` in the package, so it can be replaced per app
  without rebuilding the host.
- **Without one:** the app gets the kit's own, "Powered by" Digiex and the Xbox 360 Homebrew ADK
  (`msbuild\DefaultSplashScreen.png`). An app made with `dotnet new xbox360app` starts with no image of its own, so
  it shows the kit's until you add one. `Adk360SplashScreen` set to `none` leaves the splash out, and the app shows
  the vulkan4xenon logo once its GPU opens.

**Keeping it up until the app is ready.** By default the splash goes as soon as the app draws its first frame. An app
with more to load can hold it, as HelloApp and HelloXaml do:

```csharp
SplashScreen.Hold();                 // in Main, before XboxApp.Run
...
SplashScreen.Dismiss();              // once the first screen has what it shows
```

- **Holding until a task ends:** `SplashScreen.Hold(LoadAsync())` dismisses the splash when the task ends.
- **A time limit:** `Hold()` dismisses it after 60 seconds, with a line in the log, in case the app never does.
  `Hold(maxSeconds: 20)` sets another limit, and `Hold(0)` holds it until `Dismiss`, however long that takes.
  `Hold(LoadAsync())` has no limit unless it's given one.
- **While it's held:** `XboxApp.Run` keeps running the app's jobs, its timers and the controllers once a vblank. It
  draws one frame of the splash's image alone at the start, while the first page is being built, and then nothing
  more (but for frames of that same image while a console notification shows). `XboxApp.FirstPresented` is raised
  for that frame, so it doesn't mean the app's own content is on screen: `SplashScreen.Dismissed` does. The mouse is
  not read until then.
- **When it goes:** the first frame after `Dismiss` replaces it. `SplashScreen.Dismissed` is raised just before.

**Fading.** The splash fades in over half a second as the app starts, as the vulkan4xenon logo does. When the app's
frames begin, it fades out over `SplashScreen.FadeOutMs`, 400 ms by default; set 0 to have it go at once.
- **How the fade-out works:** the app's first frame draws the same image over its content, centred on black as the
  console showed it, so the hand-over can't be seen. That layer then fades out on the GPU, and the app shows through.
- **When it starts:** the fade starts once that first frame is on screen, because a first frame takes a few hundred
  milliseconds to draw.
- **Notifications:** XAM's notifications ("Player1 signed in") show over the splash. Until the app's first frame,
  xsdk hands the splash to the console's swap every frame while vulkan4xenon is between submits, and XAM draws its
  notifications in those frames. A held splash is covered by the kit's own frames (`Guide.KeepsPresenting`).

HelloApp holds its splash until its view has been laid out.
