using System.Windows;

namespace PlayerPlus.Spikes.Airspace;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        string? source = null, selftest = null;
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--selftest" && i + 1 < args.Length) selftest = args[++i];
            else source = args[i];
        }
        source ??= "av://lavfi:testsrc2=s=1920x1080:r=60";
        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        return app.Run(new MainWindow(source, selftest));
    }
}
