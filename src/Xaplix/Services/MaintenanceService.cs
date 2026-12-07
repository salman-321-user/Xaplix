using System.Diagnostics;
using Xaplix.Helpers;
using Xaplix.Models;

namespace Xaplix.Services;

/// <summary>
/// One-click maintenance, used by the schedule, the tray menu and the dashboard's Fix button.
/// It only does safe things: the junk the user normally cleans, and compacting memory. It never closes apps.
/// </summary>
public static class MaintenanceService
{
    /// <summary>Scans and cleans the junk categories the user normally ticks. Returns the bytes freed.</summary>
    public static async Task<long> CleanJunkAsync(bool isAdmin, string historyKind, IProgress<string>? progress = null)
    {
        var settings = SettingsService.Load();
        var categories = JunkCleanerService.CreateCategories()
            .Where(c => c.DefaultSelected && c.Kind == JunkKind.Files)
            .Where(c => !c.RequiresAdmin || isAdmin)
            .Where(c => !settings.UncheckedJunkCategories.Contains(c.Name))
            .ToList();

        long freed = 0;
        int done = 0;
        foreach (var category in categories)
        {
            progress?.Report($"Cleaning {category.Name}… ({++done} of {categories.Count})");

            // A running browser keeps its cache locked: leave it for next time.
            if (category.LockingProcess is { } name && IsRunning(name))
            {
                continue;
            }

            try
            {
                var result = await Task.Run(() =>
                {
                    var (files, _) = JunkCleanerService.Scan(category);
                    category.Files = files;
                    return JunkCleanerService.Clean(category, settings.CleanToRecycleBin);
                });
                freed += result.FreedBytes;
            }
            catch
            {
                // One category failing must not stop the others.
            }
        }

        HistoryService.Add(historyKind, $"Cleaned {categories.Count} kinds of junk", freed);
        return freed;
    }

    /// <summary>Asks running apps to give back unused memory. Returns how much RAM became available.</summary>
    public static async Task<long> CompactMemoryAsync(string historyKind)
    {
        var before = SystemInfoService.GetMemory().Available;
        int trimmed = await Task.Run(MemoryService.TrimWorkingSets);
        await Task.Delay(800);
        var after = SystemInfoService.GetMemory().Available;
        long freed = after > before ? (long)(after - before) : 0;
        HistoryService.Add(historyKind, $"Compacted memory of {trimmed} apps", freed, isDiskSpace: false);
        return freed;
    }

    /// <summary>Runs the scheduled maintenance if it is turned on and due. Returns a short summary, or null if nothing ran.</summary>
    public static async Task<string?> RunScheduleIfDueAsync(bool isAdmin)
    {
        var settings = SettingsService.Load();
        if (!settings.ScheduleEnabled
            || (settings.LastScheduledRun is { } last && DateTime.Now - last < TimeSpan.FromDays(Math.Max(1, settings.ScheduleEveryDays))))
        {
            return null;
        }

        return await RunScheduledNowAsync(isAdmin);
    }

    public static async Task<string> RunScheduledNowAsync(bool isAdmin)
    {
        var settings = SettingsService.Load();
        var parts = new List<string>();
        if (settings.ScheduleCleanJunk)
        {
            parts.Add($"freed {ByteFormatter.Format(await CleanJunkAsync(isAdmin, "Scheduled clean"))} of junk");
        }

        if (settings.ScheduleCompactMemory)
        {
            parts.Add($"gave back {ByteFormatter.Format(await CompactMemoryAsync("Scheduled RAM boost"))} of RAM");
        }

        SettingsService.Update(s => s.LastScheduledRun = DateTime.Now);
        return parts.Count == 0 ? "Nothing to do." : "Xaplix " + string.Join(" and ", parts) + ".";
    }

    private static bool IsRunning(string processName)
    {
        var processes = Process.GetProcessesByName(processName);
        foreach (var p in processes)
        {
            p.Dispose();
        }

        return processes.Length > 0;
    }
}
