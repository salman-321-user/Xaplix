using System.Diagnostics;
using System.IO;
using System.Net.Http;

namespace Xaplix.Services;

public sealed record UpdateInfo(Version Version, string Tag, string DownloadUrl, string PageUrl, long Size, string Notes);

/// <summary>
/// Checks GitHub for a newer Xaplix release and installs it. Only the public releases page is
/// contacted, with a generic user agent; nothing about the PC or the user is sent.
/// </summary>
public static class UpdateService
{
    public const string Repository = "salman-321-user/Xaplix";
    public const string ProjectPage = "https://github.com/" + Repository;
    private const string LatestReleasePage = ProjectPage + "/releases/latest";

    /// <summary>The names the exe files must have in a GitHub release.</summary>
    public const string FullExeName = "Xaplix.exe";
    public const string LiteExeName = "Xaplix-lite.exe";

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Xaplix-Updater");
        return client;
    }

    public static Version CurrentVersion => Version.Parse(InstallService.Version);

    /// <summary>
    /// Returns the newest release if it is newer than this copy, or null if this copy is up to date.
    /// Throws HttpRequestException when GitHub can't be reached.
    /// </summary>
    public static async Task<UpdateInfo?> CheckAsync()
    {
        // github.com/<repo>/releases/latest redirects to the newest release's page, such as .../releases/tag/v1.2.0.
        // Unlike the GitHub API, this page has no hourly limit, which matters on shared internet connections.
        using var response = await Http.GetAsync(LatestReleasePage, HttpCompletionOption.ResponseHeadersRead);
        response.EnsureSuccessStatusCode();
        var finalUrl = response.RequestMessage?.RequestUri?.AbsoluteUri ?? string.Empty;

        const string marker = "/releases/tag/";
        int at = finalUrl.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (at < 0)
        {
            return null; // No release has been published yet.
        }

        var tag = Uri.UnescapeDataString(finalUrl[(at + marker.Length)..].TrimEnd('/'));
        if (!Version.TryParse(tag.TrimStart('v', 'V'), out var version) || version <= CurrentVersion)
        {
            return null;
        }

        // The full exe is about 60+ MB; the small one needs .NET installed. Get the same kind as this copy.
        bool runningSmallExe = new FileInfo(InstallService.CurrentExe).Length < 10 * 1024 * 1024;
        var asset = runningSmallExe ? LiteExeName : FullExeName;
        return new UpdateInfo(version, tag, $"{ProjectPage}/releases/download/{Uri.EscapeDataString(tag)}/{asset}", finalUrl, 0, string.Empty);
    }

    /// <summary>
    /// Downloads the new exe, swaps it with this one and starts it. Windows lets a running exe be renamed
    /// (not deleted), so this copy becomes Xaplix.exe.old and is removed by the new version.
    /// </summary>
    public static async Task DownloadAndInstallAsync(UpdateInfo update, IProgress<double>? progress)
    {
        var current = InstallService.CurrentExe;
        var folder = Path.GetDirectoryName(current)!;
        var download = Path.Combine(folder, "Xaplix.exe.download");

        using (var response = await Http.GetAsync(update.DownloadUrl, HttpCompletionOption.ResponseHeadersRead))
        {
            response.EnsureSuccessStatusCode();
            long total = response.Content.Headers.ContentLength ?? update.Size;
            await using var source = await response.Content.ReadAsStreamAsync();
            await using var target = File.Create(download);
            var buffer = new byte[1 << 16];
            long done = 0;
            int read;
            while ((read = await source.ReadAsync(buffer)) > 0)
            {
                await target.WriteAsync(buffer.AsMemory(0, read));
                done += read;
                if (total > 0)
                {
                    progress?.Report((double)done / total);
                }
            }
        }

        var old = current + ".old";
        File.Delete(old);
        File.Move(current, old);
        File.Move(download, current);

        Process.Start(new ProcessStartInfo(current) { UseShellExecute = true });
        System.Windows.Application.Current.Shutdown();
    }

    /// <summary>Removes what an earlier update left behind.</summary>
    public static void CleanUpAfterUpdate()
    {
        try
        {
            var current = InstallService.CurrentExe;
            File.Delete(current + ".old");
            File.Delete(Path.Combine(Path.GetDirectoryName(current)!, "Xaplix.exe.download"));
        }
        catch
        {
            // The old copy is still closing; it is removed next time.
        }
    }
}
