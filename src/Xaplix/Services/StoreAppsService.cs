using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Xaplix.Helpers;
using Xaplix.Models;

namespace Xaplix.Services;

/// <summary>Microsoft Store apps, and folders that uninstalled programs leave behind.</summary>
public static partial class StoreAppsService
{
    // Store apps that have a Start menu entry (so the user can see them), without frameworks or parts of Windows.
    private const string ListScript = @"
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$names = @{}
Get-StartApps | Where-Object { $_.AppID -like '*!*' } | ForEach-Object {
  $family = $_.AppID.Split('!')[0]
  if (-not $names.ContainsKey($family)) { $names[$family] = $_.Name }
}
@(Get-AppxPackage | Where-Object {
    -not $_.IsFramework -and -not $_.NonRemovable -and $_.SignatureKind -eq 'Store' -and $names.ContainsKey($_.PackageFamilyName)
  } | ForEach-Object {
    [pscustomobject]@{ Name = $names[$_.PackageFamilyName]; Full = $_.PackageFullName; Publisher = $_.Publisher;
                       Version = $_.Version.ToString(); Location = $_.InstallLocation }
  }) | ConvertTo-Json -Compress
";

    private sealed record StoreEntry(string Name, string Full, string Publisher, string Version, string Location);

    public static async Task<List<InstalledApp>> GetAppsAsync()
    {
        var json = await ProcessRunner.RunPowerShellAsync(ListScript, timeoutMs: 60_000);
        var start = json.IndexOfAny(new[] { '[', '{' });
        if (start < 0)
        {
            return new();
        }

        List<StoreEntry> entries;
        try
        {
            json = json[start..].Trim();
            entries = json.StartsWith('[')
                ? JsonSerializer.Deserialize<List<StoreEntry>>(json) ?? new()
                : new() { JsonSerializer.Deserialize<StoreEntry>(json)! };
        }
        catch (JsonException)
        {
            return new();
        }

        return await Task.Run(() => entries
            .Where(e => !string.IsNullOrEmpty(e.Full))
            .Select(e => new InstalledApp(e.Name, PublisherName(e.Publisher), e.Version, CreationDate(e.Location),
                0, e.Location ?? string.Empty, string.Empty, string.Empty, null)
            {
                IsStoreApp = true,
                PackageFullName = e.Full,
                LogoPath = FindLogo(e.Location),
            })
            .ToList());
    }

    /// <summary>Removes a Store app for the current user. Returns an error message, or null when it worked.</summary>
    public static async Task<string?> RemoveAsync(string packageFullName)
    {
        // Package names only contain letters, digits and . _ ~ -, which keeps the command safe.
        if (!SafePackageName().IsMatch(packageFullName))
        {
            return "Unexpected package name.";
        }

        var output = await ProcessRunner.RunPowerShellAsync(
            $"try {{ Remove-AppxPackage -Package '{packageFullName}' -ErrorAction Stop; 'XAPLIX_OK' }} catch {{ $_.Exception.Message }}",
            timeoutMs: 300_000);
        return output.Contains("XAPLIX_OK") ? null : (string.IsNullOrWhiteSpace(output) ? "Windows did not remove the app." : output.Trim());
    }

    [GeneratedRegex(@"^[A-Za-z0-9._~\-]+$")]
    private static partial Regex SafePackageName();

