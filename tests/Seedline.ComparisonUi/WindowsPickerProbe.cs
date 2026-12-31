using System.Runtime.InteropServices;
using System.Text;
using Godot;

public static partial class Probe
{
    [DllImport("user32")] private static extern nint GetWindow(nint window, uint command);
    [DllImport("user32")] private static extern nint GetActiveWindow();
    [DllImport("user32")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32")] private static extern bool IsWindowEnabled(nint window);
    [DllImport("user32")] private static extern nint GetDlgItem(nint window, int id);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern int GetWindowText(nint window, StringBuilder text, int length);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern bool SetWindowText(nint window, string text);
    [DllImport("user32")] private static extern bool PostMessage(nint window, uint message, nint wParam, nint lParam);

    private const uint EnabledPopup = 6;
    private static nint GameHandle => (nint)DisplayServer.WindowGetNativeHandle(DisplayServer.HandleType.WindowHandle);

    private static bool WindowsPickerOpen()
    {
        var game = GameHandle;
        var popup = GetWindow(game, EnabledPopup);
        return !IsWindowEnabled(game) || popup != game && IsWindowVisible(popup);
    }

    // Drive the real common dialog on the private desktop. A simulated response cannot prove ownership.
    private static async Task<nint> WaitForWindowsPicker()
    {
        const uint owner = 4;
        var game = GameHandle;
        nint dialog = 0;
        for (var i = 0; i < 120; i++)
        {
            dialog = GetWindow(game, EnabledPopup);
            if (dialog != game && IsWindowVisible(dialog) && GetActiveWindow() == dialog) break;
            await Delay(.1);
        }
        Check(GetWindow(dialog, owner) == game && IsWindowVisible(dialog) && GetActiveWindow() == dialog &&
            !IsWindowEnabled(game), "the active Windows picker is modal to the game");
        return dialog;
    }

    private static async Task RespondToPicker(nint dialog, bool folder, string? path)
    {
        const uint buttonClick = 0xf5;
        const int folderName = 0x480, fileName = 0x47c, fileTypes = 0x470;
        var edit = GetDlgItem(dialog, folder ? folderName : fileName);
        Check(IsWindowVisible(edit), folder ? "choose a folder" : "choose a file");
        if (!folder)
        {
            var filter = new StringBuilder(128);
            GetWindowText(GetDlgItem(dialog, fileTypes), filter, filter.Capacity);
            Check(filter.ToString().Contains("*.seedline"), "the Windows picker filters shared runs");
        }
        if (path != null)
        {
            Check(SetWindowText(edit, path), "fill in the selection");
            await Delay(.25);
        }
        Check(PostMessage(GetDlgItem(dialog, path == null ? 2 : 1), buttonClick, 0, 0), "respond to the picker");
        await WaitForDraw("focus after Windows picker", () => !IsWindowVisible(dialog) && GetActiveWindow() == GameHandle);
    }
}
