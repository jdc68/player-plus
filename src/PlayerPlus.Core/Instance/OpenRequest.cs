using System.Text.Json;

namespace PlayerPlus.Core.Instance;

public sealed record OpenRequest(string Command, string WorkingDirectory, IReadOnlyList<string> Args, long ClientStartedAt)
{
    public const int Version = 1;
    public const int MaxBytes = 1 << 20;
    public const string BackgroundFlag = "--background";
    public const string ExitFlag = "--exit";
    // a folder opens with its subfolders; the client adds it while Shift is down
    public const string SubfoldersFlag = "--subfolders";
    public const string CrashTestFlag = "--crash-test";
    // the installer's steps, run by PlayerPlus.App.exe itself and never passed on to a running player
    public const string SetupFlag = "--setup";
    public const string UninstallFlag = "--uninstall";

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
                root.TryGetProperty("t", out var t) && t.TryGetInt64(out var ticks) ? ticks : 0);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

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
