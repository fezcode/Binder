namespace Binder.Core.Model;

public sealed record Crumb(string Name, string Path, bool IsDrive);

/// <summary>The bottom path bar: drive › folder › … › selected file.</summary>
public static class Breadcrumb
{
    public static IReadOnlyList<Crumb> Build(string folder, string? selectedFile, Func<string, string> driveLabel)
    {
        var crumbs = new List<Crumb>();
        string root = System.IO.Path.GetPathRoot(folder) ?? folder;
        bool isLetter = root.Length >= 2 && root[1] == ':';
        crumbs.Add(new Crumb(isLetter ? driveLabel(root) : root.TrimEnd('\\'), root, true));

        string current = root;
        foreach (var part in folder[root.Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries))
        {
            current = System.IO.Path.Combine(current, part);
            crumbs.Add(new Crumb(part, current, false));
        }
        if (selectedFile is not null)
            crumbs.Add(new Crumb(System.IO.Path.GetFileName(selectedFile), selectedFile, false));
        return crumbs;
    }
}
