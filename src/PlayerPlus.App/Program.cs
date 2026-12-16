using System.IO;
using System.IO.Pipes;
using System.Runtime.CompilerServices;
using PlayerPlus.Core;
using PlayerPlus.Core.Instance;
using PlayerPlus.Interop;

namespace PlayerPlus.App;

internal static class Program
{
    private const int ConnectTimeoutMs = 5000;

    // no WPF types here: a second instance must exit before WPF loads
    [STAThread]
    private static int Main(string[] args)
    {
        if (User32.IsShiftDown()) args = [.. args, OpenRequest.SubfoldersFlag];
        var request = OpenRequest.FromCommandLine(args, Kernel32.CurrentProcessCreationTime());
        var profile = Environment.GetEnvironmentVariable(AppPaths.ProfileVariable);
        var pipe = InstanceNames.Pipe(Kernel32.CurrentSessionId(), profile);
        using var mutex = new Mutex(true, InstanceNames.Mutex(profile), out var first);
        if (!first) return SendToRunning(pipe, request) ? 0 : 1;
        if (request.HasFlag(OpenRequest.ExitFlag)) return 0;
        return Run(pipe, request);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Run(string pipe, OpenRequest request) => App.Start(pipe, request);

    private static bool SendToRunning(string pipe, OpenRequest request)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", pipe, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            client.Connect(ConnectTimeoutMs);
            if (Kernel32.GetNamedPipeServerProcessId(client.SafePipeHandle.DangerousGetHandle(), out var pid))
                User32.AllowSetForegroundWindow(pid);
            client.Write(request.ToUtf8());
            return true;
        }
        catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
