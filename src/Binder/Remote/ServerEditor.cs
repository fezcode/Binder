using Binder.Core.Remote;
using Binder.Operations;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Binder;

/// <summary>
/// Settings > Servers' Add/Edit modal. "Test Connection" signs in with the values as typed; its questions (trust this
/// server, passphrase, password) appear inside this modal, since a second modal on a window waits for the first.
/// </summary>
internal static class ServerEditor
{
    private static Brush Res(string key) => (Brush)Application.Current.Resources[key];

    /// <summary>The edited server, or null when cancelled.</summary>
    public static async Task<ServerEntry?> EditAsync(XamlRoot root, ServerEntry? existing)
    {
        TextBox Field(string header, string? text, string placeholder = "") => new() { Header = header, Text = text ?? "", PlaceholderText = placeholder };
        var name = Field("Name", existing?.Name, "Shown in the sidebar (the host if left empty)");
        var host = Field("Host", existing?.Host, "example.com or 192.168.1.20");
        var port = Field("Port", (existing?.Port ?? 22).ToString(System.Globalization.CultureInfo.InvariantCulture));
        var user = Field("User", existing?.User, Environment.UserName);
        var key = Field("Key file (optional)", existing?.KeyFile, "~/.ssh/id_ed25519, id_ecdsa or id_rsa");
        var start = Field("Start folder (optional)", existing?.StartPath, "Your login folder");
        var browse = new Button { Content = "Browse…", VerticalAlignment = VerticalAlignment.Bottom };
        var keyRow = new Grid { ColumnSpacing = 8 };
        keyRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        keyRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(browse, 1);
        keyRow.Children.Add(key);
        keyRow.Children.Add(browse);
        var hostRow = new Grid { ColumnSpacing = 8 };
        hostRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        hostRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });
        Grid.SetColumn(port, 1);
        hostRow.Children.Add(host);
        hostRow.Children.Add(port);

        var test = new Button { Content = "Test Connection" };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Res("SecondaryText"), FontSize = 12 };
        var ask = new StackPanel { Spacing = 8, Visibility = Visibility.Collapsed };
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Res("DangerBrush"), FontSize = 12, Visibility = Visibility.Collapsed };
        var body = new StackPanel
        {
            Spacing = 10,
            Children = { name, hostRow, user, keyRow, start, error, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { test } }, ask, status },
        };

        var modal = Dialogs.Create(root, existing is null ? "Add Server" : $"Edit “{existing.Name}”",
            "Connect with SFTP. Passwords and passphrases are asked at each sign-in and never saved.", body, glyph: "\uE774",
            accept: existing is null ? "Add" : "Save", focus: host, width: 480);

        ServerEntry? Read(out string? problem)
        {
            problem = null;
            string h = host.Text.Trim();
            if (h.Length == 0 || h.Any(c => char.IsWhiteSpace(c) || c is '/' or '@')) { problem = "Enter the server's host name or address."; return null; }
            if (!int.TryParse(port.Text.Trim(), out int p) || p is < 1 or > 65535) { problem = "The port is a number from 1 to 65535 (usually 22)."; return null; }
            string? s = start.Text.Trim() is { Length: > 0 } st ? "/" + st.Trim('/') : null;
            if (s is not null && RemoteLocation.Parse("sftp://h" + s) is null) { problem = "The start folder can't contain “.” or “..” parts."; return null; }
            string? k = key.Text.Trim() is { Length: > 0 } kt ? Environment.ExpandEnvironmentVariables(kt.StartsWith('~') ? Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), kt[1..]) : kt) : null;
            if (k is not null && !File.Exists(k)) { problem = $"There's no key file at {k}."; return null; }
            string u = user.Text.Trim();
            return new ServerEntry(name.Text.Trim() is { Length: > 0 } n ? n : h, h, p, u.Length > 0 ? u : null, k, s);
        }

        void Validate()
        {
            Read(out var problem);
            error.Text = problem ?? "";
            error.Visibility = problem is null || host.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            modal.CanAccept = problem is null;
            test.IsEnabled = problem is null && RemoteGate.On;
        }
        foreach (var box in new[] { name, host, port, user, key, start }) box.TextChanged += (_, _) => Validate();
        Validate();
        if (!RemoteGate.On) status.Text = "Turn on Servers to test the connection.";

        browse.Click += async (_, _) =>
        {
            var picker = new Windows.Storage.Pickers.FileOpenPicker { SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.ComputerFolder };
            picker.FileTypeFilter.Add("*");
            WinRT.Interop.InitializeWithWindow.Initialize(picker, modal.Handle);
            try { if (await picker.PickSingleFileAsync() is { } file) key.Text = file.Path; }
            catch (System.Runtime.InteropServices.COMException) { }
        };

        CancellationTokenSource? testing = null;
        test.Click += async (_, _) =>
        {
            if (Read(out _) is not { } server) return;
            testing?.Cancel();
            var mine = testing = new CancellationTokenSource();
            bool Latest() => ReferenceEquals(testing, mine); // an older test that ends later writes nothing
            test.IsEnabled = false;
            status.Foreground = Res("SecondaryText");
            status.Text = $"Connecting to {server.Host}…";
            try
            {
                string home = await RemoteGate.TestAsync(server, new InlinePrompts(ask, status, mine.Token), mine.Token);
                if (!Latest()) return;
                status.Foreground = Res("PrimaryText");
                status.Text = $"Connected. The login folder is {home}.";
            }
            catch (OperationCanceledException) { if (Latest()) status.Text = "Cancelled."; }
            catch (RemoteException e) { if (Latest()) { status.Foreground = Res("DangerBrush"); status.Text = e.Message; } }
            catch (Exception e) { App.Log("server test", e); if (Latest()) { status.Foreground = Res("DangerBrush"); status.Text = e.Message; } }
            finally { if (Latest()) { ask.Visibility = Visibility.Collapsed; ask.Children.Clear(); test.IsEnabled = true; } }
        };

        bool ok = await modal.ShowAsync();
        testing?.Cancel();
        return ok ? Read(out _) : null;
    }

    /// <summary>A connection's questions, shown in a panel of the editor (on its UI thread).</summary>
    private sealed class InlinePrompts(StackPanel panel, TextBlock status, CancellationToken ct) : IRemotePrompts
    {
        private Task<T> OnUi<T>(Func<TaskCompletionSource<T>, Task> show)
        {
            var answer = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            // Closing the editor answers "no": the connection waits on this answer on its own thread.
            ct.Register(() => answer.TrySetResult(default!));
            if (!panel.DispatcherQueue.TryEnqueue(async () =>
            {
                try { await show(answer); }
                catch (Exception e) { answer.TrySetException(e); }
            })) answer.TrySetCanceled();
            return answer.Task;
        }

        private void Show(string text, UIElement? input, params (string Label, bool Primary, Action Click)[] buttons)
        {
            panel.Children.Clear();
            panel.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 13, Foreground = (Brush)Application.Current.Resources["PrimaryText"], IsTextSelectionEnabled = true });
            if (input is not null) panel.Children.Add(input);
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            foreach (var (label, primary, click) in buttons)
            {
                var b = Dialogs.ActionButton(label, primary);
                b.Click += (_, _) => { panel.Visibility = Visibility.Collapsed; panel.Children.Clear(); click(); };
                row.Children.Add(b);
            }
            panel.Children.Add(row);
            panel.Visibility = Visibility.Visible;
            status.Text = "";
        }

        public Task<bool> TrustNewHostAsync(string host, int port, string keyType, string fingerprint) => OnUi<bool>(answer =>
        {
            Show($"Binder hasn't seen {(port == 22 ? host : $"{host}:{port}")} before. Its {keyType} key fingerprint is\n{fingerprint}\nTrust it only if this matches what the server's owner gave you; it is then added to your known_hosts.",
                null, ("Cancel", false, () => answer.TrySetResult(false)), ("Trust", true, () => answer.TrySetResult(true)));
            return Task.CompletedTask;
        });

        public Task HostChangedAsync(string host, int port, string keyType, string fingerprint) => OnUi<bool>(answer =>
        {
            Show($"The identity of {(port == 22 ? host : $"{host}:{port}")} has changed ({keyType} {fingerprint}). Someone could be intercepting the connection, so Binder won't connect. If the server's keys changed on purpose, run ssh-keygen -R {(port == 22 ? host : $"[{host}]:{port}")} and try again.",
                null, ("OK", true, () => answer.TrySetResult(true)));
            return Task.CompletedTask;
        });

        public Task<string?> AskSecretAsync(string server, string prompt, bool echo) => OnUi<string?>(answer =>
        {
            Control box = echo ? new TextBox() : new PasswordBox();
            string Take() { string v = box is PasswordBox p ? p.Password : ((TextBox)box).Text; if (box is PasswordBox pb) pb.Password = ""; return v; }
            Show(prompt, box, ("Cancel", false, () => answer.TrySetResult(null)), ("Sign In", true, () => answer.TrySetResult(Take())));
            box.KeyDown += (_, e) => { if (e.Key == Windows.System.VirtualKey.Enter) { e.Handled = true; panel.Visibility = Visibility.Collapsed; answer.TrySetResult(Take()); panel.Children.Clear(); } };
            box.Focus(FocusState.Programmatic);
            return Task.CompletedTask;
        });
    }
}
