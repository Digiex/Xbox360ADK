// WeatherApp's view: the code behind MainView.axaml. It makes the model, sets it as the DataContext the bindings read,
// and turns the controller's buttons into the model's changes: LB and RB (or the D-pad) go through the cities, A
// fetches again, Y finds a city by name. Each city's forecast is kept for ten minutes, so going back to one shows it
// at once.
using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Adk360.Controls;
using Adk360.Input;
using Adk360.Platform;
using Avalonia.Controls;
using Avalonia.Threading;

namespace WeatherApp;

public sealed partial class MainView : UserControl
{
    static readonly City[] Cities =
    {
        new("Tokyo", "Japan", 35.6895, 139.6917),
        new("New York", "United States", 40.7143, -74.006),
        new("London", "United Kingdom", 51.5085, -0.1257),
        new("Sydney", "Australia", -33.8679, 151.2073),
        new("Reykjavík", "Iceland", 64.1355, -21.8954),
        new("Cairo", "Egypt", 30.0626, 31.2497),
        new("Rio de Janeiro", "Brazil", -22.9064, -43.1822),
        new("Vancouver", "Canada", 49.2497, -123.1193),
    };

    static readonly TimeSpan KeptFor = TimeSpan.FromMinutes(10);

    readonly WeatherModel model = new(Cities);
    readonly Dictionary<City, (Forecast Forecast, DateTime At)> kept = new();
    CancellationTokenSource fetching;
    bool finding;

    public MainView() : this(0)
    {
    }

    public MainView(double seconds)
    {
        InitializeComponent();
        DataContext = model;
        AddHandler(GamePad.ButtonDownEvent, (object _, GamePadButtonEventArgs e) =>
        {
            switch (e.Button)
            {
                case GamePadButton.LeftShoulder or GamePadButton.DPadLeft: Show(model.Index - 1); break;
                case GamePadButton.RightShoulder or GamePadButton.DPadRight: Show(model.Index + 1); break;
                case GamePadButton.A: _ = Fetch(); break;
                case GamePadButton.Y: _ = Find(); break;
                default: return;
            }
            e.Handled = true;
        });
        Focusable = true;
        FocusHelper.Focus(this);

        // In the XAML previewer and adk360-preview: the known answer, as if fetched for the first city, and no fetch.
        if (Design.IsDesignMode)
            model.Forecast = new Forecast(OpenMeteo.Parse(model.City, JsonDocument.Parse(KnownAnswer).RootElement));
        else if (seconds > 0)
            Checks.Run(seconds, Check);
        else
            _ = Fetch();
    }

    /// <summary>Goes to a city: its kept forecast at once, if there is one, and a fresh one if that's old.</summary>
    void Show(int index)
    {
        model.Index = index;
        bool fresh = kept.TryGetValue(model.City, out var k) && DateTime.UtcNow - k.At < KeptFor;
        model.Forecast = k.Forecast;
        model.Status = "";
        FadeIn();
        if (!fresh)
            _ = Fetch();
    }

    /// <summary>Fetches the city's forecast; a fetch for a city left meanwhile is dropped.</summary>
    async Task Fetch()
    {
        fetching?.Cancel();
        var mine = fetching = new CancellationTokenSource();
        City city = model.City;
        model.IsBusy = true;
        model.Status = model.HasForecast ? "Updating…" : $"Fetching the weather for {city.Name}…";
        try
        {
            Report report = await OpenMeteo.ForecastAsync(city, mine.Token);
            var forecast = new Forecast(report);
            kept[city] = (forecast, DateTime.UtcNow);
            if (mine.IsCancellationRequested || model.City != city)
                return;
            bool first = !model.HasForecast;
            model.Forecast = forecast;
            model.Status = "";
            if (first)
                FadeIn();
        }
        catch (Exception e) when (!mine.IsCancellationRequested)
        {
            model.Status = model.HasForecast
                ? "Couldn't update: A tries again."
                : $"Couldn't fetch the weather for {city.Name}: {e.GetBaseException().Message}\nA tries again.";
        }
        catch (Exception)
        {
        }
        finally
        {
            if (fetching == mine)
                model.IsBusy = false;
        }
    }

    /// <summary>Asks for a city's name on the console's keyboard, looks it up and goes to it.</summary>
    async Task Find()
    {
        if (finding || !Guide.IsAvailable)
            return;
        finding = true;
        try
        {
            string name = await Guide.ShowKeyboardAsync("Find a city", "Type the name of a city or a town.", "", 60);
            if (string.IsNullOrWhiteSpace(name))
                return;
            model.Status = $"Looking for {name}…";
            City city = await OpenMeteo.FindAsync(name);
            if (city is null)
            {
                model.Status = $"No place called \"{name}\" was found.";
                return;
            }
            model.Go(city);
            Show(model.Index);
        }
        catch (Exception e)
        {
            model.Status = "Couldn't look it up: " + e.GetBaseException().Message;
        }
        finally
        {
            finding = false;
        }
    }

    void FadeIn()
    {
        ForecastPanel.Opacity = 0;
        Dispatcher.UIThread.Post(() => ForecastPanel.Opacity = 1, DispatcherPriority.Background);
    }

