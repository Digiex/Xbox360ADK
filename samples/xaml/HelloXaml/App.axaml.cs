// HelloXaml: HelloApp with its view in XAML. A heading, a row of tiles the controller moves through, and a line saying
// what the controller last did. The application is App.axaml, the view MainView.axaml with its code in
// MainView.axaml.cs. Both are compiled by Avalonia's XAML compiler when the app builds: at run time, loading them
// runs the code the compiler made, with no XAML parsed (docs\xaml.md).
//
// An argument, a number of seconds, ends it after that long by itself, for a test run.
using System.Globalization;
using Adk360.Platform;
using Avalonia;
using Avalonia.Markup.Xaml;

namespace HelloXaml;

public partial class App : Application
{
    public override void Initialize()
    {
        XboxApp.Mark("App.Initialize");
        AvaloniaXamlLoader.Load(this);
        XboxApp.Mark("App.axaml loaded");
    }
}

public static class Program
{
    public static int Main(string[] args)
    {
        double seconds = args.Length > 0 ? double.Parse(args[0], CultureInfo.InvariantCulture) : 0;
        // The splash (SplashScreenImage.png) stays up until MainView is ready, as in HelloApp.
        SplashScreen.Hold(maxSeconds: 60);
        return XboxApp.Run<App>(() => new MainView(seconds));
    }
}
