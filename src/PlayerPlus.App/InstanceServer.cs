using System.IO;
using System.IO.Pipes;
using PlayerPlus.Core.Instance;

namespace PlayerPlus.App;

internal sealed class InstanceServer(string pipeName, Func<OpenRequest, Task<bool>> onRequest) : IDisposable
{
    private readonly CancellationTokenSource stop = new();

    public void Start() => _ = Task.Run(() => ListenAsync(stop.Token));

    public void Dispose()
    {
        stop.Cancel();
        stop.Dispose();
    }

    private async Task ListenAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            NamedPipeServerStream server;
            try
            {
                server = new NamedPipeServerStream(pipeName, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            }
            catch (IOException)
            {
                await Task.Delay(100, ct).ConfigureAwait(false);
                continue;
            }

            try
            {
                await server.WaitForConnectionAsync(ct).ConfigureAwait(false);
            }
            catch (Exception e) when (e is OperationCanceledException or IOException)
            {
                await server.DisposeAsync().ConfigureAwait(false);
                continue;
            }
            _ = Task.Run(() => HandleAsync(server, ct), ct);
        }
    }

    private async Task HandleAsync(NamedPipeServerStream server, CancellationToken ct)
    {
        await using var _ = server.ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[65536];
        try
        {
            int n;
            while ((n = await server.ReadAsync(chunk, ct).ConfigureAwait(false)) > 0)
            {
                buffer.Write(chunk, 0, n);
                if (buffer.Length > OpenRequest.MaxBytes) return;
                if (chunk.AsSpan(0, n).Contains((byte)'\n')) break;
            }
        }
        catch (Exception e) when (e is IOException or OperationCanceledException)
        {
            return;
        }

        var request = OpenRequest.Parse(buffer.GetBuffer().AsSpan(0, (int)buffer.Length));
        if (request == null) return;
        var accepted = await onRequest(request).ConfigureAwait(false);
        if (!request.WantsReply) return;
        try
        {
            await server.WriteAsync(PeerMessages.Reply(accepted), ct).ConfigureAwait(false);
            // closing right away would throw the line away
            server.WaitForPipeDrain();
        }
        catch (Exception e) when (e is IOException or OperationCanceledException)
        {
            // the client didn't wait
        }
    }
}
