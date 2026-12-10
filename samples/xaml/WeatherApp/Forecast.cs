// The view models: what the view shows, as text and flags ready to bind. Forecast is one report made readable; it never
// changes, so it needs no change notifications. WeatherModel is the page: the cities, the forecast shown, and what's
// happening, raising PropertyChanged so the bindings follow. Nothing here knows about the view.
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using Avalonia;

namespace WeatherApp;

/// <summary>The weather codes Open-Meteo sends (WMO's), as a few kinds of sky, an icon and words.</summary>
public static class Sky
{
    /// <summary>The icon's name: a resource in Icons.axaml is "Icon." and this.</summary>
    public static string Icon(int code, bool isDay) => code switch
    {
        0 => isDay ? "Clear" : "ClearNight",
        1 or 2 => isDay ? "PartlyCloudy" : "PartlyCloudyNight",
        3 => "Cloudy",
        45 or 48 => "Fog",
        >= 51 and <= 57 => "Drizzle",
        (>= 61 and <= 67) or (>= 80 and <= 82) => "Rain",
        (>= 71 and <= 77) or 85 or 86 => "Snow",
        >= 95 => "Thunder",
        _ => "Cloudy",
    };

    public static string Words(int code) => code switch
    {
        0 => "Clear",
        1 => "Mainly clear",
        2 => "Partly cloudy",
        3 => "Overcast",
        45 or 48 => "Fog",
        51 or 53 or 55 => "Drizzle",
        56 or 57 => "Freezing drizzle",
        61 => "Light rain",
        63 => "Rain",
        65 => "Heavy rain",
        66 or 67 => "Freezing rain",
        71 => "Light snow",
        73 => "Snow",
        75 => "Heavy snow",
        77 => "Snow grains",
        80 or 81 => "Rain showers",
        82 => "Heavy showers",
        85 or 86 => "Snow showers",
        95 => "Thunderstorm",
        96 or 99 => "Thunderstorm with hail",
        _ => "Unknown",
    };

    /// <summary>Whether the sky is grey: the background is then too.</summary>
    public static bool IsGrey(int code) => code >= 3;
}

/// <summary>One hour in the strip.</summary>
public sealed record Hour(string Time, string Icon, string Temperature, string Rain, bool IsWet);

/// <summary>One day in the week: its range bar sits where its low and high fall in the week's range.</summary>
public sealed record Day(string Name, string Icon, string High, string Low, string Rain, bool IsWet, Thickness BarMargin,
    double BarWidth);

public sealed class Forecast
{
    /// <summary>The width of a day's range track, in the view's units.</summary>
    public const double Track = 120;

    static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public Forecast(Report r)
    {
        City = r.City.Name;
        Country = r.City.Country;
        LocalTime = r.LocalTime.ToString("dddd HH:mm", Invariant);
        Temperature = Degrees(r.Now.Temperature);
        Words = Sky.Words(r.Now.Code);
        Icon = Sky.Icon(r.Now.Code, r.Now.IsDay);
        IsNight = !r.Now.IsDay;
        IsGrey = Sky.IsGrey(r.Now.Code);
        FeelsLike = "Feels like " + Degrees(r.FeelsLike);
        DayReading today = r.Days.FirstOrDefault();
        HighLow = today is null ? "" : $"H {Degrees(today.High)}   L {Degrees(today.Low)}";
        Humidity = r.Humidity + "%";
        Wind = $"{Math.Round(r.Wind)} km/h {Compass(r.WindDirection)}";
        Rain = r.Now.RainChance + "%";
        Sunrise = today?.Sunrise.ToString("HH:mm", Invariant) ?? "";
        Sunset = today?.Sunset.ToString("HH:mm", Invariant) ?? "";

        // Every third hour: eight in the strip, the first "Now".
        Hours = r.Hours.Where((_, i) => i % 3 == 0).Select((h, i) => new Hour(
            i == 0 ? "Now" : h.Time.ToString("HH:mm", Invariant), Sky.Icon(h.Code, h.IsDay), Degrees(h.Temperature),
            h.RainChance + "%", h.RainChance >= 30)).ToArray();

        double low = r.Days.Count > 0 ? r.Days.Min(d => d.Low) : 0;
        double span = Math.Max(1, (r.Days.Count > 0 ? r.Days.Max(d => d.High) : 1) - low);
        Days = r.Days.Select((d, i) =>
        {
            double left = Track * (d.Low - low) / span;
            double width = Math.Max(8, Track * (d.High - d.Low) / span);
            return new Day(i == 0 ? "Today" : d.Date.ToString("ddd", Invariant), Sky.Icon(d.Code, true), Degrees(d.High),
                Degrees(d.Low), d.RainChance + "%", d.RainChance >= 30, new Thickness(Math.Min(left, Track - width), 0, 0, 0),
                width);
        }).ToArray();
    }

