using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RelogioDesktop;

internal enum BackgroundMode
{
    Gradient = 0,
    WindowsWallpaper = 1,
    Image = 2,
    Video = 3
}

internal sealed class AppSettings
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public int Version { get; set; } = 2;
    public BackgroundMode BackgroundMode { get; set; } = BackgroundMode.Gradient;
    public string? BackgroundPath { get; set; }
    public double? WeatherLatitude { get; set; }
    public double? WeatherLongitude { get; set; }
    public string? WeatherCity { get; set; }

    [JsonIgnore]
    public bool HasWeatherLocation =>
        WeatherLatitude.HasValue &&
        WeatherLongitude.HasValue &&
        !string.IsNullOrWhiteSpace(WeatherCity);

    public static string Folder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "RelogioDesktop");

    public static string FilePath => Path.Combine(Folder, "config.json");

    public static AppSettings Load()
    {
        try
        {
            if (!File.Exists(FilePath))
            {
                return new AppSettings();
            }

            string json = File.ReadAllText(FilePath);
            AppSettings settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();

            if (!Enum.IsDefined(settings.BackgroundMode))
            {
                settings.BackgroundMode = BackgroundMode.Gradient;
            }

            if (settings.BackgroundMode is BackgroundMode.Image or BackgroundMode.Video &&
                string.IsNullOrWhiteSpace(settings.BackgroundPath))
            {
                settings.BackgroundMode = BackgroundMode.Gradient;
            }

            return settings;
        }
        catch (Exception ex)
        {
            AppLog.Error("Carregar configurações", ex);
            return new AppSettings();
        }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, JsonOptions));
        }
        catch (Exception ex)
        {
            AppLog.Error("Salvar configurações", ex);
        }
    }
}
