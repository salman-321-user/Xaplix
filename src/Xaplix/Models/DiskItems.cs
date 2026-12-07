using System.IO;
using Xaplix.Core;
using Xaplix.Helpers;

namespace Xaplix.Models;

/// <summary>A big file found by the large file finder.</summary>
public sealed class LargeFile : ObservableObject
{
    private string _status = string.Empty;

    public LargeFile(string path, long size, DateTime modified, bool isProtected)
    {
        Path = path;
        Size = size;
        Modified = modified;
        IsProtected = isProtected;
    }

    public string Path { get; }
    public string Name => System.IO.Path.GetFileName(Path);
    public string Folder => System.IO.Path.GetDirectoryName(Path) ?? string.Empty;
    public long Size { get; }
    public string SizeText => ByteFormatter.Format(Size);
    public DateTime Modified { get; }
    public string ModifiedText => "Changed " + Modified.ToString("d MMM yyyy");

    /// <summary>Kind of file, such as "Video" or "Disk image", from its extension.</summary>
    public string Kind => FileKinds.Describe(Path);

    /// <summary>Part of an installed program: deleting it would break that program, so it can only be shown.</summary>
    public bool IsProtected { get; }
    public bool CanDelete => !IsProtected;

    public double SizeShare { get; set; }

    public string Status
    {
        get => _status;
        set => SetProperty(ref _status, value);
    }
}

/// <summary>A top-level folder and how much space it holds.</summary>
public sealed record FolderSize(string Name, string Path, long Size)
{
    public string SizeText => ByteFormatter.Format(Size);
    public double SizeShare { get; set; }
}

/// <summary>One copy in a group of identical files.</summary>
public sealed class DuplicateFile : ObservableObject
{
    private bool _isSelected;

    public DuplicateFile(string path, DateTime modified, bool isProtected)
    {
        Path = path;
        Modified = modified;
        IsProtected = isProtected;
    }

    public string Path { get; }
    public DateTime Modified { get; }
    public string ModifiedText => Modified.ToString("d MMM yyyy, HH:mm");
    public bool IsProtected { get; }
    public bool CanSelect => !IsProtected;

    /// <summary>Ticked copies are moved to the Recycle Bin.</summary>
    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value && !IsProtected);
    }
}

/// <summary>Files with exactly the same contents.</summary>
public sealed class DuplicateGroup
{
    public DuplicateGroup(long size, List<DuplicateFile> files)
    {
        Size = size;
        Files = files;
    }

    public long Size { get; }
    public List<DuplicateFile> Files { get; }
    public string Name => System.IO.Path.GetFileName(Files[0].Path);
    public string Kind => FileKinds.Describe(Files[0].Path);
    public string Summary => $"{Files.Count} copies · {ByteFormatter.Format(Size)} each";
    public long WastedBytes => Size * (Files.Count - 1);
    public string WastedText => ByteFormatter.Format(WastedBytes) + " extra";
}

public static class FileKinds
{
    private static readonly Dictionary<string, string> Kinds = new(StringComparer.OrdinalIgnoreCase)
    {
        [".mp4"] = "Video", [".mkv"] = "Video", [".avi"] = "Video", [".mov"] = "Video", [".wmv"] = "Video", [".webm"] = "Video", [".m4v"] = "Video",
        [".mp3"] = "Music", [".wav"] = "Music", [".flac"] = "Music", [".m4a"] = "Music", [".aac"] = "Music", [".ogg"] = "Music",
        [".jpg"] = "Picture", [".jpeg"] = "Picture", [".png"] = "Picture", [".gif"] = "Picture", [".heic"] = "Picture", [".raw"] = "Picture", [".psd"] = "Picture", [".webp"] = "Picture",
        [".iso"] = "Disk image", [".img"] = "Disk image", [".vhd"] = "Disk image", [".vhdx"] = "Disk image", [".vmdk"] = "Disk image", [".vdi"] = "Disk image",
        [".zip"] = "Archive", [".rar"] = "Archive", [".7z"] = "Archive", [".tar"] = "Archive", [".gz"] = "Archive", [".cab"] = "Archive",
        [".exe"] = "Installer", [".msi"] = "Installer", [".msix"] = "Installer", [".appx"] = "Installer",
        [".pdf"] = "Document", [".docx"] = "Document", [".doc"] = "Document", [".xlsx"] = "Document", [".pptx"] = "Document", [".txt"] = "Document",
        [".log"] = "Log file", [".dmp"] = "Crash dump", [".bak"] = "Backup", [".tmp"] = "Temporary file",
    };

    public static string Describe(string path) =>
        Kinds.TryGetValue(Path.GetExtension(path), out var kind) ? kind : "File";
}
