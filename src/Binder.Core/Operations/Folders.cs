namespace Binder.Core.Operations;

/// <param name="Folder">The new folder, or null if it couldn't be made.</param>
/// <param name="Undo">One undo step for the whole thing (null when nothing happened).</param>
public sealed record FolderWithItems(string? Folder, OpResult Moved, UndoEntry? Undo);

public static class Folders
{
    public const string WithItemsName = ItemNames.NewFolderWithItems;

    /// <summary>
    /// Finder's "New Folder with Selection": makes "New Folder With Items" in <paramref name="parent"/> and moves
    /// <paramref name="items"/> into it, both through the shell. Undo puts the items back, then removes the folder.
    /// </summary>
    public static async Task<FolderWithItems> WithItemsAsync(string parent, IReadOnlyList<string> items, IProgress<OpProgress>? progress = null, CancellationToken ct = default)
    {
        string name = Names.NewItemName(WithItemsName, "", n => Path.Exists(Path.Combine(parent, n)));
        var made = await ShellFileOperation.NewItemAsync(parent, name, folderItem: true);
        if (made.Done.Count == 0) return new FolderWithItems(null, made, null);
        string folder = made.Done[0].To;
        var ops = items.Select(i => new PlannedOp(TransferKind.Move, i, folder, null, false)).ToList();
        var moved = await ShellFileOperation.TransferAsync(new TransferPlan(ops, null, []), progress, ct);
        UndoEntry undo = new UndoEntry.Steps("New Folder with Selection",
            [new UndoEntry.Created(folder, Folder: true), new UndoEntry.Moved(moved.Done)]);
        return new FolderWithItems(folder, moved, undo);
    }
}
