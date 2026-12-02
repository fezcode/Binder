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
        bool sameDrive = sources.All(s => string.Equals(Path.GetPathRoot(s), Path.GetPathRoot(target), StringComparison.OrdinalIgnoreCase));
        return sameDrive ? TransferKind.Move : TransferKind.Copy;
    }

    /// <summary>Dropping items back into the folder they came from (or a folder onto itself) does nothing.</summary>
    public static bool IsNoOp(IReadOnlyList<string> sources, string target)
    {
        string t = target.TrimEnd('\\');
        return sources.Count > 0 && sources.All(s =>
            string.Equals(Path.GetDirectoryName(s.TrimEnd('\\')), t, StringComparison.OrdinalIgnoreCase)
            || string.Equals(s.TrimEnd('\\'), t, StringComparison.OrdinalIgnoreCase));
    }
}
