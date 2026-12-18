using Microsoft.Win32;
using PlayerPlus.Core.Formats;

namespace PlayerPlus.Core.Setup;

// per-user, under HKCU: Open with for every format of 2.3, an entry in Default apps and a verb on folders.
// Windows lets only the user pick the default app, so nothing here takes a format over.
public static class FileAssociations
{
    public const string RegisteredName = "Player+";
    public const string FolderVerb = "PlayerPlus.play";
    public const string FolderVerbText = "Play in Player+";
    private const string Classes = @"Software\Classes";
    private const string AppKey = @"Software\PlayerPlus";
    private const string CapabilitiesKey = AppKey + @"\Capabilities";
    private const string RegisteredApps = @"Software\RegisteredApplications";

    public static readonly MediaKind[] Kinds = [MediaKind.Photo, MediaKind.Video, MediaKind.Audio];

    public static string ProgId(MediaKind kind) => $"PlayerPlus.{kind}";

    public static IEnumerable<string> ExtensionsOf(MediaKind kind) =>
        MediaFormats.Extensions.Where(e => e.Value == kind).Select(e => e.Key).Order(StringComparer.OrdinalIgnoreCase);

    public static IEnumerable<string> AllExtensions => Kinds.SelectMany(ExtensionsOf);

    public static string IconFile(string iconFolder, MediaKind kind) => Path.Combine(iconFolder, $"{kind.ToString().ToLowerInvariant()}.ico");

    private static string Command(string launcher) => $"\"{launcher}\" \"%1\"";

    public static void Register(RegistryKey user, string launcher, string iconFolder)
    {
        var appIcon = Path.Combine(iconFolder, "app.ico");
        foreach (var kind in Kinds)
        {
            using var prog = user.CreateSubKey($@"{Classes}\{ProgId(kind)}");
            prog.SetValue("", $"{kind} file (Player+)");
            prog.SetValue("FriendlyTypeName", $"{kind} file");
            using (var icon = prog.CreateSubKey("DefaultIcon")) icon.SetValue("", IconFile(iconFolder, kind));
            using (var command = prog.CreateSubKey(@"shell\open\command")) command.SetValue("", Command(launcher));

            foreach (var ext in ExtensionsOf(kind))
            {
                using var openWith = user.CreateSubKey($@"{Classes}\{ext}\OpenWithProgids");
                openWith.SetValue(ProgId(kind), "");
            }
        }

        // the entry Open with shows for the exe itself
        using (var app = user.CreateSubKey($@"{Classes}\Applications\{Path.GetFileName(launcher)}"))
        {
            app.SetValue("FriendlyAppName", RegisteredName);
            using (var icon = app.CreateSubKey("DefaultIcon")) icon.SetValue("", appIcon);
            using (var command = app.CreateSubKey(@"shell\open\command")) command.SetValue("", Command(launcher));
            using var types = app.CreateSubKey("SupportedTypes");
            foreach (var ext in AllExtensions) types.SetValue(ext, "");
        }

        using (var caps = user.CreateSubKey(CapabilitiesKey))
        {
            caps.SetValue("ApplicationName", RegisteredName);
            caps.SetValue("ApplicationDescription", "Photos, video and music in one window");
            caps.SetValue("ApplicationIcon", appIcon);
            using var files = caps.CreateSubKey("FileAssociations");
            foreach (var kind in Kinds)
            {
                foreach (var ext in ExtensionsOf(kind)) files.SetValue(ext, ProgId(kind));
            }
        }
        using (var registered = user.CreateSubKey(RegisteredApps))
            registered.SetValue(RegisteredName, CapabilitiesKey);

        using var verb = user.CreateSubKey($@"{Classes}\Directory\shell\{FolderVerb}");
        verb.SetValue("MUIVerb", FolderVerbText);
        verb.SetValue("Icon", appIcon);
        using (var command = verb.CreateSubKey("command")) command.SetValue("", Command(launcher));
    }

    // leaves what other apps put next to ours, and only deletes the app's own keys
    public static void Unregister(RegistryKey user, string launcherName)
    {
        foreach (var kind in Kinds)
        {
            user.DeleteSubKeyTree($@"{Classes}\{ProgId(kind)}", throwOnMissingSubKey: false);
            foreach (var ext in ExtensionsOf(kind))
            {
                using var openWith = user.OpenSubKey($@"{Classes}\{ext}\OpenWithProgids", writable: true);
                openWith?.DeleteValue(ProgId(kind), throwOnMissingValue: false);
            }
        }
        user.DeleteSubKeyTree($@"{Classes}\Applications\{launcherName}", throwOnMissingSubKey: false);
        user.DeleteSubKeyTree(CapabilitiesKey, throwOnMissingSubKey: false);
        bool empty;
        using (var app = user.OpenSubKey(AppKey)) empty = app is { SubKeyCount: 0, ValueCount: 0 };
        if (empty) user.DeleteSubKey(AppKey, throwOnMissingSubKey: false);
        using (var registered = user.OpenSubKey(RegisteredApps, writable: true))
            registered?.DeleteValue(RegisteredName, throwOnMissingValue: false);
        user.DeleteSubKeyTree($@"{Classes}\Directory\shell\{FolderVerb}", throwOnMissingSubKey: false);
    }

    // registered, and pointing at this launcher, not at a copy that moved or went away
    public static bool IsRegistered(RegistryKey user, string launcher)
    {
        using var registered = user.OpenSubKey(RegisteredApps);
        if (registered?.GetValue(RegisteredName) is not string) return false;
        foreach (var kind in Kinds)
        {
            using var command = user.OpenSubKey($@"{Classes}\{ProgId(kind)}\shell\open\command");
            if (!string.Equals(command?.GetValue("") as string, Command(launcher), StringComparison.OrdinalIgnoreCase)) return false;
        }
        return true;
    }
}
