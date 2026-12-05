namespace Binder.Core.Formatting;

public static class DisplayNames
{
    /// <summary>
    /// The name as shown: files lose their last extension when extensions are hidden (Explorer's
    /// "File name extensions" off); folders and names that are only an extension (".gitignore") stay whole.
    /// </summary>
    public static string Display(string name, bool isFolder, bool showExtensions)
    {
        if (showExtensions || isFolder) return name;
        int dot = name.LastIndexOf('.');
        return dot > 0 ? name[..dot] : name;
    }
}
