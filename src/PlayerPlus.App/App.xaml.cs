using System.Windows;
using PlayerPlus.Core.Instance;

namespace PlayerPlus.App;

public partial class App : Application
{
    internal static int Start(string pipeName, OpenRequest first)
    {
        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.InitializeComponent();
        var window = new MainWindow();
        using var server = new InstanceServer(pipeName, request =>
        {
            PerfLog.Received(request);
            app.Dispatcher.BeginInvoke(() => window.Open(request));
        });
        server.Start();
        app.Startup += (_, _) => window.Open(first);
        return app.Run();
    }
}
