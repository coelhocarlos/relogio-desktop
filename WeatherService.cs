using System.Globalization;
using System.Net.Http;
using System.Text.Json;

namespace RelogioDesktop;

internal sealed class WeatherLocation
{
    public double Latitude { get; init; }
    public double Longitude { get; init; }
    public string City { get; init; } = "";
    public string Region { get; init; } = "";
    public string Country { get; init; } = "";

    public string DisplayName
    {
        get
        {
            if (string.IsNullOrWhiteSpace(Region))
            {
                return City;
            }

            return string.IsNullOrWhiteSpace(City) ? Region : $"{City}, {Region}";
        }
    }

    public override string ToString()
    {
        string name = DisplayName;

        if (!string.IsNullOrWhiteSpace(Country))
        {
            name = string.IsNullOrWhiteSpace(name) ? Country : $"{name} — {Country}";
        }

        return name;
    }
}

internal sealed class WeatherDay
{
    public DateTime Date { get; init; }
    public double Min { get; init; }
    public double Max { get; init; }
    public int Code { get; init; }
}

internal sealed class WeatherInfo
{
    public double Temperature { get; init; }
    public double Min { get; init; }
    public double Max { get; init; }
    public int Code { get; init; }
    public bool IsDay { get; init; }
    public string City { get; init; } = "";
    public DateTime UpdatedAt { get; init; }
    public IReadOnlyList<WeatherDay> Days { get; init; } = Array.Empty<WeatherDay>();
}

