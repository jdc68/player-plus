using System.IO;
using System.Globalization;
using PlayerPlus.Core.Instance;

namespace PlayerPlus.App;

internal static class PerfLog
{
    public const string Variable = "PLAYERPLUS_PERF_LOG";

    private static readonly string? Path = Environment.GetEnvironmentVariable(Variable);
    private static readonly Lock Gate = new();

    public static void Received(OpenRequest request)
    {
        if (Path == null || request.ClientStartedAt == 0) return;
        var ms = (DateTime.UtcNow.ToFileTimeUtc() - request.ClientStartedAt) / 10_000.0;
        Write(string.Create(CultureInfo.InvariantCulture, $"received\tclient_to_server_ms={ms:F1}\tfiles={request.Files.Count}"));
    }

    private static void Write(string line)
    {
        lock (Gate)
        {
            try
            {
                File.AppendAllText(Path!, line + Environment.NewLine);
            }
            catch (IOException)
            {
            }
        }
    }
}
