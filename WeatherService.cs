using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

namespace DynamicIsland;

public record WeatherInfo(double Temp, double Feels, int Code, double Wind, bool IsDay, int Humidity = 0, double Precip = 0)
{
    public string Desc => Describe(Code);
    public string Icon => IconFor(Code, IsDay);

    public static string Describe(int code) => code switch
    {
        0 => "Ясно", 1 or 2 => "Малооблачно", 3 => "Пасмурно", 45 or 48 => "Туман",
        >= 51 and <= 57 => "Морось", >= 61 and <= 67 => "Дождь", >= 71 and <= 77 => "Снег",
        >= 80 and <= 82 => "Ливни", 85 or 86 => "Снегопад", >= 95 => "Гроза", _ => "—"
    };
    public static string IconFor(int code, bool day = true) => code switch
    {
        0 => day ? "☀" : "☾", 1 or 2 => "⛅", 3 => "☁", 45 or 48 => "≋",
        >= 51 and <= 57 => "🌦", >= 61 and <= 67 => "🌧", (>= 71 and <= 77) or 85 or 86 => "❄",
        >= 80 and <= 82 => "🌧", >= 95 => "⛈", _ => "·"
    };
}

public record HourPoint(DateTime Time, int Code, double Temp);
public record DayPoint(DateTime Date, int Code, double Min, double Max, double Precip);
public record Forecast(WeatherInfo Current, List<HourPoint> Hours, List<DayPoint> Days);

/// Open-Meteo (без ключа). Наружу уходят только название города и координаты.
public static class WeatherService
{
    static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(10) };

    public static async Task<(double lat, double lon, string name)?> Geocode(string city)
    {
        var u = "https://geocoding-api.open-meteo.com/v1/search?count=1&language=ru&name=" + Uri.EscapeDataString(city);
        using var d = JsonDocument.Parse(await http.GetStringAsync(u));
        if (!d.RootElement.TryGetProperty("results", out var r) || r.GetArrayLength() == 0) return null;
        var x = r[0];
        return (x.GetProperty("latitude").GetDouble(), x.GetProperty("longitude").GetDouble(), x.GetProperty("name").GetString() ?? city);
    }

    public static async Task<Forecast?> FetchForecast(double lat, double lon)
    {
        var u = string.Create(CultureInfo.InvariantCulture,
            $"https://api.open-meteo.com/v1/forecast?latitude={lat}&longitude={lon}&current=temperature_2m,apparent_temperature,weather_code,wind_speed_10m,is_day,relative_humidity_2m,precipitation&hourly=temperature_2m,weather_code&daily=weather_code,temperature_2m_max,temperature_2m_min,precipitation_sum&forecast_days=7&timezone=auto");
        using var d = JsonDocument.Parse(await http.GetStringAsync(u));
        var root = d.RootElement; var c = root.GetProperty("current");
        var cur = new WeatherInfo(c.GetProperty("temperature_2m").GetDouble(), c.GetProperty("apparent_temperature").GetDouble(),
            c.GetProperty("weather_code").GetInt32(), c.GetProperty("wind_speed_10m").GetDouble(), c.GetProperty("is_day").GetInt32() == 1,
            (int)c.GetProperty("relative_humidity_2m").GetDouble(), c.GetProperty("precipitation").GetDouble());

        var h = root.GetProperty("hourly");
        var ht = h.GetProperty("time"); var hT = h.GetProperty("temperature_2m"); var hC = h.GetProperty("weather_code");
        var hours = new List<HourPoint>(); var now = DateTime.Now.AddMinutes(-59);
        for (int i = 0; i < ht.GetArrayLength() && hours.Count < 8; i++)
        {
            var t = DateTime.Parse(ht[i].GetString()!, CultureInfo.InvariantCulture);
            if (t >= now && !hT[i].ValueKind.Equals(JsonValueKind.Null)) hours.Add(new HourPoint(t, hC[i].GetInt32(), hT[i].GetDouble()));
        }
        var dd = root.GetProperty("daily");
        var dt = dd.GetProperty("time"); var dC = dd.GetProperty("weather_code"); var dMax = dd.GetProperty("temperature_2m_max");
        var dMin = dd.GetProperty("temperature_2m_min"); var dP = dd.GetProperty("precipitation_sum");
        var days = new List<DayPoint>();
        for (int i = 0; i < dt.GetArrayLength(); i++)
            days.Add(new DayPoint(DateTime.Parse(dt[i].GetString()!, CultureInfo.InvariantCulture), dC[i].GetInt32(), dMin[i].GetDouble(), dMax[i].GetDouble(), dP[i].GetDouble()));
        return new Forecast(cur, hours, days);
    }
}
