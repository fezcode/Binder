using System.Runtime.InteropServices;
using Binder.Core.Model;

namespace Binder.Core.Places;

/// <summary>Network: mapped drives and saved network locations; a server's shares; this PC's own shares.</summary>
public static class NetworkPlaces
{
    private static readonly TimeSpan ServerTimeout = TimeSpan.FromSeconds(8);

    public static ReadResult Read()
    {
        var entries = new List<FileEntry>();
        foreach (var d in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Network))
            entries.Add(new FileEntry(d.Name, $"Network Drive ({d.Name.TrimEnd('\\')})", true, null, DateTime.MinValue, "Network Drive", false));

        // "Add a network location" shortcuts live as folders holding target.lnk.
        string shortcuts = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft", "Windows", "Network Shortcuts");
        if (Directory.Exists(shortcuts))
        {
            foreach (var dir in Directory.EnumerateDirectories(shortcuts))
            {
                string lnk = Path.Combine(dir, "target.lnk");
                if (File.Exists(lnk) && RecentsReader.Resolve(lnk) is { } target)
                    entries.Add(new FileEntry(target, Path.GetFileName(dir), true, null, Directory.GetLastWriteTime(dir), "Network Location", false, Detail: target));
            }
        }
        return new ReadResult(entries, ReadStatus.Ok);
    }

    /// <summary>The disk shares of a server ("\\server"), or an error if it can't be reached within 8 s.</summary>
    public static async Task<ReadResult> ReadServerAsync(string server, CancellationToken ct)
    {
        string name = server.TrimEnd('\\');
        var work = Task.Run(() => Shares(name.TrimStart('\\')), ct);
        var finished = await Task.WhenAny(work, Task.Delay(ServerTimeout, ct));
        if (finished != work || work.Result is not { } shares) return ReadResult.Failed($"Couldn't reach {name}.");
        return new ReadResult(shares.Select(s => new FileEntry($@"{name}\{s.Name}", s.Name, true, null, DateTime.MinValue, "Shared Folder", false,
            Detail: string.IsNullOrEmpty(s.Remark) ? null : s.Remark)).ToList(), ReadStatus.Ok);
    }

    /// <summary>Folders this PC shares on the network.</summary>
    public static ReadResult ReadShared()
    {
        string machine = Environment.MachineName;
        var shares = Shares(null) ?? [];
        return new ReadResult(shares.Select(s => new FileEntry($@"\\{machine}\{s.Name}", s.Name, true, null, DateTime.MinValue, "Shared Folder", false,
            Detail: string.IsNullOrEmpty(s.Remark) ? null : s.Remark)).ToList(), ReadStatus.Ok);
    }

    /// <summary>Visible disk shares (no admin "$" shares); null if the server can't be queried.</summary>
    private static List<(string Name, string? Remark)>? Shares(string? server)
    {
        int status = NetShareEnum(server, 1, out nint buffer, -1, out int read, out _, 0);
        if (status != 0) return null;
        try
        {
            var list = new List<(string, string?)>();
            int size = Marshal.SizeOf<SHARE_INFO_1>();
            for (int i = 0; i < read; i++)
            {
                var info = Marshal.PtrToStructure<SHARE_INFO_1>(buffer + i * size);
                bool disk = (info.type & 0xFF) == 0;           // STYPE_DISKTREE
                bool special = (info.type & 0x80000000) != 0;  // STYPE_SPECIAL (C$, ADMIN$, IPC$)
                if (disk && !special && !info.netname.EndsWith('$')) list.Add((info.netname, info.remark));
            }
            return list;
        }
        finally { NetApiBufferFree(buffer); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHARE_INFO_1
    {
        public string netname;
        public uint type;
        public string? remark;
    }

    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int NetShareEnum(string? server, int level, out nint buffer, int prefMaxLen, out int entriesRead, out int totalEntries, nint resumeHandle);

    [DllImport("netapi32.dll")] private static extern int NetApiBufferFree(nint buffer);
}
