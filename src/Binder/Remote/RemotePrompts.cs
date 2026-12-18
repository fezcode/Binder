using Binder.Core.Remote;
using Binder.Operations;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Binder;

/// <summary>Shows a connection's questions as modals on a Binder window's UI thread. Nothing typed is kept.</summary>
internal sealed class RemotePrompts(MainWindow? window) : IRemotePrompts
{
    private Task<T> OnWindow<T>(Func<XamlRoot, Task<T>> ask, T whenNoWindow)
    {
        if (window?.Content?.XamlRoot is not { } || window.DispatcherQueue is not { } queue) return Task.FromResult(whenNoWindow);
        var answer = new TaskCompletionSource<T>();
        if (!queue.TryEnqueue(async () =>
        {
            try { answer.SetResult(await ask(window.Content.XamlRoot)); }
            catch (Exception e) { answer.SetException(e); }
        })) answer.SetResult(whenNoWindow);
        return answer.Task;
    }

    public Task<bool> TrustNewHostAsync(string host, int port, string keyType, string fingerprint) =>
        OnWindow(root => RemoteDialogs.TrustHostAsync(root, host, port, keyType, fingerprint), false);

    public Task HostChangedAsync(string host, int port, string keyType, string fingerprint) =>
        OnWindow(async root => { await RemoteDialogs.HostChangedAsync(root, host, port, keyType, fingerprint); return 0; }, 0);

    public Task<string?> AskSecretAsync(string server, string prompt, bool echo) =>
        OnWindow(root => RemoteDialogs.AskSecretAsync(root, server, prompt, echo), (string?)null);
}

/// <summary>The modals a server connection needs.</summary>
internal static class RemoteDialogs
{
    private static string HostName(string host, int port) => port == 22 ? host : $"{host}:{port}";

    public static Task<bool> TrustHostAsync(XamlRoot root, string host, int port, string keyType, string fingerprint) =>
        Dialogs.Create(root, $"Connect to {HostName(host, port)} for the first time?",
            $"Binder hasn't seen this server before. Its {keyType} key fingerprint is\n{fingerprint}\n\nIf this matches what the server's owner gave you, trust it. It is then added to your known_hosts, so ssh trusts it too.",
            glyph: "\uE72E", accept: "Trust", width: 480).ShowAsync();

    public static Task HostChangedAsync(XamlRoot root, string host, int port, string keyType, string fingerprint) =>
        Dialogs.Create(root, $"The identity of {HostName(host, port)} has changed",
            $"The server presented a different {keyType} key ({fingerprint}) from the one in your known_hosts. Someone could be intercepting the connection, so Binder didn't connect.\n\nIf the server was reinstalled or its keys were changed on purpose, remove the old key with\nssh-keygen -R {(port == 22 ? host : $"[{host}]:{port}")}\nand connect again.",
            glyph: "\uE7BA", accept: null, cancel: "Close", width: 500, alarm: true).ShowAsync();

    public static async Task<string?> AskSecretAsync(XamlRoot root, string server, string prompt, bool echo)
    {
        Control box = echo
            ? new TextBox { PlaceholderText = "", Width = 360 }
            : new PasswordBox { Width = 360 };
        var modal = Dialogs.Create(root, $"Sign in to {server}", prompt, box, glyph: "\uE72E", accept: "Sign In", focus: box);
        bool ok = await modal.ShowAsync();
        string? answer = ok ? box switch { PasswordBox p => p.Password, TextBox t => t.Text, _ => null } : null;
        if (box is PasswordBox pb) pb.Password = ""; // don't leave it in the control
        return answer;
    }
}
