// The weather service: Open-Meteo (open-meteo.com), free for non-commercial use with no key, its data under CC BY 4.0
// (the view credits it). Plain HTTP, so no certificate authorities are needed on the console. The answers are read
// with JsonDocument, which needs no reflection, into the plain records below; Forecast.cs turns them into what the
// view shows.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace WeatherApp;

/// <summary>A place to show the weather for.</summary>
public sealed record City(string Name, string Country, double Latitude, double Longitude);

/// <summary>The weather now, one hour, or one day: what Open-Meteo sends, in its units (°C, km/h, %).</summary>
public sealed record Reading(DateTime Time, int Code, bool IsDay, double Temperature, int RainChance);

public sealed record DayReading(DateTime Date, int Code, double High, double Low, int RainChance, DateTime Sunrise,
    DateTime Sunset);

public sealed record Report(City City, DateTime LocalTime, Reading Now, double FeelsLike, int Humidity, double Wind,
    double WindDirection, IReadOnlyList<Reading> Hours, IReadOnlyList<DayReading> Days);

public static class OpenMeteo
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

    /// <summary>The weather now, the next 24 hours and the next 7 days at a place, in the place's own time.</summary>
    public static async Task<Report> ForecastAsync(City city, CancellationToken cancel = default)
    {
        string address = FormattableString.Invariant(
            $"http://api.open-meteo.com/v1/forecast?latitude={city.Latitude:0.####}&longitude={city.Longitude:0.####}") +
            "&current=temperature_2m,apparent_temperature,relative_humidity_2m,wind_speed_10m,wind_direction_10m,weather_code,is_day" +
            "&hourly=temperature_2m,weather_code,precipitation_probability,is_day&forecast_hours=24" +
            "&daily=weather_code,temperature_2m_max,temperature_2m_min,precipitation_probability_max,sunrise,sunset" +
            "&forecast_days=7&timezone=auto";
        using JsonDocument json = await GetAsync(address, cancel);
        return Parse(city, json.RootElement);
    }

    /// <summary>The best match for a place's name, or null when there's none.</summary>
    public static async Task<City> FindAsync(string name, CancellationToken cancel = default)
    {
        string address = "http://geocoding-api.open-meteo.com/v1/search?count=1&format=json&name=" +
            Uri.EscapeDataString(name.Trim());
        using JsonDocument json = await GetAsync(address, cancel);
        if (!json.RootElement.TryGetProperty("results", out JsonElement results) || results.GetArrayLength() == 0)
            return null;
        JsonElement place = results[0];
        return new City(place.GetProperty("name").GetString(),
            place.TryGetProperty("country", out JsonElement country) ? country.GetString() : "",
            place.GetProperty("latitude").GetDouble(), place.GetProperty("longitude").GetDouble());
    }

    static async Task<JsonDocument> GetAsync(string address, CancellationToken cancel)
    {
        using HttpResponseMessage response = await Http.GetAsync(address, cancel);
        response.EnsureSuccessStatusCode();
        await using var body = await response.Content.ReadAsStreamAsync(cancel);
        return await JsonDocument.ParseAsync(body, cancellationToken: cancel);
    }

    /// <summary>Reads a forecast answer; public so the check can read one that didn't come from the network.</summary>
    public static Report Parse(City city, JsonElement root)
    {
        JsonElement now = root.GetProperty("current");
        DateTime time = Time(now.GetProperty("time"));

        JsonElement hourly = root.GetProperty("hourly");
        JsonElement hourTimes = hourly.GetProperty("time");
        var hours = new List<Reading>(hourTimes.GetArrayLength());
        for (int i = 0; i < hourTimes.GetArrayLength(); i++)
            hours.Add(new Reading(Time(hourTimes[i]), Int(hourly, "weather_code", i), Int(hourly, "is_day", i) == 1,
                Double(hourly, "temperature_2m", i), Int(hourly, "precipitation_probability", i)));

        JsonElement daily = root.GetProperty("daily");
        JsonElement dates = daily.GetProperty("time");
        var days = new List<DayReading>(dates.GetArrayLength());
        for (int i = 0; i < dates.GetArrayLength(); i++)
            days.Add(new DayReading(Time(dates[i]), Int(daily, "weather_code", i), Double(daily, "temperature_2m_max", i),
                Double(daily, "temperature_2m_min", i), Int(daily, "precipitation_probability_max", i),
                Time(daily.GetProperty("sunrise")[i]), Time(daily.GetProperty("sunset")[i])));

        var reading = new Reading(time, now.GetProperty("weather_code").GetInt32(), now.GetProperty("is_day").GetInt32() == 1,
            now.GetProperty("temperature_2m").GetDouble(), hours.Count > 0 ? hours[0].RainChance : 0);
        return new Report(city, time, reading, now.GetProperty("apparent_temperature").GetDouble(),
            now.GetProperty("relative_humidity_2m").GetInt32(), now.GetProperty("wind_speed_10m").GetDouble(),
            now.GetProperty("wind_direction_10m").GetDouble(), hours, days);
    }

    // Times come as the place's local time, "2026-12-10T23:30", or a date, "2026-12-10".
    static DateTime Time(JsonElement e) =>
        DateTime.Parse(e.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None);

    // A value the service has no figure for is null: 0 then.
    static double Double(JsonElement block, string name, int i)
    {
        JsonElement e = block.GetProperty(name)[i];
        return e.ValueKind == JsonValueKind.Number ? e.GetDouble() : 0;
    }

    static int Int(JsonElement block, string name, int i)
    {
        JsonElement e = block.GetProperty(name)[i];
        return e.ValueKind == JsonValueKind.Number ? (int)Math.Round(e.GetDouble()) : 0;
    }
}
