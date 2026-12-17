using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using Microsoft.Win32;
using PlayerPlus.Interop;

namespace PlayerPlus.App;

internal static class FileActions
{
    private const int DropEffectCopy = 1;

    // CF_HDROP, pastes into Explorer, Telegram and mail
    public static bool Copy(IReadOnlyList<string> paths)
    {
        var files = new StringCollection();
        files.AddRange([.. paths]);
        var data = new DataObject();
        data.SetFileDropList(files);
        data.SetData("Preferred DropEffect", new MemoryStream(BitConverter.GetBytes(DropEffectCopy)));
        return Put(data);
    }

    public static bool Put(DataObject data)
    {
        // another app may hold the clipboard for a moment
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                Clipboard.SetDataObject(data, true);
                return true;
            }
            catch (COMException)
            {
                Thread.Sleep(30);
            }
        }
        return false;
    }

    // Explorer+ takes /select straight; the shell would hand some paths to File Explorer instead
    public static void ShowInFolder(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0) return;
        if (ExplorerPlusPath() is { } exe)
        {
            Process.Start(new ProcessStartInfo(exe, $"/select,\"{paths[0]}\"") { UseShellExecute = false })?.Dispose();
            return;
        }
        ShellFiles.ShowInFolder(paths);
    }

    internal static string? ExplorerPlusPath()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\ExplorerPlus\Install");
        if (key?.GetValue("Path") is not string folder) return null;
        var exe = Path.Combine(folder, "ExplorerPlus.exe");
        return File.Exists(exe) ? exe : null;
    }
}
