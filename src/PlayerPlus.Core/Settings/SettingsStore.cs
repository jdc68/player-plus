using System.Text.Json;

namespace PlayerPlus.Core.Settings;

public sealed class SettingsStore
{
    private SettingsStore(string file, AppSettings current)
    {
        File = file;
        Current = current;
    }

    public static string DefaultFile => Path.Combine(AppPaths.DataFolder, "settings.json");

    public string File { get; }

    public AppSettings Current { get; }

    // a missing or broken file gives the defaults; the next save writes a good one
    public static SettingsStore Load(string file)
    {
        try
        {
            using var stream = System.IO.File.OpenRead(file);
            var read = JsonSerializer.Deserialize(stream, SettingsJson.Default.AppSettings);
            return new SettingsStore(file, read ?? new AppSettings());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return new SettingsStore(file, new AppSettings());
        }
    }

    // through a temp file, so a crash mid-write never leaves half a file
    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(File)!);
        var temp = File + ".tmp";
        using (var stream = System.IO.File.Create(temp))
            JsonSerializer.Serialize(stream, Current, SettingsJson.Default.AppSettings);
        System.IO.File.Move(temp, File, overwrite: true);
    }
}
