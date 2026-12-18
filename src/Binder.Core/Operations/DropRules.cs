namespace Binder.Core.Operations;

/// <summary>Explorer's drag-and-drop rules.</summary>
public static class DropRules
{
    /// <summary>Ctrl copies, Shift moves; otherwise move within one drive and copy across drives.
    /// Sources not known yet (another app's data) copy, the choice that never removes anything.</summary>
    public static TransferKind ChooseKind(bool ctrl, bool shift, IReadOnlyList<string> sources, string target)
    {
        if (ctrl) return TransferKind.Copy;
        if (shift) return TransferKind.Move;
        if (sources.Count == 0) return TransferKind.Copy;
        bool sameDrive = sources.All(s => string.Equals(Store(s), Store(target), StringComparison.OrdinalIgnoreCase));
        return sameDrive ? TransferKind.Move : TransferKind.Copy;
    }

    /// <summary>
    /// What a drop does (<c>Kind</c>) and what Binder tells the drag source (<c>ReportMove</c>). Drops from other
    /// apps copy unless Shift is held, decided the same way during the drag and at the drop, so the cursor's
    /// promise holds. They are never reported as Move: Binder performs a move itself, and a source told "move"
    /// may delete its originals too — including items Binder skipped or failed.
    /// </summary>
    public static (TransferKind Kind, bool ReportMove) ForDrop(bool ctrl, bool shift, bool external, IReadOnlyList<string> sources, string target)
    {
        if (external) return (shift && !ctrl ? TransferKind.Move : TransferKind.Copy, false);
        var kind = ChooseKind(ctrl, shift, sources, target);
        return (kind, kind == TransferKind.Move);
    }

    /// <summary>Where a move is a rename: a drive root, or a server (one SFTP connection: user, host and port).</summary>
    private static string? Store(string path) =>
        Remote.RemoteLocation.Parse(path) is { } r ? "sftp:" + r.Server : Path.GetPathRoot(path);

    /// <summary>Dropping items back into the folder they came from (or a folder onto itself) does nothing.</summary>
    public static bool IsNoOp(IReadOnlyList<string> sources, string target)
    {
        if (Remote.RemoteLocation.Parse(target) is { } t2)
        {
            string here = t2.Format();
            return sources.Count > 0 && sources.All(s => Remote.RemoteLocation.Parse(s) is { } r && (r.Parent?.Format() == here || r.Format() == here));
        }
        string t = target.TrimEnd('\\');
        return sources.Count > 0 && sources.All(s =>
            string.Equals(Path.GetDirectoryName(s.TrimEnd('\\')), t, StringComparison.OrdinalIgnoreCase)
            || string.Equals(s.TrimEnd('\\'), t, StringComparison.OrdinalIgnoreCase));
    }
}
