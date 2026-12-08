using Godot;
using Godot.NativeInterop;
using MegaCrit.Sts2.Core.Nodes.CommonUi;

namespace Seedline;

internal sealed partial class ShowAheadTickbox : NTickbox
{
    private static readonly StringName notificationCallback = nameof(_Notification);

    public override void _Ready()
    {
        AccessibilityName = NoticeText.Comparison("Show ahead");
        FocusMode = FocusModeEnum.All;
        CustomMinimumSize = new(0, 48);

        var visuals = GD.Load<PackedScene>("res://scenes/ui/tickbox.tscn").Instantiate<Control>();
        AddChild(visuals);
        visuals.Owner = this;
        visuals.UniqueNameInOwner = true;
        visuals.Position = new(-8, -8);
        visuals.Scale = new(.75f, .75f);
        var label = RunComparisonScreen.Text(AccessibilityName, 22, Colors.White);
        label.Name = "Caption";
        AddChild(label);
        label.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        label.OffsetLeft = 50;
        label.VerticalAlignment = VerticalAlignment.Center;

        ConnectSignals();
        Toggled += _ => QueueAccessibilityUpdate();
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
