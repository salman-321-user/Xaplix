using System.IO;
using System.Text.Json;

namespace Xaplix.Services;

public sealed class AppStats
{
    public long TotalBytesCleaned { get; set; }
    public int CleanCount { get; set; }
    public DateTime? LastCleaned { get; set; }
}

/// <summary>Remembers how much space Xaplix has freed, in %AppData%\Xaplix\stats.json.</summary>
public static class StatsService
{
    private static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Xaplix");

    private static string FilePath => Path.Combine(Folder, "stats.json");

    public static AppStats Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                return JsonSerializer.Deserialize<AppStats>(File.ReadAllText(FilePath)) ?? new AppStats();
            }
        }
        catch
        {
            // Corrupt file: start over.
        }

        return new AppStats();
    }

    public static void RecordClean(long bytesFreed)
    {
        var stats = Load();
        stats.TotalBytesCleaned += bytesFreed;
        stats.CleanCount++;
        stats.LastCleaned = DateTime.Now;

        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(stats, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
            // Stats are nice to have; never fail a clean because of them.
        }
    }
}
