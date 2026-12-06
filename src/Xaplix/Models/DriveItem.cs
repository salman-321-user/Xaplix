using Xaplix.Helpers;

namespace Xaplix.Models;

public sealed record DriveItem
{
    public DriveItem(string name, string label, long totalBytes, long freeBytes)
    {
        Name = name;
        Label = string.IsNullOrWhiteSpace(label) ? "Local Disk" : label;
        TotalBytes = totalBytes;
        FreeBytes = freeBytes;
    }

    public string Name { get; }
    public string Label { get; }
    public long TotalBytes { get; }
    public long FreeBytes { get; }

    public string Title => $"{Label} ({Name.TrimEnd('\\')})";
    public double UsedPercent => TotalBytes <= 0 ? 0 : (TotalBytes - FreeBytes) * 100.0 / TotalBytes;
    public string SpaceText => $"{ByteFormatter.Format(FreeBytes)} free of {ByteFormatter.Format(TotalBytes)}";
}
