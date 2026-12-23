using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security;
using Microsoft.Win32;
using PlayerPlus.Core.Diagnostics;
using PlayerPlus.Core.Setup;
using PlayerPlus.Imaging;
using PlayerPlus.Interop;

namespace PlayerPlus.App;

// what the installer asks of the app after it copies the files and before it removes them; no WPF here
internal static class Setup
{
    private const string AppKey = @"Software\PlayerPlus";
    // set once Start with Windows was turned on by the first install, so an update keeps the user's choice
    private const string AutostartOffered = "AutostartOffered";

    private static string IconFolder => Path.Combine(AppContext.BaseDirectory, "Icons");

    public static int Install()
    {
        try
        {
            RegisterFiles();
            using var app = Registry.CurrentUser.CreateSubKey(AppKey);
            if (app.GetValue(AutostartOffered) == null)
            {
                Autostart.Set(true);
                app.SetValue(AutostartOffered, 1);
            }
            else if (Autostart.IsOn)
            {
                // an update may have moved the exe
                Autostart.Set(true);
            }
            return 0;
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or SecurityException)
        {
            ErrorLog.Write("Setup", e);
            return 1;
        }
    }

    public static int Uninstall()
    {
        try
        {
            Autostart.Set(false);
            using (var app = Registry.CurrentUser.OpenSubKey(AppKey, writable: true))
                app?.DeleteValue(AutostartOffered, throwOnMissingValue: false);
            FileAssociations.Unregister(Registry.CurrentUser, Path.GetFileName(Autostart.Launcher()));
            ThumbnailHandlers.Unregister(Registry.CurrentUser);
            ShellFiles.NotifyAssociationsChanged();
            return 0;
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or SecurityException)
        {
            ErrorLog.Write("Uninstall", e);
            return 1;
        }
    }

    // Windows' thumbnail process keeps our library loaded for a while, and the installer couldn't replace it
    public static void FreeThumbnails()
    {
        foreach (var process in Process.GetProcessesByName("dllhost"))
        {
            using (process)
            {
                try
                {
                    if (process.Modules.Cast<ProcessModule>().Any(m => string.Equals(m.FileName, Path.Combine(AppContext.BaseDirectory, ThumbnailHandlers.FileName), StringComparison.OrdinalIgnoreCase)))
                        process.Kill();
                }
                catch (Exception e) when (e is Win32Exception or InvalidOperationException)
                {
                }
            }
        }
    }

    public static bool FilesRegistered => FileAssociations.IsRegistered(Registry.CurrentUser, Autostart.Launcher());

    public static void RegisterFiles()
    {
        FileAssociations.Register(Registry.CurrentUser, Autostart.Launcher(), IconFolder);
        ThumbnailHandlers.Register(Registry.CurrentUser, Registry.LocalMachine, AppContext.BaseDirectory, Codecs.WindowsOpens);
        ShellFiles.NotifyAssociationsChanged();
    }

    // Windows lets only the user choose the default app; this opens Player+'s page in Default apps
    public static void OpenDefaultApps()
    {
        if (!FilesRegistered) RegisterFiles();
        var page = $"ms-settings:defaultapps?registeredAppUser={Uri.EscapeDataString(FileAssociations.RegisteredName)}";
        try
        {
            Process.Start(new ProcessStartInfo(page) { UseShellExecute = true })?.Dispose();
        }
        catch (Win32Exception)
        {
            Process.Start(new ProcessStartInfo("ms-settings:defaultapps") { UseShellExecute = true })?.Dispose();
        }
    }
}
