using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Xaplix.Helpers;

namespace Xaplix.Services;

public sealed class AppSettings
{
    public GraphicsMode GraphicsMode { get; set; } = GraphicsMode.Auto;
}

/// <summary>User preferences, kept in %AppData%\Xaplix\settings.json.</summary>
public static class SettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Xaplix", "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), JsonOptions) ?? new AppSettings();
            }
        }
        catch
        {
            // Unreadable settings: use the defaults.
        }

        return new AppSettings();
    }

    public static void Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(settings, JsonOptions));
        }
        catch
        {
            // Not being able to save a preference must never break the app.
        }
    }
}
