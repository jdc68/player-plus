using System.Reflection;

namespace PlayerPlus.Core;

public static class AppInfo
{
    public const string Name = "Player+";

    public const string Repository = "jdc68/player-plus";

    public static string RepositoryUrl => $"https://github.com/{Repository}";

    // 0.1.2; the SDK appends +commit, kept apart
    public static string Version { get; }

    public static string? Commit { get; }

    static AppInfo()
    {
        var info = (Assembly.GetEntryAssembly() ?? typeof(AppInfo).Assembly)
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";
        var plus = info.IndexOf('+');
        Version = plus < 0 ? info : info[..plus];
        Commit = plus < 0 ? null : info[(plus + 1)..];
    }
}
