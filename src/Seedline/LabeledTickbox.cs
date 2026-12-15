using Godot;
using Godot.NativeInterop;
using MegaCrit.Sts2.Core.ControllerInput;
using MegaCrit.Sts2.Core.Nodes.CommonUi;

namespace Seedline;

internal sealed partial class LabeledTickbox : NTickbox
{
    private static readonly StringName notificationCallback = nameof(_Notification);

    internal RichTextLabel? CaptionStyle { get; init; }

    public override void _Ready()
    {
        FocusMode = FocusModeEnum.All;

        var visuals = GD.Load<PackedScene>("res://scenes/ui/tickbox.tscn").Instantiate<Control>();
        AddChild(visuals);
        visuals.Owner = this;
        visuals.UniqueNameInOwner = true;
        visuals.Position = new(-14, -8);
        visuals.Scale = new(.75f, .75f);
        var label = CaptionStyle == null ? RunComparisonScreen.Text(AccessibilityName, 22, Colors.White) :
            new Label { Text = AccessibilityName, MouseFilter = MouseFilterEnum.Ignore };
        if (CaptionStyle is { } style)
        {
            label.AddThemeFontOverride("font", style.GetThemeFont("normal_font"));
            label.AddThemeFontSizeOverride("font_size", style.GetThemeFontSize("normal_font_size"));
            label.AddThemeColorOverride("font_color", style.GetThemeColor("default_color"));
            label.AddThemeColorOverride("font_shadow_color", style.GetThemeColor("font_shadow_color"));
            label.AddThemeConstantOverride("shadow_offset_x", style.GetThemeConstant("shadow_offset_x"));
            label.AddThemeConstantOverride("shadow_offset_y", style.GetThemeConstant("shadow_offset_y"));
        }
        label.Name = "Caption";
        AddChild(label);
        var captionInset = CaptionStyle == null ? 40 : 50;
        CustomMinimumSize = new(captionInset + label.GetCombinedMinimumSize().X, 48);
        label.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        label.OffsetLeft = captionInset;
        label.VerticalAlignment = VerticalAlignment.Center;

        ConnectSignals();
        Toggled += _ => QueueAccessibilityUpdate();
    }

    public override void _GuiInput(InputEvent inputEvent)
    {
        base._GuiInput(inputEvent);
        // The popup also binds Select to Proceed through the unhandled-input hotkey manager.
        if (inputEvent.IsAction(MegaInput.select))
            AcceptEvent();
    }

    public override void _Notification(int what)
    {
        if (what != NotificationAccessibilityUpdate) return;
        var element = GetAccessibilityElement();
        DisplayServer.AccessibilityUpdateSetRole(element, DisplayServer.AccessibilityRole.CheckBox);
        DisplayServer.AccessibilityUpdateSetChecked(element, IsTicked);
        DisplayServer.AccessibilityUpdateAddAction(element, DisplayServer.AccessibilityAction.Click,
            Callable.From<Variant>(_ => ForceToggleTick()));
    }

    // The game assembly supplies NTickbox's callbacks. This mod does not run Godot's script generator.
    protected override bool HasGodotClassMethod(in godot_string_name method) =>
        method == notificationCallback || base.HasGodotClassMethod(in method);
}