    public static ImageSource? LoadLogo(string path)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            return null;
        }

        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.UriSource = new Uri(path);
            image.DecodePixelWidth = 48;
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch
        {
            return null;
        }
    }

    private static string PublisherName(string? publisher)
    {
        // "CN=Spotify AB, O=Spotify AB, L=Stockholm, C=SE" -> "Spotify AB". Store-assigned IDs (CN=GUID) are hidden.
        if (string.IsNullOrEmpty(publisher))
        {
            return string.Empty;
        }

        string? Part(string key) => publisher.Split(',').Select(p => p.Trim())
            .FirstOrDefault(p => p.StartsWith(key + "=", StringComparison.OrdinalIgnoreCase))?[(key.Length + 1)..].Trim('"');

        var name = Part("O") ?? Part("CN") ?? string.Empty;
        return Guid.TryParse(name, out _) || Regex.IsMatch(name, "^[0-9A-F-]{20,}$", RegexOptions.IgnoreCase) ? string.Empty : name;
    }

    private static DateTime? CreationDate(string? folder)
    {
        try
        {
            return string.IsNullOrEmpty(folder) ? null : Directory.GetCreationTime(folder);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>The app's logo, from the Logo entry in its AppxManifest.xml (which comes in several scaled sizes).</summary>
    private static string FindLogo(string? folder)
    {
        try
        {
            if (string.IsNullOrEmpty(folder))
            {
                return string.Empty;
            }

            var manifest = Path.Combine(folder, "AppxManifest.xml");
            if (!File.Exists(manifest))
            {
                return string.Empty;
            }

            var match = Regex.Match(File.ReadAllText(manifest), @"<Logo>\s*([^<]+?)\s*</Logo>");
            if (!match.Success)
            {
                return string.Empty;
            }

            var logo = Path.Combine(folder, match.Groups[1].Value);
            if (File.Exists(logo))
            {
                return logo;
            }

            var dir = Path.GetDirectoryName(logo)!;
            var name = Path.GetFileNameWithoutExtension(logo);
            if (!Directory.Exists(dir))
            {
                return string.Empty;
            }

            // StoreLogo.png is shipped as StoreLogo.scale-100.png, StoreLogo.scale-200.png...
            return Directory.EnumerateFiles(dir, name + ".*" + Path.GetExtension(logo))
                .OrderBy(f => f.Contains("scale-200") ? 0 : f.Contains("scale-100") ? 1 : 2)
                .FirstOrDefault() ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    // ---------- Leftovers ----------

    private static readonly HashSet<string> SharedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Microsoft", "Google", "Adobe", "Intel", "AMD", "NVIDIA", "Programs", "Temp", "Packages", "Common Files",
        "Windows", "Mozilla", "Apple", "Oracle", "Java", "Realtek", "Dell", "HP", "Lenovo", "Steam", "Package Cache",
    };

    /// <summary>
    /// Folders an uninstalled program left behind: its install folder if it is still there, and folders named
    /// exactly after the program (or Publisher\Program) in the usual app-data places.
    /// </summary>
    public static List<(string Path, long Size)> FindLeftovers(InstalledApp app)
    {
        var name = CleanName(app.Name);
        var result = new List<(string, long)>();
        if (name.Length < 3 || SharedNames.Contains(name))
        {
            return result;
        }

        var roots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "LocalLow"),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"),
        };

        var candidates = new List<string>();
        if (app.HasLocation)
        {
            candidates.Add(app.InstallLocation);
        }

        var publisher = CleanName(app.Publisher);
        foreach (var root in roots.Where(r => !string.IsNullOrEmpty(r)))
        {
            candidates.Add(Path.Combine(root, name));
            if (publisher.Length >= 2 && !publisher.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                candidates.Add(Path.Combine(root, publisher, name));
            }
        }

        foreach (var folder in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (Directory.Exists(folder) && !roots.Any(r => string.Equals(r.TrimEnd('\\'), folder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)))
            {
                result.Add((folder, InstalledAppsService.MeasureFolder(folder)));
            }
        }

        return result;
    }

    /// <summary>"Ollama version 0.40.17" -> "Ollama", "WinRAR 7.23 (64-bit)" -> "WinRAR".</summary>
    private static string CleanName(string name)
    {
        var text = Regex.Replace(name, @"\(.*?\)", " ");
        text = Regex.Replace(text, @"\b(version|v)?\s*\d+(\.\d+)+\b", " ", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"\s+-\s+[a-z]{2}-[a-z]{2}\b.*$", " ", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"\b(x64|x86|64-bit|32-bit|Inc\.?|Ltd\.?|LLC|Corporation|Corp\.?|GmbH)\b", " ", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"[,.]+\s*$", string.Empty);
        return Regex.Replace(text, @"\s+", " ").Trim();
    }
}
