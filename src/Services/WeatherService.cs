using System;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace Taskpa.Services;

public class WeatherInfo
{
    public string Temperature { get; set; } = "29°C";
    public string Icon { get; set; } = "⛅";
    public string Condition { get; set; } = "Partly Cloudy";
}

public class WeatherService : IDisposable
{
    private static readonly HttpClient _httpClient = new() { Timeout = TimeSpan.FromSeconds(6) };
    private readonly DispatcherTimer _timer;

    public WeatherInfo CurrentWeather { get; private set; } = new();
    public event Action<WeatherInfo>? WeatherUpdated;

    public double Latitude { get; set; } = 21.0285;
    public double Longitude { get; set; } = 105.8542;

    public WeatherService()
    {
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(30) };
        _timer.Tick += async (s, e) => await RefreshWeatherAsync();
    }

    public void Start()
    {
        _ = RefreshWeatherAsync();
        _timer.Start();
    }

    public async Task RefreshWeatherAsync()
    {
        try
        {
            string url = $"https://api.open-meteo.com/v1/forecast?latitude={Latitude}&longitude={Longitude}&current_weather=true";
            string response = await _httpClient.GetStringAsync(url);

            using var doc = JsonDocument.Parse(response);
            if (doc.RootElement.TryGetProperty("current_weather", out var current))
            {
                double temp = current.GetProperty("temperature").GetDouble();
                int code = current.GetProperty("weathercode").GetInt32();

                var (icon, cond) = GetConditionFromCode(code);

                CurrentWeather = new WeatherInfo
                {
                    Temperature = $"{Math.Round(temp)}°C",
                    Icon = icon,
                    Condition = cond
                };

                WeatherUpdated?.Invoke(CurrentWeather);
            }
        }
        catch
        {

        }
    }

    private static (string Icon, string Condition) GetConditionFromCode(int code)
    {
        return code switch
        {
            0 => ("☀️", "Clear Sky"),
            1 or 2 => ("🌤️", "Partly Cloudy"),
            3 => ("☁️", "Overcast"),
            45 or 48 => ("🌫️", "Foggy"),
            51 or 53 or 55 => ("🌦️", "Drizzle"),
            61 or 63 or 65 => ("🌧️", "Rain"),
            71 or 73 or 75 => ("❄️", "Snow"),
            80 or 81 or 82 => ("🌧️", "Showers"),
            95 or 96 or 99 => ("⛈️", "Thunderstorm"),
            _ => ("⛅", "Partly Cloudy")
        };
    }

    public void SetCity(string city)
    {
        switch (city)
        {
            case "Hà Nội":
                Latitude = 21.0285; Longitude = 105.8542;
                break;
            case "TP. Hồ Chí Minh":
                Latitude = 10.8231; Longitude = 106.6297;
                break;
            case "Đà Nẵng":
                Latitude = 16.0544; Longitude = 108.2022;
                break;
            case "Hải Phòng":
                Latitude = 20.8449; Longitude = 106.6881;
                break;
            case "Cần Thơ":
                Latitude = 10.0452; Longitude = 105.7469;
                break;
        }

        _ = RefreshWeatherAsync();
    }

    public void Dispose()
    {
        _timer.Stop();
    }
}
