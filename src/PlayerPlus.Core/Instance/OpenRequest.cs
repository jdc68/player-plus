using System.Text.Json;

namespace PlayerPlus.Core.Instance;

public sealed record OpenRequest(string Command, string WorkingDirectory, IReadOnlyList<string> Args, long ClientStartedAt)
{
    public const int Version = 1;
    // a list of 100 000 long paths fits
    public const int MaxBytes = 64 << 20;
    public const string OpenListCommand = "open-list";
    public const string PreviewCommand = "preview";
    public const string PreviewCloseCommand = "preview-close";
    public const string BackgroundFlag = "--background";
    public const string ExitFlag = "--exit";
    // a folder opens with its subfolders; the client adds it while Shift is down
    public const string SubfoldersFlag = "--subfolders";
    public const string CrashTestFlag = "--crash-test";
    // the installer's steps, run by PlayerPlus.App.exe itself and never passed on to a running player
    public const string SetupFlag = "--setup";
    public const string UninstallFlag = "--uninstall";

    public PeerList? List { get; init; }

    // the client reached its code, then got the pipe; 0 when it doesn't say
    public long ClientEnteredAt { get; init; }

    public long ClientConnectedAt { get; init; }

    // the client waits for a line back
    public bool WantsReply { get; init; }

    public IReadOnlyList<string> Files =>
        Args.Where(a => !string.IsNullOrWhiteSpace(a) && !a.StartsWith("--", StringComparison.Ordinal)).Select(Resolve).ToList();

    public bool HasFlag(string flag) => Args.Contains(flag, StringComparer.OrdinalIgnoreCase);

    public static OpenRequest FromCommandLine(string[] args, long clientStartedAt) =>
        new("open", Environment.CurrentDirectory, args, clientStartedAt);

    // client.c writes the same line
    public byte[] ToUtf8()
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream))
        {
            w.WriteStartObject();
            w.WriteNumber("v", Version);
            w.WriteString("cmd", Command);
            w.WriteString("cwd", WorkingDirectory);
            w.WriteStartArray("args");
            foreach (var a in Args) w.WriteStringValue(a);
            w.WriteEndArray();
            w.WriteNumber("t", ClientStartedAt);
            w.WriteEndObject();
        }
        stream.WriteByte((byte)'\n');
        return stream.ToArray();
    }

    public static OpenRequest? Parse(ReadOnlySpan<byte> utf8)
    {
        try
        {
            var reader = new Utf8JsonReader(utf8);
            using var doc = JsonDocument.ParseValue(ref reader);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("v", out var v) || v.GetInt32() != Version)
                return null;
            var args = root.TryGetProperty("args", out var a) && a.ValueKind == JsonValueKind.Array
                ? a.EnumerateArray().Select(e => e.GetString() ?? "").ToArray()
                : [];
            return new OpenRequest(
                root.TryGetProperty("cmd", out var cmd) ? cmd.GetString() ?? "open" : "open",
                root.TryGetProperty("cwd", out var cwd) ? cwd.GetString() ?? "" : "",
                args,
                Ticks(root, "t"))
            {
                ClientEnteredAt = Ticks(root, "t_main"),
                ClientConnectedAt = Ticks(root, "t_pipe"),
                List = ParseList(root),
                WantsReply = Flag(root, "reply"),
            };
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    private static PeerList? ParseList(JsonElement root)
    {
        if (Text(root, "cmd") is not (OpenListCommand or PreviewCommand)) return null;
        var from = Text(root, "from");
        return new PeerList(
            root.TryGetProperty("files", out _) ? Paths(root, "files") : null,
            Text(root, "current") is { } c && Path.IsPathFullyQualified(c) ? c : null,
            Paths(root, "selected"),
            Text(root, "title"),
            Flag(root, "slideshow"),
            PeerMessages.IsPeerPipe(from) ? from : null,
            Flag(root, "sync"),
            root.TryGetProperty("bounds", out var b) && b.ValueKind == JsonValueKind.Array && b.GetArrayLength() == 4
                ? b.EnumerateArray().Select(n => n.GetInt32()).ToArray() : null);
    }

    private static string? Text(JsonElement root, string name) =>
        root.TryGetProperty(name, out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;

    private static long Ticks(JsonElement root, string name) =>
        root.TryGetProperty(name, out var e) && e.TryGetInt64(out var ticks) ? ticks : 0;

    private static bool Flag(JsonElement root, string name) => root.TryGetProperty(name, out var e) && e.ValueKind == JsonValueKind.True;

    private static List<string> Paths(JsonElement root, string name) =>
        root.TryGetProperty(name, out var e) && e.ValueKind == JsonValueKind.Array
            ? e.EnumerateArray().Select(p => p.GetString() ?? "").Where(Path.IsPathFullyQualified).ToList()
            : [];

    private string Resolve(string arg)
    {
        // "E:\Photos\" reaches argv as E:\Photos" plus the rest of the line (the backslash escapes the quote);
        // paths never hold quotes and Windows drops trailing spaces
        arg = arg.TrimEnd();
        if (arg.EndsWith('"')) arg = arg[..^1] + Path.DirectorySeparatorChar;
        try
        {
            return Path.IsPathFullyQualified(WorkingDirectory) ? Path.GetFullPath(arg, WorkingDirectory) : Path.GetFullPath(arg);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return arg;
        }
    }
}
