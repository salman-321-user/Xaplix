using System.Globalization;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;
using Xaplix.Helpers;
using Xaplix.Models;

namespace Xaplix.Services;

/// <summary>Checks the most important Windows security settings. Read-only, except for the fixes the user starts.</summary>
public static class SecurityService
{
    // Reads Defender, Security Center and update data in one PowerShell call and prints it as JSON.
    private const string StatusScript = @"
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$r = @{}
try {
  $m = Get-MpComputerStatus -ErrorAction Stop
  $r.Defender = @{ RealTime = [bool]$m.RealTimeProtectionEnabled; AV = [bool]$m.AntivirusEnabled; SigAge = [int]$m.AntivirusSignatureAge; QuickScanAge = [long]$m.QuickScanAge; Mode = [string]$m.AMRunningMode }
} catch {}
try { $r.AV = @(Get-CimInstance -Namespace root/SecurityCenter2 -ClassName AntivirusProduct -ErrorAction Stop | ForEach-Object { @{ Name = [string]$_.displayName; State = [long]$_.productState } }) } catch {}
try { $r.FW = @(Get-CimInstance -Namespace root/SecurityCenter2 -ClassName FirewallProduct -ErrorAction Stop | ForEach-Object { @{ Name = [string]$_.displayName; State = [long]$_.productState } }) } catch {}
try {
  $h = Get-HotFix -ErrorAction Stop | Where-Object { $_.InstalledOn } | Sort-Object InstalledOn -Descending | Select-Object -First 1
  if ($h) { $r.LastUpdate = $h.InstalledOn.ToString('yyyy-MM-dd') }
} catch {}
$r | ConvertTo-Json -Depth 5 -Compress
";

    private sealed class StatusData
    {
        public bool HasDefender;
        public bool RealTime;
        public int SignatureAge = -1;
        public long QuickScanAge = -1;
        public string Mode = string.Empty;
        public List<(string Name, long State)> Antivirus = new();
        public List<(string Name, long State)> Firewalls = new();
        public DateTime? LastUpdate;

        public bool DefenderIsActive => HasDefender && Mode.Equals("Normal", StringComparison.OrdinalIgnoreCase);
    }

    public static async Task<List<SecurityCheck>> RunChecksAsync()
    {
        var json = await ProcessRunner.RunPowerShellAsync(StatusScript, timeoutMs: 90_000);
        var data = Parse(json);

        return await Task.Run(() =>
        {
            var checks = new List<SecurityCheck> { AntivirusCheck(data) };
            if (data.DefenderIsActive)
            {
                checks.Add(RealTimeCheck(data));
                checks.Add(DefinitionsCheck(data));
                checks.Add(LastScanCheck(data));
            }

            checks.Add(FirewallCheck(data));
            checks.Add(UacCheck());
            checks.Add(WindowsUpdateCheck(data));
            checks.Add(RemoteDesktopCheck());
            checks.Add(Smb1Check());
            checks.Add(SecureBootCheck());
            checks.Add(FileExtensionsCheck());
            checks.Add(BitLockerCheck());
            checks.Add(MemoryIntegrityCheck());
            checks.Add(SmartScreenCheck());
            return checks;
        });
    }

    // ---------- Checks ----------

    private static SecurityCheck AntivirusCheck(StatusData d)
    {
        const string title = "Antivirus protection";
        const string action = "open:windowsdefender://threat";

        if (d.Antivirus.Count > 0)
        {
            var active = d.Antivirus.Where(p => IsProductOn(p.State)).Select(p => p.Name).ToList();
            return active.Count > 0
                ? new SecurityCheck(title, CheckStatus.Good, $"Protected by {string.Join(", ", active)}.")
                : new SecurityCheck(title, CheckStatus.Bad,
                    $"Your antivirus ({string.Join(", ", d.Antivirus.Select(p => p.Name))}) is turned off.",
                    "Turn on", action);
        }

        if (d.HasDefender)
        {
            return d.RealTime
                ? new SecurityCheck(title, CheckStatus.Good, "Microsoft Defender is protecting this PC.")
                : new SecurityCheck(title, CheckStatus.Bad, "Microsoft Defender protection is turned off.", "Turn on", action);
        }

        return new SecurityCheck(title, CheckStatus.Unknown, "Could not read the antivirus status.", "Open Windows Security", action);
    }

    private static SecurityCheck RealTimeCheck(StatusData d) => d.RealTime
        ? new SecurityCheck("Real-time protection", CheckStatus.Good, "Files are checked for viruses as soon as they are opened or downloaded.")
        : new SecurityCheck("Real-time protection", CheckStatus.Bad,
            "Real-time protection is off, so new threats are not blocked.", "Turn on", "open:windowsdefender://threatsettings");

