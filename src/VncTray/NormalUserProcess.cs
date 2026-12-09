using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace VncTray;

internal static class NormalUserProcess
{
    public static void CheckUpdateAccess(string? installationRoot = null)
    {
        var installation = installationRoot ?? Installation.Root;
        const uint backupSemantics = 0x02000000;
        var app = CreateFile(Path.Combine(installation, "app"), 0x10000, 7, 0, 3, backupSemantics, 0);
        if (app != new nint(-1)) { CloseHandle(app); return; }
        var appError = Marshal.GetLastWin32Error();
        // The running app holds its working directory. The updater waits for it to exit.
        // Never replace a sharing violation with a denied DELETE_CHILD permission on the parent.
        if (appError is 32 or 33) return;
        if (appError is not (5 or 1314)) throw new Win32Exception(appError);
        var root = CreateFile(installation, 0x40, 7, 0, 3, backupSemantics, 0);
        if (root != new nint(-1)) { CloseHandle(root); return; }
        throw new Win32Exception(appError);
    }
    // Use the linked, filtered token of the same account, never another account's profile.
    public static Process Start(string pipeName)
    {
        if (!OpenProcessToken(GetCurrentProcess(), 0x000A, out var token)) throw new Win32Exception();
        using (token)
        {
            if (!GetTokenInformation(token, 19, out var linked, nint.Size, out _)) throw new Win32Exception();
            using var normal = new SafeAccessTokenHandle(linked);
            var startup = new StartupInfo { Size = Marshal.SizeOf<StartupInfo>(), Desktop = @"winsta0\default" };
            var command = new StringBuilder($"\"{Environment.ProcessPath}\" --normal-retry {pipeName} {Environment.ProcessId}");
            if (!CreateProcessWithTokenW(normal, 0, Environment.ProcessPath!, command, 0, 0,
                AppContext.BaseDirectory, ref startup, out var info)) throw new Win32Exception();
            try { return Process.GetProcessById((int)info.ProcessId); }
            finally { CloseHandle(info.Process); CloseHandle(info.Thread); }
        }
    }

    public static bool IsSameApplication(int pid)
    {
        var handle = OpenProcess(0x1000, false, pid);
        if (handle == 0) return false;
        try
        {
            var name = new StringBuilder(32768); var length = name.Capacity;
            return QueryFullProcessImageName(handle, 0, name, ref length) &&
                string.Equals(name.ToString(), Environment.ProcessPath, StringComparison.OrdinalIgnoreCase);
        }
        finally { CloseHandle(handle); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        public int Size; public string? Reserved, Desktop, Title;
        public uint X, Y, XSize, YSize, XCountChars, YCountChars, FillAttribute, Flags;
        public ushort ShowWindow, ReservedSize; public nint ReservedPointer, Input, Output, Error;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInfo { public nint Process, Thread; public uint ProcessId, ThreadId; }
    [DllImport("kernel32.dll")] private static extern nint GetCurrentProcess();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern nint CreateFile(string path, uint access, uint share, nint security, uint creation, uint flags, nint template);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern nint OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool QueryFullProcessImageName(nint process, uint flags, StringBuilder name, ref int length);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool OpenProcessToken(nint process, uint access, out SafeAccessTokenHandle token);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool GetTokenInformation(SafeAccessTokenHandle token, int informationClass, out nint linked, int length, out int returnedLength);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcessWithTokenW(SafeAccessTokenHandle token, uint logonFlags, string application,
        StringBuilder command, uint flags, nint environment, string directory, ref StartupInfo startup, out ProcessInfo process);
}
