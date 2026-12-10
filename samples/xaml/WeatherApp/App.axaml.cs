// WeatherApp: the weather in a few cities, from the web, in a XAML view. OpenMeteo.cs fetches a forecast, Forecast.cs
// makes it into a view model, and MainView.axaml shows it through compiled bindings: the weather now, the next 24
// hours, the week, and a sky that follows the weather and the time of day. LB and RB go through the cities, A fetches
// again, Y finds another city with the console's keyboard.
//
// An argument, a number of seconds, runs a short check instead, logs PASS or FAIL for each step, and ends.
using System;
using System.Globalization;
using System.Threading.Tasks;
using Adk360.Input;
using Adk360.Platform;
using Avalonia;
using Avalonia.Data.Converters;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;

namespace WeatherApp;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);
}

public static class Program
{
    public static int Main(string[] args)
    {
        double seconds = args.Length > 0 ? double.Parse(args[0], CultureInfo.InvariantCulture) : 0;
        return XboxApp.Run<App>(() => new MainView(seconds));
    }
}

/// <summary>An icon's name (Sky.Icon) to its drawing in Icons.axaml.</summary>
public sealed class IconConverter : IValueConverter
{
    public static readonly IconConverter Instance = new();

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is string name && Application.Current.TryGetResource("Icon." + name, null, out object icon) ? icon : null;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

// The check an argument asks for: steps logged PASS or FAIL, the controller's presses raised in code.
static class Checks
{
    static int passed, run;

    public static void Check(string what, bool ok, string detail = "")
    {
        run++;
        passed += ok ? 1 : 0;
        Console.WriteLine($"WeatherApp: {(ok ? "PASS" : "FAIL")} {what}{(detail.Length > 0 ? ": " + detail : "")}");
    }

    public static void Press(GamePadButton button) =>
        GamePadInput.Target(XboxApp.Window)?.RaiseEvent(new GamePadButtonEventArgs(GamePad.ButtonDownEvent, button, false));

    public static Task Wait(double ms)
    {
        var done = new TaskCompletionSource();
        DispatcherTimer.RunOnce(() => done.SetResult(), TimeSpan.FromMilliseconds(ms));
        return done.Task;
    }

    /// <summary>Waits, up to a time, for something to come true; true if it did.</summary>
    public static async Task<bool> Until(Func<bool> condition, double ms)
    {
        var start = DateTime.UtcNow;
        while (!condition())
        {
            if ((DateTime.UtcNow - start).TotalMilliseconds > ms)
                return false;
            await Wait(100);
        }
        return true;
    }

    public static void Run(double seconds, Func<Task> steps)
    {
        Dispatcher.UIThread.Post(async () =>
        {
            var start = DateTime.UtcNow;
            try
            {
                await Wait(1000);
                await steps();
            }
            catch (Exception e)
            {
                Check("the check ran", false, e.ToString());
            }
            Console.WriteLine($"WeatherApp: {passed} of {run} passed; {XboxApp.Frames} frames, {XboxApp.Presented} presented");
            double left = seconds * 1000 - (DateTime.UtcNow - start).TotalMilliseconds;
            if (left > 0)
                await Wait(left);
            XboxApp.Exit(passed == run ? 0 : 1);
        }, DispatcherPriority.Background);
    }
}
