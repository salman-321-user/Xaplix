using System.Windows.Media;
using Microsoft.Win32;
using Xaplix.Core;
using Xaplix.Helpers;

namespace Xaplix.Models;

/// <summary>Where Windows keeps an app's uninstall entry, so the app can tell when it is gone.</summary>
public sealed record UninstallKey(RegistryHive Hive, RegistryView View, string SubKeyPath);

/// <summary>A program installed on the PC, read from the Windows uninstall list.</summary>
public sealed class InstalledApp : ObservableObject
{
    private long _sizeBytes;
    private bool _sizeIsEstimate;
    private double _sizeShare;
    private ImageSource? _icon;
    private string _status = string.Empty;

    public InstalledApp(string name, string publisher, string version, DateTime? installDate, long sizeBytes,
        string installLocation, string uninstallCommand, string iconReference, UninstallKey? key)
    {
        Name = name;
        Publisher = publisher;
        Version = version;
        InstallDate = installDate;
        _sizeBytes = sizeBytes;
        InstallLocation = installLocation;
        UninstallCommand = uninstallCommand;
        IconReference = iconReference;
        Key = key;
    }

    public string Name { get; }
    public string Publisher { get; }
    public string Version { get; }
    public DateTime? InstallDate { get; }
    public string InstallLocation { get; }
    public string UninstallCommand { get; }
    public string IconReference { get; }
    public UninstallKey? Key { get; }

    /// <summary>A Microsoft Store app, removed with Remove-AppxPackage instead of an uninstaller.</summary>
    public bool IsStoreApp { get; init; }
    public string PackageFullName { get; init; } = string.Empty;

    /// <summary>For Store apps: the logo file in the app's folder.</summary>
    public string LogoPath { get; init; } = string.Empty;

    public bool HasLocation => !string.IsNullOrEmpty(InstallLocation);

    /// <summary>Publisher, version and install date on one line.</summary>
    public string Details
    {
        get
        {
            var parts = new List<string>(3);
            if (!string.IsNullOrEmpty(Publisher))
            {
                parts.Add(Publisher);
            }

            if (!string.IsNullOrEmpty(Version))
            {
                parts.Add("v" + Version);
            }

            if (InstallDate is { } date)
            {
                parts.Add("Installed " + date.ToString("d MMM yyyy"));
            }

            return string.Join("  ·  ", parts);
        }
    }

    public long SizeBytes
    {
        get => _sizeBytes;
        set
        {
            if (SetProperty(ref _sizeBytes, value))
            {
                OnPropertyChanged(nameof(SizeText));
            }
        }
    }

    /// <summary>True while the size is still being measured from the app's folder.</summary>
    public bool SizeIsEstimate
    {
        get => _sizeIsEstimate;
        set
        {
            if (SetProperty(ref _sizeIsEstimate, value))
            {
                OnPropertyChanged(nameof(SizeText));
            }
        }
    }

    public string SizeText => _sizeIsEstimate ? "Measuring…" : _sizeBytes > 0 ? ByteFormatter.Format(_sizeBytes) : "Unknown";

    /// <summary>The app's size compared with the biggest app, from 0 to 1, for the size bar.</summary>
    public double SizeShare
    {
        get => _sizeShare;
        set => SetProperty(ref _sizeShare, value);
    }

    public ImageSource? Icon
    {
        get => _icon;
        set
        {
            if (SetProperty(ref _icon, value))
            {
                OnPropertyChanged(nameof(HasIcon));
            }
        }
    }

    public bool HasIcon => _icon is not null;

    public string Status
    {
        get => _status;
        set => SetProperty(ref _status, value);
    }
}
