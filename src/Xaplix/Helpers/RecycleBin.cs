using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Xaplix.Helpers;

/// <summary>Moves files to the Recycle Bin, so the user can restore them.</summary>
public static class RecycleBin
{
    private const uint FO_DELETE = 0x0003;
    private const ushort FOF_SILENT = 0x0004;
    private const ushort FOF_NOCONFIRMATION = 0x0010;
    private const ushort FOF_ALLOWUNDO = 0x0040;
    private const ushort FOF_NOERRORUI = 0x0400;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public uint wFunc;
        public string pFrom;
        public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperationW(ref SHFILEOPSTRUCT lpFileOp);

    /// <summary>Sends one file or folder to the Recycle Bin. Returns false if it is in use or could not be moved.</summary>
    public static bool Send(string path) => Send(new[] { path }) == 1;

    /// <summary>
    /// Sends files to the Recycle Bin in batches, without any Windows dialogs.
    /// Returns how many of them are gone afterwards.
    /// </summary>
    public static int Send(IReadOnlyList<string> paths)
    {
        const int batchSize = 200;
        for (int i = 0; i < paths.Count; i += batchSize)
        {
            var from = new StringBuilder();
            foreach (var path in paths.Skip(i).Take(batchSize))
            {
                from.Append(path).Append('\0');
            }

            from.Append('\0');
            var op = new SHFILEOPSTRUCT
            {
                wFunc = FO_DELETE,
                pFrom = from.ToString(),
                fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI,
            };

            try
            {
                SHFileOperationW(ref op);
            }
            catch
            {
                // Counted below: whatever is still there was not moved.
            }
        }

        return paths.Count(p => !File.Exists(p) && !Directory.Exists(p));
    }
}
