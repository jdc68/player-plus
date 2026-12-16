using System.Globalization;
using System.IO;
using System.Windows.Media;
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
        Write($"received\tclient_to_server_ms={SinceClient(request):F1}\tfiles={request.Files.Count}");
    }

    // the frame is on screen once the second Rendering tick after Show fires
    public static void Shown(OpenRequest request)
    {
        if (Path == null || request.ClientStartedAt == 0) return;
        var ticks = 0;
        EventHandler? onRendering = null;
        onRendering = (_, _) =>
        {
            if (++ticks < 2) return;
            CompositionTarget.Rendering -= onRendering;
            Write($"shown\tclient_to_visible_ms={SinceClient(request):F1}");
        };
        CompositionTarget.Rendering += onRendering;
    }

    private static double SinceClient(OpenRequest request) =>
        (DateTime.UtcNow.ToFileTimeUtc() - request.ClientStartedAt) / 10_000.0;

    private static void Write(FormattableString line)
    {
        lock (Gate)
        {
            try
            {
                File.AppendAllText(Path!, line.ToString(CultureInfo.InvariantCulture) + Environment.NewLine);
            }
            catch (IOException)
            {
            }
        }
    }
}
