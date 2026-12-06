using System.Diagnostics;
using System.IO;
using System.Windows;

namespace Xaplix.Helpers;

public static class ShellHelper
{
    /// <summary>Opens a program, file, folder or URI (such as ms-settings:) with the Windows shell.</summary>
    public static void Open(string target, string? arguments = null)
    {
        try
        {
            var psi = new ProcessStartInfo(target) { UseShellExecute = true };
            if (!string.IsNullOrEmpty(arguments))
            {
                psi.Arguments = arguments;
            }

            Process.Start(psi);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Could not open \"{target}\".\n\n{ex.Message}", "Xaplix",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>Opens File Explorer with the given file selected, or the folder if the file is gone.</summary>
    public static void ShowInExplorer(string path)
    {
        if (File.Exists(path))
        {
            Open("explorer.exe", $"/select,\"{path}\"");
            return;
        }

        var folder = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder))
        {
            Open(folder);
            return;
        }

        MessageBox.Show("The file for this item could not be found:\n\n" + path, "Xaplix",
            MessageBoxButton.OK, MessageBoxImage.Information);
    }
}
