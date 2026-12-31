using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

// Reproduce the interval after Windows creates the engine but before its EXE appears in the module list.
internal static class StartingProcess
{
    [StructLayout(LayoutKind.Sequential)]
    struct StartupInfo
    {
        public int Size;
        public IntPtr Reserved, Desktop, Title;
        public int X, Y, XSize, YSize, XCountChars, YCountChars, FillAttribute, Flags;
        public short ShowWindow, ReservedSize;
        public IntPtr ReservedBytes, StdInput, StdOutput, StdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct ProcessInfo
    {
        public IntPtr Process, Thread;
        public int ProcessId, ThreadId;
    }

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CreateProcessW(string executable, IntPtr commandLine, IntPtr processAttributes, IntPtr threadAttributes,
        bool inheritHandles, uint flags, IntPtr environment, string directory, ref StartupInfo startup, out ProcessInfo info);
    [DllImport("kernel32.dll")]
    static extern bool CloseHandle(IntPtr handle);

    // Use an idle local shell instead of sending loopback pings or relying on a fixed timeout.
    internal static void WhileIdle(string fixture, Action check)
    {
        using var process = Process.Start(new ProcessStartInfo(fixture, "/D /Q")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        }) ?? throw new InvalidOperationException("Could not start the idle test fixture.");
        try { check(); }
        finally
        {
            process.StandardInput.Close();
            if (!process.WaitForExit(3000)) { process.Kill(); process.WaitForExit(); }
        }
    }

    internal static void BeforeUserCode(string executable, Action check)
    {
        const uint createSuspended = 0x00000004, createNoWindow = 0x08000000;
        var startup = new StartupInfo { Size = Marshal.SizeOf<StartupInfo>() };
        if (!CreateProcessW(executable, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, false, createSuspended | createNoWindow,
                IntPtr.Zero, Path.GetDirectoryName(executable)!, ref startup, out var info))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        try
        {
            using var process = Process.GetProcessById(info.ProcessId);
            try { check(); }
            finally { process.Kill(); process.WaitForExit(); }
        }
        finally { CloseHandle(info.Thread); CloseHandle(info.Process); }
    }
}
