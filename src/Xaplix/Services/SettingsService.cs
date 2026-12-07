using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Xaplix.Helpers;

namespace Xaplix.Services;

public enum AppTheme
{
    Dark,
    Light,
}

public sealed class AppSettings
{
    public GraphicsMode GraphicsMode { get; set; } = GraphicsMode.Auto;
    public AppTheme Theme { get; set; } = AppTheme.Dark;

    /// <summary>Closing the window keeps Xaplix running in the notification area.</summary>
    public bool KeepInTray { get; set; } = true;

    // ---------- Scheduled maintenance ----------
    public bool ScheduleEnabled { get; set; }
    public int ScheduleEveryDays { get; set; } = 7;
    public bool ScheduleCleanJunk { get; set; } = true;
    public bool ScheduleCompactMemory { get; set; } = true;
    public DateTime? LastScheduledRun { get; set; }

    /// <summary>Cleaned junk goes to the Recycle Bin, so it can be restored. Space is only freed once the bin is emptied.</summary>
    public bool CleanToRecycleBin { get; set; }

    /// <summary>Junk categories the user unticked; they start unticked next time too.</summary>
    public List<string> UncheckedJunkCategories { get; set; } = new();

    /// <summary>Startup apps that Xaplix starts itself, a minute after sign-in, instead of Windows.</summary>
    public List<DelayedStartup> DelayedStartups { get; set; } = new();

    public bool CheckForUpdates { get; set; } = true;
    public DateTime? LastUpdateCheck { get; set; }
}

public sealed class DelayedStartup
{
    public string Name { get; set; } = string.Empty;
    public string Command { get; set; } = string.Empty;
}

/// <summary>User preferences, kept in %AppData%\Xaplix\settings.json.</summary>
public static class SettingsService
{
    private static readonly object Gate = new();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Xaplix");

    private static string FilePath => Path.Combine(Folder, "settings.json");

    public static AppSettings Load()
    {
        lock (Gate)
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
    }

    public static void Save(AppSettings settings)
    {
        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(Folder);
                File.WriteAllText(FilePath, JsonSerializer.Serialize(settings, JsonOptions));
            }
            catch
            {
                // Not being able to save a preference must never break the app.
            }
        }
    }

    /// <summary>Loads the settings, changes them and saves them again.</summary>
    public static AppSettings Update(Action<AppSettings> change)
    {
        lock (Gate)
        {
            var settings = Load();
            change(settings);
            Save(settings);
            return settings;
        }
    }
}
