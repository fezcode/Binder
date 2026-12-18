using Binder.Core.Remote;
using Binder.Core.Sidebar;

namespace Binder.Core.Tests.Remote;

public class ServerSidebarTests
{
    [Fact]
    public void Sidebar_ShowsServers_OnlyWhenOn()
    {
        Assert.DoesNotContain(SidebarModel.Build(Array.Empty<DriveSpec>(), [], servers: null), s => s.Title == "Servers");
        Assert.DoesNotContain(SidebarModel.Build(Array.Empty<DriveSpec>(), [], servers: []), s => s.Title == "Servers");

        var sections = SidebarModel.Build(Array.Empty<DriveSpec>(), [], servers:
            [new ServerEntry("Box", "box.example", 22, "me"), new ServerEntry("Pi", "pi.local", 2222, null, null, "/srv/media")]);
        var titles = sections.Select(s => s.Title).ToList();
        Assert.True(titles.IndexOf("Servers") == titles.IndexOf("Locations") + 1);
        var items = sections.Single(s => s.Title == "Servers").Items;
        Assert.Equal(["Box", "Pi"], items.Select(i => i.Title));
        Assert.Equal(["sftp://me@box.example/", "sftp://pi.local:2222/srv/media"], items.Select(i => i.Path));
        Assert.All(items, i => Assert.Equal(SidebarIcon.Server, i.Icon));
    }

    [Fact]
    public void Servers_AreNotHideableBuiltIns() =>
        Assert.DoesNotContain(SidebarModel.Hideable([]), s => s.Title == "Servers");
}

public class RemoteIconTests
{
    [Fact]
    public async Task RemotePaths_GetTypeIcons_AndNoThumbnails()
    {
        var icons = new Binder.Core.Shell.IconProvider();
        var file = await icons.GetAsync("sftp://me@h/srv/report.txt", false, 32);
        var local = await icons.GetAsync(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "no-such-file.txt"), false, 32);
        Assert.Equal(local.Bgra, file.Bgra);
        var folder = await icons.GetAsync("sftp://me@h/srv", true, 32);
        Assert.Contains(folder.Bgra, b => b != 0);
        Assert.Null(await Binder.Core.Shell.IconProvider.LoadThumbnailAsync("sftp://me@h/srv/pic.jpg", 64, iconFallback: false));
        Assert.DoesNotContain("sftp:", Binder.Core.Shell.IconProvider.ShellPath("sftp://me@h/srv/report.txt", false));
        Assert.EndsWith(".txt", Binder.Core.Shell.IconProvider.ShellPath("sftp://me@h/srv/report.txt", false));
    }
}

public class RemoteBreadcrumbTests
{
    [Fact]
    public void ServerPaths_BreakIntoServerThenFolders()
    {
        var crumbs = Binder.Core.Model.Breadcrumb.Build("sftp://me@h:2222/home/me", "sftp://me@h:2222/home/me/a.txt", _ => "?");
        Assert.Equal(["me@h", "home", "me", "a.txt"], crumbs.Select(c => c.Name));
        Assert.Equal(["sftp://me@h:2222/", "sftp://me@h:2222/home", "sftp://me@h:2222/home/me", "sftp://me@h:2222/home/me/a.txt"], crumbs.Select(c => c.Path));
        Assert.True(crumbs[0].IsDrive);
    }
}

public class RemoteParentTests
{
    [Fact]
    public void ParentOf_WalksServerPaths()
    {
        Assert.Equal("sftp://me@h/a", Binder.Core.Model.Locations.ParentOf("sftp://me@h/a/b"));
        Assert.Equal("sftp://me@h/", Binder.Core.Model.Locations.ParentOf("sftp://me@h/a"));
        Assert.Null(Binder.Core.Model.Locations.ParentOf("sftp://me@h/"));
        Assert.Equal(@"C:\a", Binder.Core.Model.Locations.ParentOf(@"C:\a\b"));
    }

    [Fact]
    public void ChildToward_WorksOnServers()
    {
        Assert.Equal("sftp://me@h/a/b", Binder.Core.Model.Locations.ChildToward("sftp://me@h/a", "sftp://me@h/a/b/c"));
        Assert.Equal("sftp://me@h/a", Binder.Core.Model.Locations.ChildToward("sftp://me@h/", "sftp://me@h/a/b"));
        Assert.Null(Binder.Core.Model.Locations.ChildToward("sftp://me@h/a", "sftp://you@h/a/b"));
    }
}

public class RemoteDropRulesTests
{
    private const string A = "sftp://me@h/srv/a.txt";

    [Fact]
    public void Drop_RemoteToLocal_Copies_ShiftMoves()
    {
        Assert.Equal(Binder.Core.Operations.TransferKind.Copy, Binder.Core.Operations.DropRules.ChooseKind(false, false, [A], @"C:\Users"));
        Assert.Equal(Binder.Core.Operations.TransferKind.Move, Binder.Core.Operations.DropRules.ChooseKind(false, true, [A], @"C:\Users"));
        Assert.Equal(Binder.Core.Operations.TransferKind.Copy, Binder.Core.Operations.DropRules.ChooseKind(false, false, [@"C:\x.txt"], "sftp://me@h/srv"));
    }

    [Fact]
    public void Drop_SameServer_Moves_OtherServerCopies()
    {
        Assert.Equal(Binder.Core.Operations.TransferKind.Move, Binder.Core.Operations.DropRules.ChooseKind(false, false, [A], "sftp://me@h/other"));
        Assert.Equal(Binder.Core.Operations.TransferKind.Copy, Binder.Core.Operations.DropRules.ChooseKind(false, false, [A], "sftp://me@elsewhere/other"));
        Assert.Equal(Binder.Core.Operations.TransferKind.Copy, Binder.Core.Operations.DropRules.ChooseKind(false, false, [A], "sftp://you@h/other"));
    }

    [Fact]
    public void Drop_BackIntoItsServerFolder_DoesNothing()
    {
        Assert.True(Binder.Core.Operations.DropRules.IsNoOp([A], "sftp://me@h/srv"));
        Assert.False(Binder.Core.Operations.DropRules.IsNoOp([A], "sftp://me@h/other"));
        Assert.False(Binder.Core.Operations.DropRules.IsNoOp([A], "sftp://you@h/srv"));
    }
}
