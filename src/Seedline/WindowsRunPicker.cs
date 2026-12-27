using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Godot;

namespace Seedline;

// Godot gives the Windows picker a hidden owner, so the game can cover it and keep taking input.
[SupportedOSPlatform("windows")]
internal static class WindowsRunPicker
{
    internal static Task<string?> Choose(Window window, string title, string? folder, string downloads, bool export)
    {
        var owner = (nint)DisplayServer.WindowGetNativeHandle(DisplayServer.HandleType.WindowHandle, window.GetWindowId());
        if (owner == 0) throw new InvalidOperationException("Missing game window handle.");

        // The shell needs a single-threaded apartment. Keep its modal loop off the game thread.
        var choice = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try { choice.SetResult(Show(owner, title, export && Directory.Exists(folder) ? folder : downloads, export)); }
            catch (Exception error) { choice.SetException(error); }
        })
        { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return choice.Task;
    }

    private static string? Show(nint owner, string title, string start, bool export)
    {
        const uint pickFolders = 0x20, forceFileSystem = 0x40, noChangeDir = 0x8, fileSystemPath = 0x80058000;
        const int canceled = unchecked((int)0x800704C7);
        var dialog = (IFileDialog)new FileOpenDialog();
        try
        {
            dialog.SetTitle(title);
            dialog.SetOptions(dialog.GetOptions() | forceFileSystem | noChangeDir | (export ? pickFolders : 0));
            if (!export) dialog.SetFileTypes(1, new Filter { Name = "Seedline (*.seedline)", Pattern = "*.seedline" });
            if (SHCreateItemFromParsingName(start, 0, typeof(IShellItem).GUID, out var initial) == 0)
            {
                try { dialog.SetFolder(initial); }
                finally { Marshal.ReleaseComObject(initial); }
            }
            var result = dialog.Show(owner);
            if (result == canceled) return null;
            Marshal.ThrowExceptionForHR(result);
            var item = dialog.GetResult();
            try { return item.GetDisplayName(fileSystemPath); }
            finally { Marshal.ReleaseComObject(item); }
        }
        finally { Marshal.ReleaseComObject(dialog); }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SHCreateItemFromParsingName(string path, nint context, in Guid id, out IShellItem item);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Filter { public string Name, Pattern; }

    [ComImport, Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7")]
    private class FileOpenDialog;

    // Keep the Windows SDK (ShObjIdl_core.h) method order through the last slot we use.
    [ComImport, Guid("42F85136-DB7E-439C-85F1-E4075D135FC8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileDialog
    {
        [PreserveSig] int Show(nint owner);
        void SetFileTypes(uint count, in Filter filter);
        void SetFileTypeIndex(uint index);
        uint GetFileTypeIndex();
        uint Advise(nint events);
        void Unadvise(uint cookie);
        void SetOptions(uint options);
        uint GetOptions();
        void SetDefaultFolder(IShellItem folder);
        void SetFolder(IShellItem folder);
        IShellItem GetFolder();
        IShellItem GetCurrentSelection();
        void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string name);
        [return: MarshalAs(UnmanagedType.LPWStr)] string GetFileName();
        void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
        void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
        void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
        IShellItem GetResult();
    }

    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        nint BindToHandler(nint context, in Guid handler, in Guid id);
        IShellItem GetParent();
        [return: MarshalAs(UnmanagedType.LPWStr)] string GetDisplayName(uint form);
    }
}
