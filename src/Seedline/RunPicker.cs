using Godot;
using static Seedline.ComparisonUi;

namespace Seedline;

internal sealed partial class RunPicker : ComparisonButton
{
    internal PanelContainer Menu { get; } = new() { Visible = false };
    internal ScrollContainer Scroll { get; } = new() { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
    internal VBoxContainer Rows { get; } = new() { SizeFlagsHorizontal = SizeFlags.ExpandFill };
    private Button? selectedRow;
    internal bool KeepRows { get; init; }
    private readonly Dictionary<int, (Button Row, TextureRect Dot)> retained = [];
    private bool hasNavigated;

    public RunPicker()
    {
        Menu.AddChild(Scroll);
        Scroll.AddChild(Rows);
        Scroll.GetVScrollBar().ValueChanged += _ => hasNavigated = true;
        Menu.Hidden += () =>
        {
            if (KeepRows) return;
            selectedRow = null;
            ClearChildren(Rows);
        };
    }

    internal void ApplyStyle(Color accent)
    {
        StyleButton(this, accent, picker: true);
        CustomMinimumSize = new(0, 38);
        SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        Alignment = HorizontalAlignment.Left;
        AddThemeConstantOverride("icon_max_width", 28);
        Menu.AddThemeStyleboxOverride("panel", Panel(Ink, PickerEdge));
        var arrow = ComparisonUi.Icon(Disclosure.Closed, "");
        arrow.Name = "SelectorDisclosure";
        arrow.MouseFilter = Control.MouseFilterEnum.Ignore;
        Menu.VisibilityChanged += () => arrow.Texture = Menu.Visible ? Disclosure.Open : Disclosure.Closed;
        AddChild(arrow);
        arrow.SetAnchorsPreset(Control.LayoutPreset.CenterRight);
        arrow.OffsetLeft = -32;
        arrow.OffsetRight = -4;
        arrow.OffsetTop = -14;
        arrow.OffsetBottom = 14;
    }

    internal void AttachSummary(HBoxContainer summary)
    {
        AddChild(summary);
        void Arrange() => summary.Position = new(Size.X - summary.Size.X - 36, (Size.Y - summary.Size.Y) / 2);
        summary.MinimumSizeChanged += summary.ResetSize;
        Resized += Arrange;
        summary.Resized += Arrange;
    }

    internal void OpenMenu(float maxHeight, bool fitRows = false, bool revealSelection = true)
    {
        var bounds = GetViewportRect();
        // Buttons don't measure their children. Measure once, after all shared date/metric columns are aligned.
        if (fitRows)
            foreach (var option in Rows.GetChildren().Cast<Button>())
            {
                var size = option.GetChild<Control>(0).GetCombinedMinimumSize();
                option.CustomMinimumSize = new(size.X + 3, Math.Max(38, size.Y));
            }
        var required = Rows.GetMinimumSize();
        var width = fitRows ? Math.Min(bounds.Size.X, Math.Max(Size.X, required.X + 44)) : Size.X;
        Menu.Size = new(width, Math.Min(required.Y + 12, maxHeight));
        Menu.GlobalPosition = new(Math.Clamp(GlobalPosition.X, bounds.Position.X, Math.Max(bounds.Position.X, bounds.End.X - width)),
            GlobalPosition.Y + Size.Y);
        Menu.MoveToFront();
        if (!Menu.Visible) hasNavigated = false;
        Menu.Show();
        if (revealSelection && selectedRow is { } active) RevealAfterLayout(active);
    }

    private async void RevealAfterLayout(Button active)
    {
        // Newly appended rows do not have their final scroll coordinates yet.
        var tree = GetTree();
        await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        if (GodotObject.IsInstanceValid(Menu) && Menu.IsVisibleInTree() && selectedRow == active && !hasNavigated)
            Scroll.EnsureControlVisible(active);
    }
    internal int Selected { get; private set; }
    internal event Action? ChoiceMade;
    internal void Select(int index) => Selected = index;
    internal void Choose(int index) { Select(index); ChoiceMade?.Invoke(); }

    internal void UpdateRetainedChoices(int opposite)
    {
        foreach (var (id, option) in retained)
        {
            option.Row.Disabled = id == opposite;
            option.Row.Modulate = option.Row.Disabled ? Unavailable : Colors.White;
            option.Dot.Texture = id == Selected ? GetThemeIcon("radio_checked", "PopupMenu") : null;
        }
    }

    internal InputEventMouseButton? DismissOnBackdropClick(Control backdrop, InputEvent input)
    {
        if (input is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left or MouseButton.Right } click)
            return null;
        backdrop.AcceptEvent();
        Menu.Hide();
        return click;
    }

    internal HBoxContainer AddOption(int index, string name, bool disabled, Color accent, Label? note = null)
    {
        var option = new ComparisonButton { AccessibilityName = name, Disabled = disabled, CustomMinimumSize = new(0, 38) };
        Rows.AddChild(option);
        if (index == Selected) selectedRow = option;
        var empty = new StyleBoxEmpty();
        var highlight = new StyleBoxFlat { BgColor = new Color(accent, .16f) };
        foreach (var state in new[] { "normal", "disabled" }) option.AddThemeStyleboxOverride(state, empty);
        foreach (var state in new[] { "hover", "pressed", "focus" }) option.AddThemeStyleboxOverride(state, highlight);
        if (disabled) option.Modulate = Unavailable;
        option.Pressed += () => { Menu.Hide(); if (Selected != index) Choose(index); };

        var content = new HBoxContainer();
        content.AddThemeConstantOverride("separation", 9);
        Control layout = content;
        if (note != null)
        {
            var lines = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
            lines.AddChild(content);
            lines.AddChild(note);
            layout = lines;
        }
        option.AddChild(layout);
        layout.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        layout.OffsetLeft = 3;
        var dot = new TextureRect
        {
            Name = "SelectionDot",
            Texture = index == Selected ? GetThemeIcon("radio_checked", "PopupMenu") : null,
            CustomMinimumSize = new(16, 16),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            SizeFlagsVertical = SizeFlags.ShrinkCenter
        };
        content.AddChild(dot);
        if (KeepRows) retained.Add(index, (option, dot));
        return content;
    }
}
