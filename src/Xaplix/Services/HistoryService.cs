using System.IO;
using System.Text.Json;

namespace Xaplix.Services;

/// <summary>One thing Xaplix did, such as a junk clean or closing background apps.</summary>
public sealed class HistoryEntry
{
    public DateTime Time { get; set; }

    /// <summary>Short kind, such as "Junk clean", "RAM boost" or "Uninstall".</summary>
    public string Kind { get; set; } = string.Empty;
    public string Details { get; set; } = string.Empty;

    /// <summary>Disk space freed (or RAM freed for RAM boosts), in bytes.</summary>
    public long Bytes { get; set; }

    public bool IsDiskSpace { get; set; } = true;
}

/// <summary>Keeps a log of what Xaplix has done, in %AppData%\Xaplix\history.json.</summary>
public static class HistoryService
{
    private const int MaxEntries = 2000;
    private static readonly object Gate = new();

    private static string FilePath => Path.Combine(SettingsService.Folder, "history.json");

    public static event Action? Changed;

    public static List<HistoryEntry> Load()
    {
        lock (Gate)
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    return JsonSerializer.Deserialize<List<HistoryEntry>>(File.ReadAllText(FilePath)) ?? new();
                }
            }
            catch
            {
                // Corrupt file: start a new log.
            }

            return new();
        }
    }

    public static void Add(string kind, string details, long bytes = 0, bool isDiskSpace = true)
    {
        lock (Gate)
        {
            var list = Load();
            list.Add(new HistoryEntry { Time = DateTime.Now, Kind = kind, Details = details, Bytes = bytes, IsDiskSpace = isDiskSpace });
            if (list.Count > MaxEntries)
            {
                list.RemoveRange(0, list.Count - MaxEntries);
            }

            try
            {
                Directory.CreateDirectory(SettingsService.Folder);
                File.WriteAllText(FilePath, JsonSerializer.Serialize(list));
            }
            catch
            {
                // The log is nice to have; never fail an action because of it.
            }
        }

        if (isDiskSpace && bytes > 0)
        {
            StatsService.RecordClean(bytes);
        }

        Changed?.Invoke();
    }

    public static void Clear()
    {
        lock (Gate)
        {
            try
            {
                File.Delete(FilePath);
            }
            catch
            {
                // Nothing to clear.
            }
        }

        Changed?.Invoke();
    }
}
