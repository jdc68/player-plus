using System.IO;
using Microsoft.Win32;
using PlayerPlus.Core;

namespace PlayerPlus.App;

internal static class Autostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    // test profiles keep their own entry, the user's stays untouched
    private static readonly string ValueName = Environment.GetEnvironmentVariable(AppPaths.ProfileVariable) is { } profile
        && !string.IsNullOrWhiteSpace(profile) ? $"Player+ ({profile.Trim()})" : "Player+";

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
    internal static string Launcher()
    {
        var client = Path.Combine(AppContext.BaseDirectory, "PlayerPlus.exe");
        return File.Exists(client) ? client : Environment.ProcessPath!;
    }
}
