using System.Windows;

namespace PlayerPlus.Spikes.Photo;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        string? outDir = null;
        var files = new List<string>();
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--selftest" && i + 1 < args.Length) outDir = args[++i];
            else files.Add(args[i]);
        }
        if (files.Count == 0)
        {
            MessageBox.Show("Usage: PhotoSpike [--selftest <dir>] <photo> [<big photo>]", "Photo spike");
            return 2;
        }
        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        return app.Run(new ViewerWindow(files, outDir));
    }
}
