using System.IO;
using Xaplix.Helpers;
using Xaplix.Models;

namespace Xaplix.Services;

/// <summary>Something that lowers the PC health score, with what to do about it.</summary>
/// <param name="Action">What the button does: "junk", "ram", "startup", "security" or "disk".</param>
public sealed record HealthIssue(string Text, string ActionText, string Action, bool IsSerious);

public sealed record HealthReport(int Score, string Grade, string Summary, List<HealthIssue> Issues);

/// <summary>
/// Scores the PC out of 100 from five areas worth 20 points each: junk files, memory, startup apps,
/// free disk space and security. Quick to compute: no full junk scan is needed.
/// </summary>
public static class HealthService
{
    public static async Task<HealthReport> ComputeAsync()
    {
        var issues = new List<HealthIssue>();
        int score = 0;

        // Junk: how much has piled up in the temp folder is a good sign of how much junk there is overall.
        long junk = await Task.Run(() =>
            JunkCleanerService.Scan(JunkCleanerService.CreateFolderCategory("temp", Path.GetTempPath())).TotalSize);
        score += junk < (500L << 20) ? 20 : junk < (2L << 30) ? 12 : 5;
        if (junk >= (500L << 20))
        {
            issues.Add(new HealthIssue($"{ByteFormatter.Format(junk)} of temporary files", "Clean", "junk", junk >= (2L << 30)));
        }

        // Memory.
        var (_, _, load) = SystemInfoService.GetMemory();
        score += load < 70 ? 20 : load < 85 ? 12 : 5;
        if (load >= 70)
        {
            issues.Add(new HealthIssue($"{load}% of memory is in use", "Free up RAM", "ram", load >= 85));
        }

        // Startup apps.
        int startup = await Task.Run(() => StartupService.GetItems().Count(i => i.IsEnabled));
        score += startup <= 5 ? 20 : startup <= 10 ? 14 : startup <= 15 ? 8 : 4;
        if (startup > 5)
        {
            issues.Add(new HealthIssue($"{startup} apps start with Windows", "Review", "startup", startup > 10));
        }

        // Free space on the Windows drive.
        var drive = new DriveInfo(Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows)) ?? "C:\\");
        double freePct = drive.IsReady && drive.TotalSize > 0 ? drive.AvailableFreeSpace * 100.0 / drive.TotalSize : 100;
        score += freePct >= 20 ? 20 : freePct >= 10 ? 12 : 4;
        if (freePct < 20)
        {
            issues.Add(new HealthIssue($"Only {freePct:0}% free on drive {drive.Name.TrimEnd('\\')}", "Find big files", "disk", freePct < 10));
        }

        // Security: the share of checks that passed.
        try
        {
            var checks = await SecurityService.RunChecksAsync();
            var known = checks.Where(c => c.Status != CheckStatus.Unknown).ToList();
            int good = known.Count(c => c.Status == CheckStatus.Good);
            score += known.Count == 0 ? 15 : (int)Math.Round(20.0 * good / known.Count);
            int problems = known.Count - good;
            if (problems > 0)
            {
                issues.Add(new HealthIssue($"{problems} security setting(s) need attention", "Review", "security",
                    known.Any(c => c.Status == CheckStatus.Bad)));
            }
        }
        catch
        {
            score += 15;
        }

        score = Math.Clamp(score, 0, 100);
        var grade = score >= 90 ? "Excellent" : score >= 75 ? "Good" : score >= 55 ? "Fair" : "Needs attention";
        var summary = issues.Count == 0 ? "Everything looks great." : $"{issues.Count} thing(s) can be improved.";
        return new HealthReport(score, grade, summary, issues);
    }
}
