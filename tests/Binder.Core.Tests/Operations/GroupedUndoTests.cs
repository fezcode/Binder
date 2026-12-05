using Binder.Core.Operations;

namespace Binder.Core.Tests.Operations;

[Collection(DiskHeavy.Name)]
public class GroupedUndoTests
{
    [Fact]
    public async Task NewFolderWithItems_UndoesInOneStep_AndRedoes()
    {
        using var t = new TempTree();
        string a = t.File("a.txt"), b = t.File("b.txt");
        var made = await Folders.WithItemsAsync(t.Root, [a, b]);
        Assert.NotNull(made.Folder);
        string folder = made.Folder!;
        Assert.Equal("New Folder With Items", Path.GetFileName(folder));
        Assert.True(File.Exists(Path.Combine(folder, "a.txt")));
        Assert.False(File.Exists(a));

        var h = new UndoHistory();
        h.Record(made.Undo!);
        Assert.Equal("Undo New Folder with Selection", h.UndoLabel);
        try
        {
            var undone = await h.UndoAsync();
            Assert.Empty(undone.NotUndone);
            Assert.True(File.Exists(a) && File.Exists(b));
            Assert.False(Directory.Exists(folder));

            var redone = await h.RedoAsync();
            Assert.Empty(redone.NotUndone);
            Assert.True(File.Exists(Path.Combine(folder, "b.txt")));
        }
        finally { await RecycleBin.PurgeAsync(folder); }
    }

    [Fact]
    public async Task Undo_KeepsTheFolder_WhenAnItemCantGoBack()
    {
        using var t = new TempTree();
        string a = t.File("a.txt"), b = t.File("b.txt");
        var made = await Folders.WithItemsAsync(t.Root, [a, b]);
        string folder = made.Folder!;
        File.WriteAllText(a, "something new took a.txt's old place");

        var h = new UndoHistory();
        h.Record(made.Undo!);
        var undone = await h.UndoAsync();

        Assert.NotEmpty(undone.NotUndone);
        Assert.True(Directory.Exists(folder));               // never binned while it still holds an item
        Assert.True(File.Exists(Path.Combine(folder, "a.txt")));
        Assert.True(File.Exists(b));                          // the other item did go back
    }

    [Fact]
    public async Task Made_UndoBinsIt_AndCanNotBeRedone()
    {
        using var t = new TempTree();
        string archive = t.File("photos.7z", 10);
        var h = new UndoHistory();
        h.Record(new UndoEntry.Made(archive, "Compress"));
        try
        {
            await h.UndoAsync();
            Assert.False(File.Exists(archive));
            Assert.False(h.CanRedo); // redo would only make an empty stand-in
        }
        finally { await RecycleBin.PurgeAsync(archive); }
    }

    [Fact]
    public async Task Rotated_UndoTurnsItBack()
    {
        using var t = new TempTree();
        string png = Path.Combine(t.Root, "wide.png");
        using (var bmp = new System.Drawing.Bitmap(20, 10)) bmp.Save(png, System.Drawing.Imaging.ImageFormat.Png);
        Binder.Core.Polish.ImageTools.Rotate(png, clockwise: true);
        var h = new UndoHistory();
        h.Record(new UndoEntry.Rotated([png], Clockwise: true));
        Assert.Empty((await h.UndoAsync()).NotUndone);
        using var back = new System.Drawing.Bitmap(png);
        Assert.Equal((20, 10), (back.Width, back.Height));
    }

    [Fact]
    public async Task SecondNewFolder_GetsANumber()
    {
        using var t = new TempTree();
        t.Dir("New Folder With Items");
        string a = t.File("a.txt");
        var made = await Folders.WithItemsAsync(t.Root, [a]);
        Assert.Equal("New Folder With Items (2)", Path.GetFileName(made.Folder)); // Binder's usual "(2)" naming
    }
}