    private static SecurityCheck DefinitionsCheck(StatusData d)
    {
        const string title = "Virus definitions";
        if (d.SignatureAge < 0)
        {
            return new SecurityCheck(title, CheckStatus.Unknown, "Could not read when definitions were last updated.", "Update now", "defender:update");
        }

        var age = d.SignatureAge == 0 ? "today" : $"{d.SignatureAge} day(s) ago";
        return d.SignatureAge switch
        {
            <= 3 => new SecurityCheck(title, CheckStatus.Good, $"Up to date (updated {age})."),
            <= 7 => new SecurityCheck(title, CheckStatus.Warning, $"Last updated {age}. Update to catch the newest threats.", "Update now", "defender:update"),
            _ => new SecurityCheck(title, CheckStatus.Bad, $"Out of date (last updated {age}).", "Update now", "defender:update"),
        };
    }

    private static SecurityCheck LastScanCheck(StatusData d)
    {
        const string title = "Virus scan";
        // Defender reports uint.MaxValue when no quick scan was ever run.
        if (d.QuickScanAge < 0 || d.QuickScanAge >= uint.MaxValue)
        {
            return new SecurityCheck(title, CheckStatus.Warning, "No quick scan has been run yet.", "Quick scan", "defender:quickscan");
        }

        var age = d.QuickScanAge == 0 ? "today" : $"{d.QuickScanAge} day(s) ago";
        return d.QuickScanAge <= 7
            ? new SecurityCheck(title, CheckStatus.Good, $"Last quick scan: {age}.")
            : new SecurityCheck(title, CheckStatus.Warning, $"Last quick scan was {age}.", "Quick scan", "defender:quickscan");
    }

    private static SecurityCheck FirewallCheck(StatusData d)
    {
        const string title = "Firewall";
        const string action = "open:windowsdefender://network";

        var profiles = new (string Name, string Key)[]
        {
            ("Domain", "DomainProfile"),
            ("Private", "StandardProfile"),
            ("Public", "PublicProfile"),
        };

        var off = new List<string>();
        int known = 0;
        foreach (var (name, key) in profiles)
        {
            var value = ReadLocalMachine($@"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\{key}", "EnableFirewall");
            if (value is int enabled)
            {
                known++;
                if (enabled == 0)
                {
                    off.Add(name);
                }
            }
        }

        // Another firewall product (e.g. from an antivirus suite) can replace Windows Firewall.
        var otherFirewall = d.Firewalls.Where(f => IsProductOn(f.State)).Select(f => f.Name).ToList();

        if (known == 0)
        {
            return otherFirewall.Count > 0
                ? new SecurityCheck(title, CheckStatus.Good, $"Protected by {string.Join(", ", otherFirewall)}.")
                : new SecurityCheck(title, CheckStatus.Unknown, "Could not read the firewall status.", "Open settings", action);
        }

        if (off.Count == 0)
        {
            return new SecurityCheck(title, CheckStatus.Good, "Windows Firewall is on for all networks.");
        }

        if (otherFirewall.Count > 0)
        {
            return new SecurityCheck(title, CheckStatus.Good, $"Protected by {string.Join(", ", otherFirewall)}.");
        }

        var status = off.Count == profiles.Length ? CheckStatus.Bad : CheckStatus.Warning;
        return new SecurityCheck(title, status, $"Windows Firewall is off for: {string.Join(", ", off)} networks.", "Turn on", action);
    }

    private static SecurityCheck UacCheck()
    {
        const string title = "User Account Control (UAC)";
        const string action = "open:UserAccountControlSettings.exe";
        const string path = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System";

        var enableLua = ReadLocalMachine(path, "EnableLUA");
        var prompt = ReadLocalMachine(path, "ConsentPromptBehaviorAdmin");

        if (enableLua is int lua && lua == 0)
        {
            return new SecurityCheck(title, CheckStatus.Bad, "UAC is turned off. Any program can change your system without asking.", "Change", action);
        }

        if (prompt is int p && p == 0)
        {
            return new SecurityCheck(title, CheckStatus.Warning, "UAC is set to never notify you about system changes.", "Change", action);
        }

        return enableLua is null
            ? new SecurityCheck(title, CheckStatus.Unknown, "Could not read the UAC setting.")
            : new SecurityCheck(title, CheckStatus.Good, "Windows asks before programs make system changes.");
    }

    private static SecurityCheck WindowsUpdateCheck(StatusData d)
    {
        const string title = "Windows Update";
        const string action = "open:ms-settings:windowsupdate";

        if (d.LastUpdate is not { } last)
        {
            return new SecurityCheck(title, CheckStatus.Unknown, "Could not read when updates were last installed.", "Check for updates", action);
        }

        int days = Math.Max(0, (int)(DateTime.Today - last.Date).TotalDays);
        var detail = $"Last update installed on {last:d MMM yyyy} ({days} day(s) ago).";
        return days switch
        {
            <= 40 => new SecurityCheck(title, CheckStatus.Good, detail),
            <= 90 => new SecurityCheck(title, CheckStatus.Warning, detail + " Check for new updates.", "Check for updates", action),
            _ => new SecurityCheck(title, CheckStatus.Bad, detail + " Your PC is missing security fixes.", "Check for updates", action),
        };
    }

