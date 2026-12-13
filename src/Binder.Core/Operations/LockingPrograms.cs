using System.Runtime.InteropServices;
using System.Text;

namespace Binder.Core.Operations;

/// <summary>
/// Which programs hold a file open, asked of Windows' Restart Manager (what Explorer's "file in use" prompt names).
/// Files only: Windows can't tell for a folder. Never throws; an empty list means "unknown".
/// </summary>
public static class LockingPrograms
{
    public static IReadOnlyList<string> For(string file)
    {
        var names = new List<string>();
        if (!File.Exists(file)) return names;
        var key = new StringBuilder(64);
        try
        {
            if (RmStartSession(out uint session, 0, key) != 0) return names;
            try
            {
                if (RmRegisterResources(session, 1, [file], 0, 0, 0, null) != 0) return names;
                uint count = 0, reasons = 0;
                int result = RmGetList(session, out uint needed, ref count, null, ref reasons);
                if (result != ErrorMoreData || needed == 0) return names;
                var infos = new RM_PROCESS_INFO[needed];
                count = needed;
                if (RmGetList(session, out needed, ref count, infos, ref reasons) != 0) return names;
                for (int i = 0; i < count; i++)
                {
                    string name = infos[i].AppName?.Trim() ?? "";
                    if (name.Length > 0 && !names.Contains(name, StringComparer.OrdinalIgnoreCase)) names.Add(name);
                }
            }
            finally { RmEndSession(session); }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or MarshalDirectiveException) { }
        return names;
    }

    private const int ErrorMoreData = 234;

    [StructLayout(LayoutKind.Sequential)]
    private struct RM_UNIQUE_PROCESS
    {
        public int ProcessId;
        public System.Runtime.InteropServices.ComTypes.FILETIME StartTime;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct RM_PROCESS_INFO
    {
        public RM_UNIQUE_PROCESS Process;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string AppName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string ServiceShortName;
        public int ApplicationType;
        public uint AppStatus;
        public uint SessionId;
        [MarshalAs(UnmanagedType.Bool)] public bool Restartable;
    }

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)] private static extern int RmStartSession(out uint session, int flags, StringBuilder key);
    [DllImport("rstrtmgr.dll")] private static extern int RmEndSession(uint session);
    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmRegisterResources(uint session, uint fileCount, string[] files, uint appCount, nint apps, uint serviceCount, string[]? services);
    [DllImport("rstrtmgr.dll")]
    private static extern int RmGetList(uint session, out uint needed, ref uint count, [In, Out] RM_PROCESS_INFO[]? infos, ref uint rebootReasons);
}
