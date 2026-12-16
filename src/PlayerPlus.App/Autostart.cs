using System.IO;
using Microsoft.Win32;

namespace PlayerPlus.App;

internal static class Autostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "Player+";

    // any entry counts, the installer may have written its own path
    public static bool IsOn
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(ValueName) is string;
        }
    }

    public static void Set(bool on)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (on)
            key.SetValue(ValueName, $"\"{Launcher()}\" --background");
        else
            key.DeleteValue(ValueName, throwOnMissingValue: false);
    }

    // the native client starts faster; without MSVC the build has none
    private static string Launcher()
    {
        var client = Path.Combine(AppContext.BaseDirectory, "PlayerPlus.exe");
        return File.Exists(client) ? client : Environment.ProcessPath!;
    }
}
