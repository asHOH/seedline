using Godot;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Multiplayer;

namespace Seedline;

internal static class PopupNavigation
{
    internal static void Bind(NGenericPopup popup, NVerticalPopup panel, Func<Control>? choice = null)
    {
        var controller = NControllerManager.Instance!;
        void Focus()
        {
            if (NModalContainer.Instance?.OpenModal == popup)
                (choice?.Invoke() ?? panel.YesButton).GrabFocus();
        }

        // IsYes registers a global Select shortcut after initialization. Only the focused
        // control should receive Select. Keep the native Back shortcut on No.
        Callable.From(panel.YesButton.DisconnectHotkeys).CallDeferred();
        controller.ControllerDetected += Focus;
        popup.TreeExiting += () => controller.ControllerDetected -= Focus;
        // Move focus out of the seed editor now and restore it after the native screen change.
        if (choice == null) Focus();
        if (choice == null || controller.IsUsingDirectionalNavigation) Callable.From(Focus).CallDeferred();
    }

    internal static void Link(NVerticalPopup panel, params Control[] rows)
    {
        var yes = panel.YesButton;
        var no = panel.NoButton;
        no.FocusMode = Control.FocusModeEnum.All;
        yes.FocusMode = yes.IsEnabled ? Control.FocusModeEnum.All : Control.FocusModeEnum.None;
        var primary = yes.IsEnabled ? yes : no;
        // Explicit boundaries prevent Godot's nearest-neighbor search reaching the screen behind the popup.
        for (int i = 0; i < rows.Length; i++)
        {
            var row = rows[i];
            row.FocusNeighborLeft = row.FocusNeighborRight = row.GetPath();
            row.FocusNeighborTop = (i == 0 ? row : rows[i - 1]).GetPath();
            row.FocusNeighborBottom = (i + 1 == rows.Length ? primary : rows[i + 1]).GetPath();
        }
        no.FocusNeighborLeft = no.FocusNeighborBottom = no.GetPath();
        yes.FocusNeighborRight = yes.FocusNeighborBottom = yes.GetPath();
        no.FocusNeighborRight = primary.GetPath();
        yes.FocusNeighborLeft = no.GetPath();
        no.FocusNeighborTop = (rows.LastOrDefault() ?? no).GetPath();
        yes.FocusNeighborTop = (rows.LastOrDefault() ?? yes).GetPath();

        Control[] order = yes.IsEnabled ? [.. rows, yes, no] : [.. rows, no];
        for (int i = 0; i < order.Length; i++)
        {
            var next = order[(i + 1) % order.Length];
            order[i].FocusNext = next.GetPath();
            next.FocusPrevious = order[i].GetPath();
        }
    }
}
