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
    private struct StartupInfoEx
    {
        public StartupInfo Startup;
        public IntPtr Attributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SecurityAttributes
    {
        public int Size;
        public IntPtr Descriptor;
        public int InheritHandle;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInfo
    {
        public IntPtr Process, Thread;
        public int ProcessId, ThreadId;
    }

    [DllImport("user32", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr mode, int flags, int access, ref SecurityAttributes security);
    [DllImport("user32")]
    private static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcess(string exe, StringBuilder command, IntPtr processSecurity, IntPtr threadSecurity,
        bool inheritHandles, int flags, string environment, string directory, ref StartupInfoEx startup, out ProcessInfo info);
    [DllImport("kernel32", SetLastError = true)]
    private static extern bool InitializeProcThreadAttributeList(IntPtr list, int count, int flags, ref IntPtr size);
    [DllImport("kernel32", SetLastError = true)]
    private static extern bool UpdateProcThreadAttribute(IntPtr list, int flags, IntPtr attribute, IntPtr value,
        IntPtr size, IntPtr previous, IntPtr returned);
    [DllImport("kernel32")]
    private static extern void DeleteProcThreadAttributeList(IntPtr list);
    [DllImport("kernel32")]
    private static extern bool CloseHandle(IntPtr handle);

    public string Name { get; } = "SeedlineCapture-" + Guid.NewGuid().ToString("N");
    private IntPtr desktop;

    public ComparisonDesktop()
    {
        var security = new SecurityAttributes { Size = Marshal.SizeOf<SecurityAttributes>(), InheritHandle = 1 };
        desktop = CreateDesktop(Name, IntPtr.Zero, IntPtr.Zero, 0, 0x10000000 /* GENERIC_ALL */, ref security);
        if (desktop == IntPtr.Zero) throw new Win32Exception();
    }

    public Process Start(ProcessStartInfo start)
    {
        IntPtr size = IntPtr.Zero;
        InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref size);
        if (size == IntPtr.Zero) throw new Win32Exception();
        var list = Marshal.AllocHGlobal(size);
        var handles = IntPtr.Zero;
        bool initialized = false;
        try
        {
            if (!InitializeProcThreadAttributeList(list, 1, 0, ref size)) throw new Win32Exception();
            initialized = true;
            handles = Marshal.AllocHGlobal(IntPtr.Size);
            Marshal.WriteIntPtr(handles, desktop);
            if (!UpdateProcThreadAttribute(list, 0, (IntPtr)0x20002 /* PROC_THREAD_ATTRIBUTE_HANDLE_LIST */,
                handles, (IntPtr)IntPtr.Size, IntPtr.Zero, IntPtr.Zero)) throw new Win32Exception();

            // Empty selects the inherited desktop. Null can select the user's default desktop instead.
            return Start(start, new StartupInfo { Size = Marshal.SizeOf<StartupInfoEx>(), Desktop = "" }, list);
        }
        finally
        {
            if (initialized) DeleteProcThreadAttributeList(list);
            Marshal.FreeHGlobal(handles);
            Marshal.FreeHGlobal(list);
        }
    }

    public static Process StartMinimized(ProcessStartInfo start)
    {
        // ProcessWindowStyle.Minimized activates the window. Request SW_SHOWMINNOACTIVE on its first show.
        return Start(start, new StartupInfo { Size = Marshal.SizeOf<StartupInfo>(), Flags = 1 /* STARTF_USESHOWWINDOW */, Show = 7 }, IntPtr.Zero);
    }

    private static Process Start(ProcessStartInfo start, StartupInfo startup, IntPtr attributes)
    {
        var environment = string.Join("\0", start.Environment.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase)
            .Select(p => p.Key + "=" + p.Value)) + "\0\0";
        ProcessInfo info;
        var command = new StringBuilder("\"" + start.FileName + "\" " + start.Arguments);
        var infoEx = new StartupInfoEx { Startup = startup, Attributes = attributes };
        bool inherit = attributes != IntPtr.Zero;
        int flags = 0x08000400 /* CREATE_NO_WINDOW | CREATE_UNICODE_ENVIRONMENT */;
        if (inherit) flags |= 0x80000 /* EXTENDED_STARTUPINFO_PRESENT */;
        if (!CreateProcess(start.FileName, command, IntPtr.Zero, IntPtr.Zero, inherit, flags,
            environment, start.WorkingDirectory, ref infoEx, out info))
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