    private static SecurityCheck RemoteDesktopCheck()
    {
        const string title = "Remote Desktop";
        var deny = ReadLocalMachine(@"SYSTEM\CurrentControlSet\Control\Terminal Server", "fDenyTSConnections");
        return deny is int value && value == 0
            ? new SecurityCheck(title, CheckStatus.Warning, "Remote Desktop is on. Turn it off if you don't use it.", "Open settings", "open:ms-settings:remotedesktop")
            : new SecurityCheck(title, CheckStatus.Good, "Remote connections to this PC are turned off.");
    }

    private static SecurityCheck Smb1Check()
    {
        const string title = "SMBv1 file sharing";
        var start = ReadLocalMachine(@"SYSTEM\CurrentControlSet\Services\mrxsmb10", "Start");
        return start is int value && value != 4
            ? new SecurityCheck(title, CheckStatus.Bad, "The outdated SMBv1 protocol (used by the WannaCry ransomware) is enabled.", "Turn off", "open:optionalfeatures.exe")
            : new SecurityCheck(title, CheckStatus.Good, "The outdated SMBv1 protocol is disabled.");
    }

    private static SecurityCheck SecureBootCheck()
    {
        const string title = "Secure Boot";
        var state = ReadLocalMachine(@"SYSTEM\CurrentControlSet\Control\SecureBoot\State", "UEFISecureBootEnabled");
        return state switch
        {
            int v when v == 1 => new SecurityCheck(title, CheckStatus.Good, "Secure Boot is on and blocks boot-level malware."),
            int => new SecurityCheck(title, CheckStatus.Warning, "Secure Boot is off. You can turn it on in your PC's UEFI/BIOS settings."),
            _ => new SecurityCheck(title, CheckStatus.Unknown, "This PC does not report Secure Boot (it may use legacy BIOS)."),
        };
    }

    private static SecurityCheck FileExtensionsCheck()
    {
        const string title = "File name extensions";
        object? hide = null;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced");
            hide = key?.GetValue("HideFileExt");
        }
        catch
        {
            // Treat as default (hidden).
        }

