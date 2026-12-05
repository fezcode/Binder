namespace Binder.Core.Formatting;

public static class AttributeText
{
    /// <summary>Explorer's Attributes column letters: R(ead-only) H(idden) S(ystem) A(rchive) C(ompressed) E(ncrypted).</summary>
    public static string Short(FileAttributes a)
    {
        var s = new System.Text.StringBuilder(6);
        if (a.HasFlag(FileAttributes.ReadOnly)) s.Append('R');
        if (a.HasFlag(FileAttributes.Hidden)) s.Append('H');
        if (a.HasFlag(FileAttributes.System)) s.Append('S');
        if (a.HasFlag(FileAttributes.Archive)) s.Append('A');
        if (a.HasFlag(FileAttributes.Compressed)) s.Append('C');
        if (a.HasFlag(FileAttributes.Encrypted)) s.Append('E');
        return s.ToString();
    }
}
