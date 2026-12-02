using System.IO.Pipes;
using System.Text;

namespace Binder.Core.Polish;

/// <summary>
/// Lets a new Binder launch hand its folder to the instance already running in the background, which opens
/// a window for it instantly; the new process then exits.
/// </summary>
public sealed class InstancePipe(string name)
{
    public IDisposable Serve(Action<string> onPath)
    {
        var stop = new CancellationTokenSource();
        _ = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    using var server = new NamedPipeServerStream(name, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                    await server.WaitForConnectionAsync(stop.Token);
                    using var reader = new StreamReader(server, Encoding.UTF8);
                    if (await reader.ReadLineAsync(stop.Token) is { Length: > 0 } path) onPath(path);
                }
                catch (OperationCanceledException) { break; }
                catch (IOException) { await Task.Delay(100); }
            }
        });
        return new Stopper(stop);
    }

    /// <returns>True if a running instance received the path.</returns>
    public static bool TrySend(string name, string path, TimeSpan timeout)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", name, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            client.Connect((int)timeout.TotalMilliseconds);
            using var writer = new StreamWriter(client, new UTF8Encoding(false));
            writer.WriteLine(path);
            // Let the running instance bring its new window to the front (we are the foreground launch).
            AllowSetForegroundWindow(-1);
            writer.Flush();
            return true;
        }
        catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException) { return false; }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(int processId);

    private sealed class Stopper(CancellationTokenSource stop) : IDisposable
    {
        public void Dispose() => stop.Cancel();
    }
}
