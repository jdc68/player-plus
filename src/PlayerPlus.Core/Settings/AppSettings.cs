using System.Text.Json;
using System.Text.Json.Serialization;

namespace PlayerPlus.Core.Settings;

public sealed class AppSettings
{
    // closing the window hides it, the next open is instant
    public bool KeepRunning { get; set; } = true;

    public bool ShowPanel { get; set; } = true;

    public bool IncludeSubfolders { get; set; }
}

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true)]
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class SettingsJson : JsonSerializerContext;