        return hide is int value && value == 0
            ? new SecurityCheck(title, CheckStatus.Good, "File extensions are visible, so fake files like invoice.pdf.exe are easy to spot.")
            : new SecurityCheck(title, CheckStatus.Warning, "File extensions are hidden. Malware can pretend to be a document (e.g. invoice.pdf.exe).", "Show extensions", "fix:showext");
    }

    private static SecurityCheck BitLockerCheck()
    {
        const string title = "Drive encryption (BitLocker)";
        var drive = Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows)) ?? "C:\\";

        // Windows Explorer knows each drive's BitLocker state without administrator rights.
        // 1 = on, 3 = on and unlocked; 2 = off; nothing = BitLocker not available (e.g. Windows Home).
        var state = StaRunner.Run(() =>
        {
            var type = Type.GetTypeFromProgID("Shell.Application");
            if (type is null)
            {
                return (object?)null;
            }

            dynamic shell = Activator.CreateInstance(type)!;
            try
            {
                return (object?)shell.NameSpace(drive)?.Self?.ExtendedProperty("System.Volume.BitLockerProtection");
            }
            finally
            {
                System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell);
            }
        });

        return Convert.ToInt32(state ?? 0) switch
        {
            1 or 3 or 5 => new SecurityCheck(title, CheckStatus.Good, $"Drive {drive.TrimEnd('\\')} is encrypted, so a stolen PC doesn't expose your files."),
            2 or 4 or 6 => new SecurityCheck(title, CheckStatus.Warning,
                $"Drive {drive.TrimEnd('\\')} is not encrypted. If the PC is lost or stolen, its files can be read.", "Open settings", "open:ms-settings:deviceencryption"),
            _ => new SecurityCheck(title, CheckStatus.Unknown, "BitLocker is not available on this edition of Windows."),
        };
    }

    private static SecurityCheck MemoryIntegrityCheck()
    {
        const string title = "Memory integrity";
        var enabled = ReadLocalMachine(@"SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity", "Enabled");
        return enabled is int v && v == 1
            ? new SecurityCheck(title, CheckStatus.Good, "Core isolation keeps malicious drivers out of the heart of Windows.")
            : new SecurityCheck(title, CheckStatus.Warning, "Memory integrity (core isolation) is off. Turning it on blocks malicious drivers.",
                "Open settings", "open:windowsdefender://coreisolation");
    }

    private static SecurityCheck SmartScreenCheck()
    {
        const string title = "SmartScreen";
        var policy = ReadLocalMachine(@"SOFTWARE\Policies\Microsoft\Windows\System", "EnableSmartScreen");
        var setting = ReadLocalMachine(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer", "SmartScreenEnabled") as string;
        bool off = policy is int p && p == 0 || string.Equals(setting, "Off", StringComparison.OrdinalIgnoreCase);
        return off
            ? new SecurityCheck(title, CheckStatus.Warning, "SmartScreen is off, so Windows won't warn you about unsafe downloads and apps.",
                "Open settings", "open:windowsdefender://appbrowser")
            : new SecurityCheck(title, CheckStatus.Good, "Windows warns you before you run unknown or unsafe apps and downloads.");
    }

    // ---------- Actions ----------

    /// <summary>Makes File Explorer show file extensions (current user only, no admin needed).</summary>
    public static void ShowFileExtensions()
    {
        using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced");
        key.SetValue("HideFileExt", 0, RegistryValueKind.DWord);
        NativeMethods.SHChangeNotify(NativeMethods.SHCNE_ASSOCCHANGED, 0, IntPtr.Zero, IntPtr.Zero);
    }

    /// <summary>Runs Microsoft Defender's command-line tool and returns a short summary of what it printed.</summary>
    public static async Task<string> RunDefenderAsync(string arguments, int timeoutMs)
    {
        var exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Windows Defender", "MpCmdRun.exe");
        if (!File.Exists(exe))
        {
            return "Microsoft Defender was not found on this PC.";
        }

        var (exitCode, output) = await ProcessRunner.RunAsync(exe, arguments, timeoutMs);
        if (exitCode == -1 && string.IsNullOrEmpty(output))
        {
            return "Microsoft Defender did not finish in time.";
        }

        var lines = output
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .TakeLast(6);
        var summary = string.Join(Environment.NewLine, lines);
        return string.IsNullOrWhiteSpace(summary) ? $"Finished (exit code {exitCode})." : summary;
    }

    // ---------- Helpers ----------

    /// <summary>Security Center product state: bit 0x1000 means the product is turned on.</summary>
    private static bool IsProductOn(long state) => (state & 0x1000) != 0;

    private static object? ReadLocalMachine(string path, string name)
    {
        try
        {
            using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = hklm.OpenSubKey(path);
            return key?.GetValue(name);
        }
        catch
        {
            return null;
        }
    }

    private static StatusData Parse(string output)
    {
        var data = new StatusData();
        int start = output.IndexOf('{');
        if (start < 0)
        {
            return data;
        }

        try
        {
            using var doc = JsonDocument.Parse(output[start..]);
            var root = doc.RootElement;

            if (root.TryGetProperty("Defender", out var def) && def.ValueKind == JsonValueKind.Object)
            {
                data.HasDefender = true;
                data.RealTime = def.TryGetProperty("RealTime", out var rt) && rt.ValueKind == JsonValueKind.True;
                if (def.TryGetProperty("SigAge", out var sig) && sig.TryGetInt32(out var sigAge))
                {
                    data.SignatureAge = sigAge;
                }

                if (def.TryGetProperty("QuickScanAge", out var qs) && qs.TryGetInt64(out var qsAge))
                {
                    data.QuickScanAge = qsAge;
                }

                if (def.TryGetProperty("Mode", out var mode) && mode.ValueKind == JsonValueKind.String)
                {
                    data.Mode = mode.GetString() ?? string.Empty;
                }
            }

            data.Antivirus = ReadProducts(root, "AV");
            data.Firewalls = ReadProducts(root, "FW");

            if (root.TryGetProperty("LastUpdate", out var lu) && lu.ValueKind == JsonValueKind.String &&
                DateTime.TryParseExact(lu.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            {
                data.LastUpdate = date;
            }
        }
        catch
        {
            // Unreadable output: checks will show "Unknown".
        }

        return data;
    }

    private static List<(string Name, long State)> ReadProducts(JsonElement root, string property)
    {
        var list = new List<(string, long)>();
        if (!root.TryGetProperty(property, out var element))
        {
            return list;
        }

        IEnumerable<JsonElement> items = element.ValueKind switch
        {
            JsonValueKind.Array => element.EnumerateArray(),
            JsonValueKind.Object => new[] { element },
            _ => Array.Empty<JsonElement>(),
        };

        foreach (var item in items)
        {
            var name = item.TryGetProperty("Name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() ?? "" : "";
            long state = item.TryGetProperty("State", out var s) && s.TryGetInt64(out var v) ? v : 0;
            if (!string.IsNullOrWhiteSpace(name))
            {
                list.Add((name, state));
            }
        }

        return list;
    }
}
