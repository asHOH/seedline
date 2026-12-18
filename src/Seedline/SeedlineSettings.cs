using Godot;
using HarmonyLib;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Multiplayer;
using MegaCrit.Sts2.Core.Nodes.Screens.Settings;

namespace Seedline;

[OptionalPatch("DiagnosticExport")]
[HarmonyPatch(typeof(NSettingsScreen), "LocalizeLabels")]
internal static class SeedlineSettings
{
    private static void Postfix(NSettingsScreen __instance)
    {
        var panel = __instance.GetNode<NSettingsPanel>("%GeneralSettings");
        var source = panel.Content.GetNode<Control>("SendFeedback");
        var index = source.GetIndex() + 1;

        void ActionRow(string name, string buttonName, string caption, Action<NButton> pressed)
        {
            var row = panel.Content.GetNodeOrNull<Control>(name);
            if (row == null)
            {
                var divider = (Control)panel.Content.GetNode<Control>("SendFeedbackDivider").Duplicate(0);
                divider.Name = name + "Divider";
                divider.UniqueNameInOwner = false;
                panel.Content.AddChild(divider);
                panel.Content.MoveChild(divider, index);
                row = (Control)source.Duplicate((int)(Node.DuplicateFlags.Scripts | Node.DuplicateFlags.Groups));
                row.Name = name;
                row.UniqueNameInOwner = false;
                foreach (var child in row.FindChildren("*", owned: false))
                    child.UniqueNameInOwner = false;
                var button = row.FindChildren("*", owned: false).OfType<NOpenFeedbackScreenButton>().Single();
                button.Name = buttonName;
                panel.Content.AddChild(row);
                panel.Content.MoveChild(row, index + 1);
                button.Connect(NClickableControl.SignalName.Released, Callable.From(pressed));
            }
            row.GetNode<MegaRichTextLabel>("Label").Text = NoticeText.Get("DiagnosticsModName");
            // Fit long translations inside the painted button, not its wider click target.
            var label = row.GetNode<NButton>(buttonName).GetNode<MegaLabel>("Label");
            label.ClipText = true;
            label.OffsetLeft = 52;
            label.OffsetRight = -52;
            label.SetTextAutoSize(NoticeText.Get(caption));
            index = row.GetIndex() + 1;
        }

        ActionRow("SeedlineDiagnostics", "ExportButton", "ExportDiagnostics",
            button => TaskHelper.RunSafely(DiagnosticExport.Export(__instance, button)));
        ActionRow("SeedlinePrompts", "ResetButton", "ResetPrompts", button => ConfirmReset(__instance, button));
        panel.CallDeferred(NSettingsPanel.MethodName.RefreshSize);
        panel.CallDeferred(NSettingsPanel.MethodName.UpdateNavigation);
    }

    private static void ConfirmReset(NSettingsScreen screen, NButton button)
    {
        var modal = NModalContainer.Instance!;
        if (modal.OpenModal != null) return;
        var prompts = PromptPreferences.Current;
        var popup = NGenericPopup.Create()!;
        modal.Add(popup);
        var panel = popup.GetNode<NVerticalPopup>("VerticalPopup");
        panel.SetText(NoticeText.Get("DiagnosticsModName"), NoticeText.Get("ResetPromptsBody"));
        panel.InitNoButton(new LocString("main_menu_ui", "GENERIC_POPUP.cancel"), _ => { });
        panel.NoButton.SetText(NoticeText.Get("Cancel"));
        panel.InitYesButton(new LocString("main_menu_ui", "GENERIC_POPUP.confirm"), _ =>
        {
            if (modal.OpenModal != popup || prompts != PromptPreferences.Current) return;
            var message = NoticeText.Get(prompts.Reset() ? "PromptsReset" : "ResetPromptsFailed");
            // Native settings toasts take a LocString. Resolve the message in the current language.
            const string key = "SEEDLINE_PROMPT_STATUS";
            var table = LocManager.Instance.GetTable("settings_ui");
            if (!table.HasEntry(key)) table.MergeWith(new() { [key] = "{Message}" });
            var toast = table.GetLocString(key);
            toast.Add("Message", message);
            screen.ShowToast(toast);
        });
        panel.YesButton.SetText(NoticeText.Get("Restore"));
        panel.YesButton.FocusMode = panel.NoButton.FocusMode = Control.FocusModeEnum.All;
        // The generic popup clears focus and registers Select as a global Yes shortcut.
        // Defer until both have run so Select activates only the focused button.
        var controller = NControllerManager.Instance!;
        void FocusConfirm()
        {
            if (modal.OpenModal == popup) panel.YesButton.GrabFocus();
        }
        controller.ControllerDetected += FocusConfirm;
        Callable.From(panel.YesButton.DisconnectHotkeys).CallDeferred();
        Callable.From(FocusConfirm).CallDeferred();
        popup.TreeExiting += () =>
        {
            controller.ControllerDetected -= FocusConfirm;
            if (controller.IsUsingDirectionalNavigation && button.IsVisibleInTree()) button.GrabFocus();
        };
    }
}
