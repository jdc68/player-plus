namespace PlayerPlus.Core;

public static class AppPaths
{
    public const string ProfileVariable = "PLAYERPLUS_PROFILE";

    public static string DataFolder { get; } = ResolveDataFolder(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        Environment.GetEnvironmentVariable(ProfileVariable));

    // machine-local and safe to delete: kept out of the roaming data folder
    public static string CacheFolder { get; } = Path.Combine(ResolveDataFolder(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        Environment.GetEnvironmentVariable(ProfileVariable)), "cache");

    internal static string ResolveDataFolder(string appData, string? profile)
    {
        var root = Path.Combine(appData, "PlayerPlus");
        if (string.IsNullOrWhiteSpace(profile))
            return root;

        var name = profile.Trim();
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name is "." or "..")
            throw new ArgumentException($"Invalid profile name: {name}", nameof(profile));

        return Path.Combine(root, "profiles", name);
    }
}
