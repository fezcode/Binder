namespace Binder.Core.Model;

public sealed record Crumb(string Name, string Path, bool IsDrive);

/// <summary>The bottom path bar: drive › folder › … › selected file.</summary>
public static class Breadcrumb
{
    public static IReadOnlyList<Crumb> Build(string folder, string? selectedFile, Func<string, string> driveLabel)
    {
        var crumbs = new List<Crumb>();
        if (Remote.RemoteLocation.Parse(folder) is { } remote)
        {
            // A server: user@host › folder › … (the server's root is its "drive").
            var at = remote with { Path = "/" };
            crumbs.Add(new Crumb(Places.Location.Title(at.Format()), at.Format(), true));
            foreach (var part in remote.Path.Split('/', StringSplitOptions.RemoveEmptyEntries))
            {
                at = at.Child(part);
                crumbs.Add(new Crumb(part, at.Format(), false));
            }
            if (selectedFile is not null && Remote.RemoteLocation.Parse(selectedFile) is { } file)
                crumbs.Add(new Crumb(file.Name, file.Format(), false));
            return crumbs;
        }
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
