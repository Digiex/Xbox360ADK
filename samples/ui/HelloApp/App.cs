// HelloApp: the smallest ADK app. A heading, a row of tiles the controller moves through, and a line saying what the
// controller last did. A picks a tile; BACK and START held together for a second end the app (XboxApp.Run's chord).
//
// The view is MainView.cs, its layout MainView.Layout.cs.
//
// An argument, a number of seconds, ends it after that long by itself, for a test run (tools\Build-XboxApp.ps1
// -Arguments 30, then tools\Run-OnDevkit.ps1).
using System;
using System.Globalization;
using Adk360.Controls;
using Adk360.Platform;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace HelloApp;

public class App : Application
{
    // The kit's theme: the app draws its own controls, and it starts sooner than with SimpleTheme (docs\getting-started.md).
    public override void Initialize() => Styles.Add(new XboxTheme());
}

// A tile: a coloured square with its number.
sealed class ColourTiles : ITileTemplate
{
    static readonly IBrush Selected = new SolidColorBrush(Color.FromRgb(0x10, 0x7C, 0x10));

    public Control Create(object item)
    {
        int n = (int)item;
        return new Border
        {
            Background = new SolidColorBrush(new HsvColor(1, n * 37 % 360, 0.55, 0.75).ToRgb()),
            BorderBrush = Brushes.Transparent,
            BorderThickness = new Thickness(6),
            Child = new TextBlock
            {
                Text = (n + 1).ToString(CultureInfo.InvariantCulture),
                FontSize = 40,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
    }

    public void SetSelected(Control tile, bool selected, bool focused) =>
        ((Border)tile).BorderBrush = selected && focused ? Selected : Brushes.Transparent;
}

public static class Program
{
    public static int Main(string[] args)
    {
        double seconds = args.Length > 0 ? double.Parse(args[0], CultureInfo.InvariantCulture) : 0;
        // The splash (SplashScreenImage.png) stays up until MainView is ready, not just until the first frame.
        SplashScreen.Hold(maxSeconds: 60);
        return XboxApp.Run<App>(() => new MainView(seconds));
    }
}
