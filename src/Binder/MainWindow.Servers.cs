using Binder.Core.Places;
using Binder.Core.Remote;
using Binder.Core.Sidebar;

namespace Binder;

/// <summary>Servers (SFTP) in the window: the sidebar's Servers entries and what happens when Servers are turned off.</summary>
public sealed partial class MainWindow
{
    private ServerEntry? ServerFor(SidebarItem item) =>
        settings.Servers.FirstOrDefault(s => s.Name == item.Title && SidebarModel.ServerPath(s) == item.Path);

    /// <summary>A saved server's sidebar entry: its start folder, or its login folder (which needs the connection).</summary>
    private void OpenServer(SidebarItem item)
    {
        // A host from ~/.ssh/config isn't saved: it opens like a saved server with no start folder.
        var server = ServerFor(item) ?? new ServerEntry(item.Title, item.Title);
        if (server.StartPath is { Length: > 0 }) { NavigateTo(item.Path); return; }
        Fire(async () =>
        {
            try { if (await RemoteGate.StartFolderAsync(server, default) is { } start) NavigateTo(start); }
            catch (RemoteException e) { ShowBanner(e.Message); }
            catch (OperationCanceledException) { }
        });
    }

    private async Task RemoveServerAsync(ServerEntry server)
    {
        bool ok = await Binder.Operations.Dialogs.Create(Root.XamlRoot, $"Remove “{server.Name}” from Binder?",
            "Only Binder's entry goes: nothing on the server changes, and your keys and known_hosts stay as they are.",
            glyph: "\uE74D", accept: "Remove").ShowAsync();
        if (!ok) return;
        await RemoteGate.DisconnectAsync(Binder.Core.Settings.BinderSettings.RootOf(server));
        settings.Servers = [.. settings.Servers.Where(s => s != server)];
        SaveSettings();
        App.Current.ServersChanged();
    }

    /// <summary>Servers were turned on or off, or the list changed: rebuild the sidebar; when off, leave server folders.</summary>
    internal void OnServersChanged()
    {
        RebuildSidebar();
        if (!RemoteGate.On && tree.Folder is { } shown && Location.IsRemote(shown))
            NavigateTo(settings.StartFolder(Binder.Core.Shell.KnownFolders.Home, p => !Location.IsRemote(p) && (Directory.Exists(p) || Location.IsVirtual(p))));
        MenubarChanged();
    }
}
