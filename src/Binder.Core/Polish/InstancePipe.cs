using System.IO.Pipes;
using System.Text;

namespace Binder.Core.Polish;

/// <summary>How a hand-off to a running Binder went.</summary>
public enum HandOff
{
    /// <summary>No running instance answered (none yet, or still starting): trying again or starting is safe.</summary>
    NoInstance,
    /// <summary>The running instance handled it.</summary>
    Done,
    /// <summary>It said no.</summary>
    Declined,
    /// <summary>It received the request but didn't confirm in time (hung). Never send it again: it may still act.</summary>
    Unconfirmed,
}

/// <summary>
/// Lets a new Binder launch hand its folder to the instance already running, which opens a window for it instantly;
/// the new process then exits. The running instance must confirm it handled the path, so a hung instance is never
/// mistaken for a successful hand-off (the new launch then starts normally).
/// </summary>
public sealed class InstancePipe(string name)
{
    private const string Ack = "ok", Nack = "no";

    /// <param name="onPath">Called on a pool thread; return true once the path has been accepted.</param>
    public IDisposable Serve(Func<string, bool> onPath)
    {
        var stop = new CancellationTokenSource();
        _ = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                NamedPipeServerStream? server = null;
                try
                {
                    server = new NamedPipeServerStream(name, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                        PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                    await server.WaitForConnectionAsync(stop.Token);
                    var connected = server;
                    server = null;
                    _ = Task.Run(() => Handle(connected, onPath, stop.Token)); // a slow handler never blocks the next caller
                }
                catch (OperationCanceledException) { break; }
                catch (IOException) { await Task.Delay(100); }
                finally { server?.Dispose(); }
            }
        });
        return new Stopper(stop);
    }

    private static async Task Handle(NamedPipeServerStream server, Func<string, bool> onPath, CancellationToken ct)
    {
        using (server)
        {
            try
            {
                using var reader = new StreamReader(server, Encoding.UTF8, leaveOpen: true);
                if (await reader.ReadLineAsync(ct) is not { } path) return;
                bool accepted = onPath(path);
                using var writer = new StreamWriter(server, new UTF8Encoding(false), leaveOpen: true);
                await writer.WriteLineAsync(accepted ? Ack : Nack);
                await writer.FlushAsync(ct);
            }
            catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException) { }
        }
    }

    /// <returns>True if a running instance received the path and confirmed it within <paramref name="timeout"/>.</returns>
    public static bool TrySend(string name, string path, TimeSpan timeout) => Send(name, path, timeout, timeout, sharedDeadline: true) == HandOff.Done;

    /// <summary>
    /// Sends <paramref name="path"/> once. <paramref name="connect"/> bounds finding the instance; once it has the
    /// path, <paramref name="reply"/> bounds waiting for it to act (a cold instance takes seconds to open its first
    /// window, and giving up early used to make the caller resend and open the folder twice, then once more itself).
    /// </summary>
    public static HandOff Send(string name, string path, TimeSpan connect, TimeSpan reply) => Send(name, path, connect, reply, sharedDeadline: false);

    private static HandOff Send(string name, string path, TimeSpan connect, TimeSpan reply, bool sharedDeadline)
    {
        var start = DateTime.UtcNow;
        NamedPipeClientStream client;
        try
        {
            client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            client.Connect((int)connect.TotalMilliseconds);
        }
        catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException) { return HandOff.NoInstance; }
        using (client)
        {
            try
            {
                // Let the running instance bring its new window to the front (we are the foreground launch).
                AllowSetForegroundWindow(-1);
                using var writer = new StreamWriter(client, new UTF8Encoding(false), leaveOpen: true);
                writer.WriteLine(path);
                writer.Flush();
            }
            catch (IOException) { return HandOff.NoInstance; } // gone before it read anything
            try
            {
                using var reader = new StreamReader(client, Encoding.UTF8, leaveOpen: true);
                var answer = reader.ReadLineAsync();
                var left = sharedDeadline ? start + reply - DateTime.UtcNow : reply;
                if (left <= TimeSpan.Zero || !answer.Wait(left)) return HandOff.Unconfirmed;
                return answer.Result switch { Ack => HandOff.Done, Nack => HandOff.Declined, _ => HandOff.Unconfirmed };
            }
            catch (Exception e) when (e is IOException or AggregateException or ObjectDisposedException) { return HandOff.Unconfirmed; }
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(int processId);

    private sealed class Stopper(CancellationTokenSource stop) : IDisposable
    {
        public void Dispose() => stop.Cancel();
    }
}