internal sealed class WeatherService
{
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(15)
        };

        client.DefaultRequestHeaders.UserAgent.ParseAdd("RelogioDesktop/1.1");
        return client;
    }

    public async Task<WeatherLocation?> AutoLocateAsync(CancellationToken cancellationToken = default)
    {
        WeatherLocation? location = await TryIpWhoIsAsync(cancellationToken).ConfigureAwait(false);
        if (location is not null)
        {
            return location;
        }

        return await TryIpApiCoAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<WeatherLocation>> SearchCitiesAsync(
        string query,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return Array.Empty<WeatherLocation>();
        }

        string url = "https://geocoding-api.open-meteo.com/v1/search?name=" +
                     Uri.EscapeDataString(query.Trim()) +
                     "&count=5&language=pt&format=json";

        string json = await Http.GetStringAsync(url, cancellationToken).ConfigureAwait(false);
        using JsonDocument document = JsonDocument.Parse(json);

        if (!document.RootElement.TryGetProperty("results", out JsonElement results) ||
            results.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<WeatherLocation>();
        }

        var locations = new List<WeatherLocation>();

        foreach (JsonElement item in results.EnumerateArray())
        {
            if (!TryGetDouble(item, "latitude", out double latitude) ||
                !TryGetDouble(item, "longitude", out double longitude) ||
                !TryGetString(item, "name", out string name))
            {
                continue;
            }

            locations.Add(new WeatherLocation
            {
                Latitude = latitude,
                Longitude = longitude,
                City = name,
                Region = GetString(item, "admin1"),
                Country = GetString(item, "country")
            });
        }

        return locations;
    }

    public async Task<WeatherInfo?> FetchAsync(
        WeatherLocation location,
        CancellationToken cancellationToken = default)
    {
        string latitude = location.Latitude.ToString("0.#####", CultureInfo.InvariantCulture);
        string longitude = location.Longitude.ToString("0.#####", CultureInfo.InvariantCulture);

        string url = "https://api.open-meteo.com/v1/forecast" +
                     $"?latitude={latitude}&longitude={longitude}" +
                     "&current=temperature_2m,weather_code,is_day" +
                     "&daily=temperature_2m_max,temperature_2m_min,weather_code" +
                     "&timezone=auto&forecast_days=7";

        string json = await Http.GetStringAsync(url, cancellationToken).ConfigureAwait(false);
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;

        if (!root.TryGetProperty("current", out JsonElement current) ||
            !TryGetDouble(current, "temperature_2m", out double temperature) ||
            !TryGetInt(current, "weather_code", out int code))
        {
            return null;
        }

        bool isDay = !TryGetInt(current, "is_day", out int dayValue) || dayValue != 0;
        double min = temperature;
        double max = temperature;

        if (root.TryGetProperty("daily", out JsonElement daily))
        {
            max = GetFirstDouble(daily, "temperature_2m_max") ?? temperature;
            min = GetFirstDouble(daily, "temperature_2m_min") ?? temperature;
        }

        IReadOnlyList<WeatherDay> days = ReadDays(daily);

        return new WeatherInfo
        {
            Temperature = temperature,
            Min = min,
            Max = max,
            Code = code,
            IsDay = isDay,
            City = location.DisplayName,
            UpdatedAt = DateTime.Now,
            Days = days
        };
    }

    private static IReadOnlyList<WeatherDay> ReadDays(JsonElement daily)
    {
        if (!daily.TryGetProperty("time", out JsonElement dates) ||
            dates.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<WeatherDay>();
        }

        List<WeatherDay> days = new();
        double[]? minimums = ReadDoubles(daily, "temperature_2m_min");
        double[]? maximums = ReadDoubles(daily, "temperature_2m_max");
        int[]? codes = ReadInts(daily, "weather_code");

        int count = Math.Min(
            dates.GetArrayLength(),
            Math.Min(minimums?.Length ?? 0, Math.Min(maximums?.Length ?? 0, codes?.Length ?? 0)));

        for (int i = 0; i < count; i++)
        {
            JsonElement dateValue = dates[i];

            if (dateValue.ValueKind != JsonValueKind.String ||
                !DateTime.TryParse(dateValue.GetString(), CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out DateTime date))
            {
                continue;
            }

            days.Add(new WeatherDay
            {
                Date = date,
                Min = minimums![i],
                Max = maximums![i],
                Code = codes![i]
            });
        }

        return days;
    }

    private static double[]? ReadDoubles(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out JsonElement property) ||
            property.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var values = new double[property.GetArrayLength()];
        int index = 0;

        foreach (JsonElement item in property.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Number || !item.TryGetDouble(out values[index]))
            {
                return null;
            }

            index++;
        }

        return values;
    }

    private static int[]? ReadInts(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out JsonElement property) ||
            property.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var values = new int[property.GetArrayLength()];
        int index = 0;

        foreach (JsonElement item in property.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Number || !item.TryGetInt32(out values[index]))
            {
                return null;
            }

            index++;
        }

        return values;
    }

    private static async Task<WeatherLocation?> TryIpWhoIsAsync(CancellationToken cancellationToken)
    {
        try
        {
            string json = await Http.GetStringAsync("https://ipwho.is/", cancellationToken).ConfigureAwait(false);
            using JsonDocument document = JsonDocument.Parse(json);
            JsonElement root = document.RootElement;

            if (root.TryGetProperty("success", out JsonElement success) &&
                success.ValueKind == JsonValueKind.False)
            {
                return null;
            }

            if (!TryGetDouble(root, "latitude", out double latitude) ||
                !TryGetDouble(root, "longitude", out double longitude))
            {
                return null;
            }

            return new WeatherLocation
            {
                Latitude = latitude,
                Longitude = longitude,
                City = GetString(root, "city"),
                Region = GetString(root, "region"),
                Country = GetString(root, "country")
            };
        }
        catch
        {
            return null;
        }
    }

    private static async Task<WeatherLocation?> TryIpApiCoAsync(CancellationToken cancellationToken)
    {
        try
        {
            string json = await Http.GetStringAsync("https://ipapi.co/json/", cancellationToken).ConfigureAwait(false);
            using JsonDocument document = JsonDocument.Parse(json);
            JsonElement root = document.RootElement;

            if (!TryGetDouble(root, "latitude", out double latitude) ||
                !TryGetDouble(root, "longitude", out double longitude))
            {
                return null;
            }

            return new WeatherLocation
            {
                Latitude = latitude,
                Longitude = longitude,
                City = GetString(root, "city"),
                Region = GetString(root, "region"),
                Country = GetString(root, "country_name")
            };
        }
        catch
        {
            return null;
        }
    }

    private static bool TryGetDouble(JsonElement element, string name, out double value)
    {
        value = 0d;
        return element.TryGetProperty(name, out JsonElement property) &&
               property.ValueKind == JsonValueKind.Number &&
               property.TryGetDouble(out value);
    }

    private static bool TryGetInt(JsonElement element, string name, out int value)
    {
        value = 0;
        return element.TryGetProperty(name, out JsonElement property) &&
               property.ValueKind == JsonValueKind.Number &&
               property.TryGetInt32(out value);
    }

    private static bool TryGetString(JsonElement element, string name, out string value)
    {
        value = "";
        return element.TryGetProperty(name, out JsonElement property) &&
               property.ValueKind == JsonValueKind.String &&
               !string.IsNullOrWhiteSpace(value = property.GetString() ?? "");
    }

    private static string GetString(JsonElement element, string name)
    {
        return element.TryGetProperty(name, out JsonElement property) &&
               property.ValueKind == JsonValueKind.String
            ? property.GetString() ?? ""
            : "";
    }

    private static double? GetFirstDouble(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out JsonElement property) ||
            property.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        foreach (JsonElement item in property.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Number && item.TryGetDouble(out double value))
            {
                return value;
            }
        }

        return null;
    }
}
