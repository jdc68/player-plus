using System.Text.Json;

namespace PlayerPlus.Core.Instance;

// docs/ipc.md: what Explorer+ asks for beyond a plain open
public sealed record PeerList(
    IReadOnlyList<string>? Files,
    string? Current,
    IReadOnlyList<string> Selected,
    string? Title,
    bool Slideshow,
    string? From,
    bool Sync,
    IReadOnlyList<int>? Bounds);

public sealed record DeletedFile(string Path, string? Bin);

// what Player+ sends back to Explorer+
public static class PeerMessages
{
    private const string PeerApp = "ExplorerPlus.";

    // a player in a profile talks to the Explorer+ of the same profile
    public static string DefaultPipe(uint sessionId, string? profile) => PeerApp + InstanceNames.Pipe(sessionId, profile)["PlayerPlus.".Length..];

    public static bool IsPeerPipe(string? name) => name != null && name.StartsWith(PeerApp, StringComparison.Ordinal) && !name.Contains('\\');

    public static byte[] SelectSync(string path) => Line("select-sync", w => w.WriteString("path", path));

    public static byte[] PreviewClosed() => Line("preview-closed", _ => { });

    public static byte[] Deleted(IReadOnlyList<DeletedFile> files) => Line("deleted", w =>
    {
        w.WriteStartArray("items");
        foreach (var f in files)
        {
            w.WriteStartObject();
            w.WriteString("path", f.Path);
            if (f.Bin != null) w.WriteString("bin", f.Bin);
            w.WriteEndObject();
        }
        w.WriteEndArray();
    });

    public static byte[] Reply(bool ok) => Line(null, w => w.WriteBoolean("ok", ok));

    private static byte[] Line(string? command, Action<Utf8JsonWriter> body)
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream))
        {
            w.WriteStartObject();
            w.WriteNumber("v", OpenRequest.Version);
            if (command != null) w.WriteString("cmd", command);
            body(w);
            w.WriteEndObject();
        }
        stream.WriteByte((byte)'\n');
        return stream.ToArray();
    }
}