    public string City { get; }
    public string Country { get; }
    public string LocalTime { get; }
    public string Temperature { get; }
    public string Words { get; }
    public string Icon { get; }
    public bool IsNight { get; }
    public bool IsGrey { get; }
    public string FeelsLike { get; }
    public string HighLow { get; }
    public string Humidity { get; }
    public string Wind { get; }
    public string Rain { get; }
    public string Sunrise { get; }
    public string Sunset { get; }
    public IReadOnlyList<Hour> Hours { get; }
    public IReadOnlyList<Day> Days { get; }

    static string Degrees(double celsius) => (int)Math.Round(celsius, MidpointRounding.AwayFromZero) + "°";

    static string Compass(double degrees) =>
        new[] { "N", "NE", "E", "SE", "S", "SW", "W", "NW" }[(int)Math.Round(((degrees % 360) + 360) % 360 / 45) % 8];
}

/// <summary>A city's dot under the header: lit for the one shown.</summary>
public sealed class CityDot(City city) : INotifyPropertyChanged
{
    bool current;

    public event PropertyChangedEventHandler PropertyChanged;

    public City City { get; } = city;

    public bool IsCurrent
    {
        get => current;
        set
        {
            if (current == value)
                return;
            current = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsCurrent)));
        }
    }
}

public sealed class WeatherModel : INotifyPropertyChanged
{
    Forecast forecast;
    string status = "";
    bool busy;
    int index;

    public WeatherModel(IEnumerable<City> cities)
    {
        Cities = new ObservableCollection<CityDot>(cities.Select(c => new CityDot(c)));
        Cities[0].IsCurrent = true;
    }

    public event PropertyChangedEventHandler PropertyChanged;

    public ObservableCollection<CityDot> Cities { get; }

    public City City => Cities[index].City;

    public int Index
    {
        get => index;
        set
        {
            value = ((value % Cities.Count) + Cities.Count) % Cities.Count;
            if (index == value)
                return;
            Cities[index].IsCurrent = false;
            index = value;
            Cities[index].IsCurrent = true;
            Changed(nameof(Index));
            Changed(nameof(City));
        }
    }

    /// <summary>The forecast shown; null until the first one comes.</summary>
    public Forecast Forecast
    {
        get => forecast;
        set
        {
            if (Set(ref forecast, value))
            {
                Changed(nameof(HasForecast));
                Changed(nameof(ShowsMessage));
                Changed(nameof(IsNight));
                Changed(nameof(IsGrey));
                Changed(nameof(LocalTime));
            }
        }
    }

    public bool HasForecast => forecast != null;

    // What the sky and the header need of the forecast, there before it comes too.
    public bool IsNight => forecast?.IsNight ?? false;
    public bool IsGrey => forecast?.IsGrey ?? false;
    public string LocalTime => forecast is null ? "" : "  ·  " + forecast.LocalTime;

    /// <summary>What's happening, such as "Fetching…" or why a fetch failed; empty when there's nothing to say.</summary>
    public string Status
    {
        get => status;
        set
        {
            if (Set(ref status, value))
                Changed(nameof(ShowsMessage));
        }
    }

    /// <summary>The big message in the middle: shown while there's no forecast to show.</summary>
    public bool ShowsMessage => forecast is null && status.Length > 0;

    public bool IsBusy
    {
        get => busy;
        set => Set(ref busy, value);
    }

    /// <summary>Adds a city found by name, or goes to it if it's there, and makes it the one shown.</summary>
    public void Go(City city)
    {
        int at = Cities.Select(d => d.City).ToList().FindIndex(c => c.Name == city.Name && c.Country == city.Country);
        if (at < 0)
        {
            Cities.Add(new CityDot(city));
            at = Cities.Count - 1;
        }
        Index = at;
    }

    bool Set<T>(ref T field, T value, [CallerMemberName] string name = null)
    {
        if (Equals(field, value))
            return false;
        field = value;
        Changed(name);
        return true;
    }

    void Changed(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
