using Godot;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Multiplayer;
using MegaCrit.Sts2.addons.mega_text;

namespace Seedline;

internal sealed class RunNotice
{
    internal readonly NVerticalPopup Panel;
    internal readonly MegaRichTextLabel Body;
    internal readonly LabeledTickbox HideNotice;
    private readonly Vector2 center;

    internal RunNotice(string title, string description, Action<bool> proceed)
    {
        var popup = NGenericPopup.Create() ?? throw new InvalidOperationException("Seedline notice could not be created.");
        NModalContainer.Instance!.Add(popup);
        Panel = popup.GetNode<NVerticalPopup>("VerticalPopup");
        Panel.SetText(title, description);
        Body = Panel.GetNode<MegaRichTextLabel>("Description");
        Body.AutoSizeEnabled = false;
        Body.ScrollActive = false;
        Body.Call("SetFontSize", 24);
        Body.AnchorBottom = 0;
        Body.OffsetTop = 126;
        Body.OffsetBottom = Body.OffsetTop + Math.Max(112, Body.GetContentHeight());

        HideNotice = new LabeledTickbox
        {
            Name = "DontShowAgain",
            AccessibilityName = NoticeText.Get("DontShowAgain"),
            CaptionStyle = Body
        };
        Panel.AddChild(HideNotice);
        HideNotice.IsTicked = false;
        HideNotice.Size = HideNotice.GetCombinedMinimumSize();
        Panel.YesButton.FocusMode = Panel.NoButton.FocusMode = Control.FocusModeEnum.All;
        Panel.YesButton.FocusNeighborTop = Panel.NoButton.FocusNeighborTop = HideNotice.GetPath();
        HideNotice.FocusNeighborBottom = Panel.YesButton.GetPath();
        Panel.InitYesButton(NProceedButton.ProceedLoc, _ => proceed(HideNotice.IsTicked));
        Panel.InitNoButton(new LocString("main_menu_ui", "GENERIC_POPUP.cancel"), _ => { });
        Panel.YesButton.GrabFocus();

        // Keep the native TextureRect's width and center when the content list opens.
        Panel.Set("stretch_mode", (int)TextureRect.StretchModeEnum.Scale);
        center = Panel.GetRect().GetCenter();
        Layout(Body.OffsetBottom);
    }

    internal void Layout(float contentBottom)
    {
        HideNotice.Position = new((Panel.Size.X - HideNotice.Size.X) / 2, contentBottom + 12);
        Panel.Size = new(Panel.Size.X, HideNotice.GetRect().End.Y + 176);
        Panel.Position = center - Panel.Size / 2;
    }
}
