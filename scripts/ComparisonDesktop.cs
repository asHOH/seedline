using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

// Give the renderer its own Win32 desktop without switching the user's input desktop.
public sealed class ComparisonDesktop : IDisposable
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        public int Size;
        public string Reserved, Desktop, Title;
        public int X, Y, Width, Height, Columns, Rows, Fill, Flags;
        public short Show, ReservedSize;
        public IntPtr ReservedData, Stdin, Stdout, Stderr;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInfo
    {
        public IntPtr Process, Thread;
        public int ProcessId, ThreadId;
    }

    [DllImport("user32", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr mode, int flags, int access, IntPtr security);
    [DllImport("user32")]
    private static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcess(string exe, StringBuilder command, IntPtr processSecurity, IntPtr threadSecurity,
        bool inheritHandles, int flags, string environment, string directory, ref StartupInfo startup, out ProcessInfo info);
    [DllImport("kernel32")]
    private static extern bool CloseHandle(IntPtr handle);

    public string Name { get; } = "SeedlineCapture-" + Guid.NewGuid().ToString("N");
    private IntPtr desktop;

    public ComparisonDesktop()
    {
        desktop = CreateDesktop(Name, IntPtr.Zero, IntPtr.Zero, 0, 0x10000000 /* GENERIC_ALL */, IntPtr.Zero);
        if (desktop == IntPtr.Zero) throw new Win32Exception();
    }

    public Process Start(ProcessStartInfo start)
    {
        var startup = new StartupInfo { Size = Marshal.SizeOf<StartupInfo>(), Desktop = Name };
        return Start(start, startup);
    }

    public static Process StartMinimized(ProcessStartInfo start)
    {
        // ProcessWindowStyle.Minimized activates the window. Request SW_SHOWMINNOACTIVE on its first show.
        return Start(start, new StartupInfo { Size = Marshal.SizeOf<StartupInfo>(), Flags = 1 /* STARTF_USESHOWWINDOW */, Show = 7 });
    }

    private static Process Start(ProcessStartInfo start, StartupInfo startup)
    {
        var environment = string.Join("\0", start.Environment.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase)
            .Select(p => p.Key + "=" + p.Value)) + "\0\0";
        ProcessInfo info;
        var command = new StringBuilder("\"" + start.FileName + "\" " + start.Arguments);
        if (!CreateProcess(start.FileName, command, IntPtr.Zero, IntPtr.Zero,
            false, 0x08000400 /* CREATE_NO_WINDOW | CREATE_UNICODE_ENVIRONMENT */, environment, start.WorkingDirectory, ref startup, out info))
            throw new Win32Exception();
        try
        {
            var process = Process.GetProcessById(info.ProcessId);
            _ = process.Handle; // Retain a handle so ExitCode is available after the renderer exits.
            return process;
        }
        finally { CloseHandle(info.Thread); CloseHandle(info.Process); }
    }

    public void Dispose()
    {
        if (desktop != IntPtr.Zero) CloseDesktop(desktop);
        desktop = IntPtr.Zero;
    }
}
