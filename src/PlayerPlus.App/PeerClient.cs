using System.IO;
using System.IO.Pipes;
using PlayerPlus.Interop;

namespace PlayerPlus.App;

internal static class PeerClient
{
    private const int ConnectTimeoutMs = 500;
    private static readonly Lock Gate = new();
    private static Task last = Task.CompletedTask;

    // one at a time and in order; without Explorer+ the line is dropped
    public static void Send(string pipe, byte[] line, bool giveFocus = false)
    {
        lock (Gate) last = last.ContinueWith(_ => Write(pipe, line, giveFocus), TaskScheduler.Default);
    }

    private static void Write(string pipe, byte[] line, bool giveFocus)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", pipe, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            client.Connect(ConnectTimeoutMs);
            if (giveFocus && Kernel32.GetNamedPipeServerProcessId(client.SafePipeHandle.DangerousGetHandle(), out var pid))
                User32.AllowSetForegroundWindow(pid);
            client.Write(line);
        }
        catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException)
        {
        }
    }
}
