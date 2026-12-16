using System.Text.Json;
using System.Text.Json.Serialization;

namespace PlayerPlus.Core.Settings;

public sealed class AppSettings
{
    // closing the window hides it, the next open is instant
    public bool KeepRunning { get; set; } = true;

    public bool ShowPanel { get; set; } = true;

    public bool IncludeSubfolders { get; set; }

    // decoded photos kept for instant switching
    public int PhotoCacheMb { get; set; } = 300;

    public static readonly int[] PhotoCacheChoices = [100, 300, 500, 1000];

    public long PhotoCacheBytes => Math.Clamp(PhotoCacheMb, 50, 8000) * 1024L * 1024;
}

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true)]
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class SettingsJson : JsonSerializerContext;
