using System;
using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

namespace WidgetsV3
{
    public sealed class WeatherCardData
    {
        public bool Success { get; init; }
        public string ResolvedCity { get; init; } = "";
        public int TempC { get; init; }
        public int FeelsLikeC { get; init; }
        public int WindKmh { get; init; }
        public string Condition { get; init; } = "";
        public string Icon { get; init; } = "⛅";
        public string ErrorMessage { get; init; } = "";
    }

    public static class WeatherService
    {
        private static readonly HttpClient Http = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(10)
        };

        public static async Task<WeatherCardData> FetchAsync(string cityName)
        {
            if (string.IsNullOrWhiteSpace(cityName))
            {
                return new WeatherCardData { Success = false, ErrorMessage = "Enter a city" };
            }

            try
            {
                string geoUrl = $"https://geocoding-api.open-meteo.com/v1/search?name={Uri.EscapeDataString(cityName.Trim())}&count=1";
                using HttpResponseMessage geoRes = await Http.GetAsync(geoUrl);
                if (!geoRes.IsSuccessStatusCode)
                    return new WeatherCardData { Success = false, ErrorMessage = "Offline / retry later" };

                using JsonDocument geoDoc = JsonDocument.Parse(await geoRes.Content.ReadAsStringAsync());
                if (!geoDoc.RootElement.TryGetProperty("results", out JsonElement results) ||
                    results.ValueKind != JsonValueKind.Array ||
                    results.GetArrayLength() == 0)
                {
                    return new WeatherCardData { Success = false, ErrorMessage = "City not found" };
                }

                JsonElement first = results[0];
                double lat = first.GetProperty("latitude").GetDouble();
                double lon = first.GetProperty("longitude").GetDouble();
                string resolvedName = first.TryGetProperty("name", out JsonElement nameEl)
                    ? (nameEl.GetString() ?? cityName.Trim())
                    : cityName.Trim();

                string latStr = lat.ToString(CultureInfo.InvariantCulture);
                string lonStr = lon.ToString(CultureInfo.InvariantCulture);
                string forecastUrl =
                    $"https://api.open-meteo.com/v1/forecast?latitude={latStr}&longitude={lonStr}" +
                    "&current=temperature_2m,apparent_temperature,weather_code,wind_speed_10m";

                using HttpResponseMessage wRes = await Http.GetAsync(forecastUrl);
                if (!wRes.IsSuccessStatusCode)
                    return new WeatherCardData { Success = false, ResolvedCity = resolvedName, ErrorMessage = "Offline / retry later" };

                using JsonDocument wDoc = JsonDocument.Parse(await wRes.Content.ReadAsStringAsync());
                JsonElement cur = wDoc.RootElement.GetProperty("current");

                double temp = cur.GetProperty("temperature_2m").GetDouble();
                double feels = cur.GetProperty("apparent_temperature").GetDouble();
                double wind = cur.GetProperty("wind_speed_10m").GetDouble();
                int code = cur.GetProperty("weather_code").GetInt32();

                (string desc, string icon) = MapWeatherCode(code);

                return new WeatherCardData
                {
                    Success = true,
                    ResolvedCity = resolvedName,
                    TempC = (int)Math.Round(temp),
                    FeelsLikeC = (int)Math.Round(feels),
                    WindKmh = (int)Math.Round(wind),
                    Condition = desc,
                    Icon = icon
                };
            }
            catch
            {
                return new WeatherCardData { Success = false, ErrorMessage = "Offline / retry later" };
            }
        }

        private static (string Desc, string Icon) MapWeatherCode(int code)
        {
            if (code == 0) return ("Clear sky", "☀️");
            if (code <= 3) return ("Partly cloudy", "⛅");
            if (code <= 48) return ("Foggy", "🌫️");
            if (code <= 67) return ("Rainy", "🌧️");
            if (code <= 77) return ("Snow", "❄️");
            if (code <= 82) return ("Showers", "🌦️");
            return ("Thunderstorm", "⛈️");
        }
    }
}
