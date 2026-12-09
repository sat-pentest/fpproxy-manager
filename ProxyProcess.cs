using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace FpProxyManager;

/// <summary>
/// Starts and stops impersonate-proxy without ever owning a pipe to it.
///
/// stdout/stderr are handed to the child as inheritable FILE handles (same files start-imp.cmd used),
/// restricted with PROC_THREAD_ATTRIBUTE_HANDLE_LIST so nothing else leaks into it. The child is
/// broken away from any job we live in. Net effect: closing, crashing or restarting the manager never
/// takes the proxy down, and Burp — which depends on it — keeps working.
/// </summary>
internal static class ProxyProcess
{
    public sealed class StartException(string message) : Exception(message);

    /// <summary>Launch the exe; returns its PID. Truncates stdout.log / stderr.log like the old .cmd did.</summary>
    public static int Launch(string exe, string workDir, string config, string stdoutPath, string stderrPath)
    {
        if (!File.Exists(exe)) throw new StartException($"실행 파일 없음: {exe}");
        if (!Directory.Exists(workDir)) throw new StartException($"작업 폴더 없음: {workDir}");
        if (!File.Exists(Path.Combine(workDir, config))) throw new StartException($"설정 파일 없음: {Path.Combine(workDir, config)}");

        var sa = new SECURITY_ATTRIBUTES { nLength = Marshal.SizeOf<SECURITY_ATTRIBUTES>(), bInheritHandle = true };
        IntPtr hIn = Open("NUL", GENERIC_READ, OPEN_EXISTING, ref sa);
        IntPtr hOut = Open(stdoutPath, GENERIC_WRITE, CREATE_ALWAYS, ref sa);
        IntPtr hErr = Open(stderrPath, GENERIC_WRITE, CREATE_ALWAYS, ref sa);
        IntPtr attrList = IntPtr.Zero, handles = IntPtr.Zero;
        try
        {
            // Inherit exactly these three handles.
            IntPtr size = IntPtr.Zero;
            InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref size);
            attrList = Marshal.AllocHGlobal(size);
            if (!InitializeProcThreadAttributeList(attrList, 1, 0, ref size)) throw new Win32Exception();
            handles = Marshal.AllocHGlobal(IntPtr.Size * 3);
            Marshal.WriteIntPtr(handles, 0, hIn);
            Marshal.WriteIntPtr(handles, IntPtr.Size, hOut);
            Marshal.WriteIntPtr(handles, IntPtr.Size * 2, hErr);
            if (!UpdateProcThreadAttribute(attrList, 0, PROC_THREAD_ATTRIBUTE_HANDLE_LIST, handles, (IntPtr)(IntPtr.Size * 3), IntPtr.Zero, IntPtr.Zero))
                throw new Win32Exception();

            var si = new STARTUPINFOEX();
            si.StartupInfo.cb = Marshal.SizeOf<STARTUPINFOEX>();
            si.StartupInfo.dwFlags = STARTF_USESTDHANDLES;
            si.StartupInfo.hStdInput = hIn;
            si.StartupInfo.hStdOutput = hOut;
            si.StartupInfo.hStdError = hErr;
            si.lpAttributeList = attrList;

            string cmd = $"\"{exe}\" -config {config}";
            uint flags = CREATE_NO_WINDOW | EXTENDED_STARTUPINFO_PRESENT | CREATE_BREAKAWAY_FROM_JOB;
            if (!CreateProcess(exe, new StringBuilder(cmd), IntPtr.Zero, IntPtr.Zero, true, flags, IntPtr.Zero, workDir, ref si, out var pi))
            {
                int err = Marshal.GetLastWin32Error();
                // A job that forbids breakaway answers ACCESS_DENIED — launch inside it instead.
                if (err != 5 || !CreateProcess(exe, new StringBuilder(cmd), IntPtr.Zero, IntPtr.Zero, true, flags & ~CREATE_BREAKAWAY_FROM_JOB, IntPtr.Zero, workDir, ref si, out pi))
                    throw new StartException("CreateProcess 실패: " + new Win32Exception(Marshal.GetLastWin32Error()).Message);
            }
            CloseHandle(pi.hThread);
            CloseHandle(pi.hProcess);
            return pi.dwProcessId;
        }
        finally
        {
            if (attrList != IntPtr.Zero) { DeleteProcThreadAttributeList(attrList); Marshal.FreeHGlobal(attrList); }
            if (handles != IntPtr.Zero) Marshal.FreeHGlobal(handles);
            CloseHandle(hIn); CloseHandle(hOut); CloseHandle(hErr);   // the child holds its own copies
        }
    }

    /// <summary>Kill one PID and wait for it to go. Returns false if it was already gone.</summary>
    public static bool Kill(int pid, int waitMs = 4000)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            p.Kill(entireProcessTree: false);
            p.WaitForExit(waitMs);
            return true;
        }
        catch (ArgumentException) { return false; }   // no such process
    }

    /// <summary>Every running process whose image is exactly this path (never matches by name alone).</summary>
    public static List<int> PidsOf(string exe)
    {
        var name = Path.GetFileNameWithoutExtension(exe);
        var list = new List<int>();
        foreach (var p in Process.GetProcessesByName(name))
        {
            using (p)
            {
                var img = PortProbe.ImagePath(p.Id);
                if (img != null && string.Equals(Path.GetFullPath(img), Path.GetFullPath(exe), StringComparison.OrdinalIgnoreCase))
                    list.Add(p.Id);
            }
        }
        return list;
    }

    public static bool IsAlive(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return !p.HasExited; }
        catch { return false; }
    }

    // ------------------------------------------------------------------ interop

    private static IntPtr Open(string path, uint access, uint disp, ref SECURITY_ATTRIBUTES sa)
    {
        var h = CreateFile(path, access, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, ref sa, disp, 0x80, IntPtr.Zero);
        if (h == new IntPtr(-1)) throw new StartException($"파일 열기 실패({path}): " + new Win32Exception(Marshal.GetLastWin32Error()).Message);
        return h;
    }

    private const uint GENERIC_READ = 0x80000000, GENERIC_WRITE = 0x40000000;
    private const uint FILE_SHARE_READ = 1, FILE_SHARE_WRITE = 2, FILE_SHARE_DELETE = 4;
    private const uint CREATE_ALWAYS = 2, OPEN_EXISTING = 3;
    private const int STARTF_USESTDHANDLES = 0x100;
    private const uint CREATE_NO_WINDOW = 0x08000000, CREATE_BREAKAWAY_FROM_JOB = 0x01000000, EXTENDED_STARTUPINFO_PRESENT = 0x00080000;
    private static readonly IntPtr PROC_THREAD_ATTRIBUTE_HANDLE_LIST = (IntPtr)0x00020002;

    [StructLayout(LayoutKind.Sequential)]
    private struct SECURITY_ATTRIBUTES { public int nLength; public IntPtr lpSecurityDescriptor; public bool bInheritHandle; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct STARTUPINFO
    {
        public int cb; public string? lpReserved; public string? lpDesktop; public string? lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2; public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct STARTUPINFOEX { public STARTUPINFO StartupInfo; public IntPtr lpAttributeList; }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_INFORMATION { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateFile(string name, uint access, uint share, ref SECURITY_ATTRIBUTES sa, uint disp, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CreateProcess(string app, StringBuilder cmd, IntPtr pa, IntPtr ta, bool inherit, uint flags,
        IntPtr env, string cwd, ref STARTUPINFOEX si, out PROCESS_INFORMATION pi);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool InitializeProcThreadAttributeList(IntPtr list, int count, int flags, ref IntPtr size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool UpdateProcThreadAttribute(IntPtr list, uint flags, IntPtr attr, IntPtr value, IntPtr size, IntPtr prev, IntPtr ret);

    [DllImport("kernel32.dll")]
    private static extern void DeleteProcThreadAttributeList(IntPtr list);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr h);
}
