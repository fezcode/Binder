using System.Security.AccessControl;
using System.Security.Principal;

namespace Binder.Core.Shell;

public static class FileOwner
{
    /// <summary>The item's owner as "DOMAIN\user" (or a SID when it can't be named); null when it can't be read.</summary>
    public static string? Of(string path)
    {
        try
        {
            FileSystemSecurity security = Directory.Exists(path)
                ? new DirectoryInfo(path).GetAccessControl(AccessControlSections.Owner)
                : new FileInfo(path).GetAccessControl(AccessControlSections.Owner);
            var sid = security.GetOwner(typeof(SecurityIdentifier));
            if (sid is null) return null;
            try { return sid.Translate(typeof(NTAccount)).Value; }
            catch (IdentityNotMappedException) { return sid.Value; }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or PrivilegeNotHeldException or SystemException)
        {
            return null;
        }
    }
}
