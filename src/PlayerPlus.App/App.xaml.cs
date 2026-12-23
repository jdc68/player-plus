using System.Windows;
using PlayerPlus.Core.Diagnostics;
using PlayerPlus.Core.Instance;
using PlayerPlus.Core.Playback;
using PlayerPlus.Core.Recent;
using PlayerPlus.Core.Settings;

namespace PlayerPlus.App;

public partial class App : Application
{
    private static Task<SettingsStore>? settings;
    private static Task<RecentList>? recent;
    private static Task<PositionStore>? positions;

    // read off the UI thread while WPF starts; first use waits only if it is still running
    internal static SettingsStore Settings => settings!.Result;

    internal static RecentList Recent => recent!.Result;

    internal static PositionStore Positions => positions!.Result;

    internal static int Start(string pipeName, OpenRequest first)
    {
        settings = Task.Run(() => SettingsStore.Load(SettingsStore.DefaultFile));
        recent = Task.Run(() => RecentList.Load(RecentList.DefaultFile));
        positions = Task.Run(() => PositionStore.Load(PositionStore.DefaultFile));
        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        // the process still ends as before, with the reason written down first
        app.DispatcherUnhandledException += (_, e) => ErrorLog.Write("UI thread", e.Exception, fatal: true);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            ErrorLog.Write("Background task", e.Exception);
            e.SetObserved();
        };
        app.InitializeComponent();
        var window = new MainWindow();
        using var server = new InstanceServer(pipeName, request =>
        {
            PerfLog.Received(request);
            return app.Dispatcher.InvokeAsync(() => window.Take(request)).Task.Unwrap();
        });
        server.Start();
        app.Startup += (_, _) => window.Open(first);
        return app.Run();
    }
}