    // The check: the view model from a known answer, the icons, then a live forecast and going between cities.
    async Task Check()
    {
        var known = new Forecast(OpenMeteo.Parse(new City("Testville", "Nowhere", 0, 0), JsonDocument.Parse(KnownAnswer).RootElement));
        Checks.Check("a known answer reads", known.Temperature == "6°" && known.Words == "Drizzle" && known.Icon == "Drizzle"
            && known.IsNight && known.Wind == "8 km/h E" && known.Sunrise == "06:41",
            $"{known.Temperature} {known.Words} {known.Icon} {known.Wind} {known.Sunrise}");
        Checks.Check("its hours and days", known.Hours.Count == 2 && known.Hours[0].Time == "Now"
            && known.Hours[1].Time == "02:00" && known.Days.Count == 3 && known.Days[0].Name == "Today"
            && known.Days[1].Name == "Fri", $"{known.Hours.Count} hours, {known.Days.Count} days");
        // The week runs 2° to 14°: Friday's 8° to 14° starts halfway along and runs to the end.
        Checks.Check("a day's bar sits on the week's range", Math.Abs(known.Days[1].BarMargin.Left - Forecast.Track / 2) < 0.01
            && Math.Abs(known.Days[1].BarWidth - Forecast.Track / 2) < 0.01, $"{known.Days[1].BarMargin.Left} {known.Days[1].BarWidth}");
        string[] icons = { "Clear", "ClearNight", "PartlyCloudy", "PartlyCloudyNight", "Cloudy", "Fog", "Drizzle", "Rain", "Snow", "Thunder" };
        Checks.Check("every icon is in Icons.axaml", Array.TrueForAll(icons, i => IconConverter.Instance.Convert(i, null, null, null) != null));

        _ = Fetch();
        bool came = await Checks.Until(() => model.HasForecast, 25000);
        Checks.Check("the first city's forecast came", came, came ? $"{model.Forecast.Temperature} {model.Forecast.Words}" : model.Status);
        if (!came)
            return;
        await Checks.Wait(300);
        Checks.Check("the view shows it", CityText.Text == Cities[0].Name && TemperatureText.Text == model.Forecast.Temperature
            && NowIcon.Source != null, $"{CityText.Text} {TemperatureText.Text}");
        // Laid out too: an ItemsControl with no template (XboxTheme gives it one) counts its items but draws none.
        Checks.Check("eight hours and seven days, drawn", HourList.ItemCount == 8 && DayList.ItemCount == 7
            && HourList.Bounds.Height > 50 && DayList.Bounds.Height > 300,
            $"{HourList.ItemCount} hours, {DayList.ItemCount} days, {HourList.Bounds.Height} and {DayList.Bounds.Height} high");

        Checks.Press(GamePadButton.RightShoulder);
        bool next = await Checks.Until(() => model.Forecast?.City == Cities[1].Name, 25000);
        Checks.Check("RB goes to the next city and fetches it", next && CityText.Text == Cities[1].Name, CityText.Text);

        Checks.Press(GamePadButton.LeftShoulder);
        await Checks.Wait(100);
        Checks.Check("LB goes back, to the forecast kept", model.Forecast?.City == Cities[0].Name && !model.IsBusy, CityText.Text);

        Checks.Press(GamePadButton.LeftShoulder);
        await Checks.Wait(100);
        Checks.Check("LB from the first goes round to the last", model.Index == Cities.Length - 1 && CityText.Text == Cities[^1].Name,
            CityText.Text);

        // What Y does after the keyboard: look the name up, add the city and go to it.
        City found = await OpenMeteo.FindAsync("Nairobi");
        Checks.Check("a city is found by name", found?.Country == "Kenya", found is null ? "none" : $"{found.Name}, {found.Country}");
        if (found is null)
            return;
        model.Go(found);
        Show(model.Index);
        bool shown = await Checks.Until(() => model.Forecast?.City == "Nairobi", 25000);
        Checks.Check("it's added and shown", shown && model.Cities.Count == Cities.Length + 1 && model.Index == Cities.Length,
            $"{model.Cities.Count} cities, {CityText.Text}");
    }

    // A forecast answer cut short: two hours of six, three days.
    const string KnownAnswer = """
        {"current":{"time":"2026-12-10T23:30","temperature_2m":6.0,"apparent_temperature":3.6,"relative_humidity_2m":95,
          "wind_speed_10m":8.2,"wind_direction_10m":95,"weather_code":53,"is_day":0},
         "hourly":{"time":["2026-12-10T23:00","2026-12-11T00:00","2026-12-11T01:00","2026-12-11T02:00","2026-12-11T03:00","2026-12-11T04:00"],
          "temperature_2m":[6.0,6.0,6.1,6.3,6.7,6.9],"weather_code":[53,51,2,3,3,3],
          "precipitation_probability":[100,100,81,55,33,null],"is_day":[0,0,0,0,0,0]},
         "daily":{"time":["2026-12-10","2026-12-11","2026-12-12"],"weather_code":[53,1,61],
          "temperature_2m_max":[9.0,14.0,10.0],"temperature_2m_min":[2.0,8.0,5.0],
          "precipitation_probability_max":[100,10,80],
          "sunrise":["2026-12-10T06:41","2026-12-11T06:42","2026-12-12T06:42"],
          "sunset":["2026-12-10T16:28","2026-12-11T16:28","2026-12-12T16:29"]}}
        """;
}
