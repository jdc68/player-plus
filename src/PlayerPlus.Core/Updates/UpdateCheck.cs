using System.Text.Json;

namespace PlayerPlus.Core.Updates;

public enum UpdateState
{
    UpToDate,
    Available,
    NoReleases,
    Failed,
}

public sealed record UpdateResult(UpdateState State, string? Latest = null, string? Url = null);

public static class UpdateCheck
{
    public static string LatestReleaseApi => $"https://api.github.com/repos/{AppInfo.Repository}/releases/latest";

    public static string ReleasesUrl => $"{AppInfo.RepositoryUrl}/releases";

    // the body of GET /releases/latest; drafts and pre-releases never come from it
    public static UpdateResult Read(string json, string current)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var tag = root.TryGetProperty("tag_name", out var t) ? t.GetString() : null;
            var url = root.TryGetProperty("html_url", out var u) ? u.GetString() : null;
            if (ParseVersion(tag) is not { } latest || ParseVersion(current) is not { } mine)
                return new UpdateResult(UpdateState.Failed);
            var text = $"{latest.Major}.{latest.Minor}.{Math.Max(latest.Build, 0)}";
            return latest > mine
                ? new UpdateResult(UpdateState.Available, text, url ?? ReleasesUrl)
                : new UpdateResult(UpdateState.UpToDate, text, url);
        }
        catch (JsonException)
        {
            return new UpdateResult(UpdateState.Failed);
        }
    }

    // v0.1.2, 0.1.2 and 0.1 all count; anything after a dash or plus is ignored
    public static Version? ParseVersion(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var s = text.Trim().TrimStart('v', 'V');
        var cut = s.IndexOfAny(['-', '+', ' ']);
        if (cut >= 0) s = s[..cut];
        if (!System.Version.TryParse(s.Contains('.') ? s : s + ".0", out var v)) return null;
        return new Version(v.Major, v.Minor, Math.Max(v.Build, 0));
    }
}
