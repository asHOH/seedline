using Godot;

namespace Seedline;

internal sealed partial class RunPicker : Button
{
    internal PanelContainer Menu { get; } = new() { Visible = false };
    internal ScrollContainer Scroll { get; } = new() { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
    internal VBoxContainer Rows { get; } = new() { SizeFlagsHorizontal = SizeFlags.ExpandFill };
    private Button? selectedRow;

    public RunPicker()
    {
        Menu.AddChild(Scroll);
        Scroll.AddChild(Rows);
        Menu.Hidden += () =>
        {
            selectedRow = null;
            foreach (var child in Rows.GetChildren()) { Rows.RemoveChild(child); child.QueueFree(); }
        };
    }

    internal void OpenMenu(float maxHeight)
    {
        Menu.GlobalPosition = GlobalPosition + new Vector2(0, Size.Y);
        Menu.Size = new(Size.X, Math.Min(Rows.GetCombinedMinimumSize().Y + 12, maxHeight));
        Menu.MoveToFront();
        Menu.Show();
        if (selectedRow != null) Scroll.EnsureControlVisible(selectedRow);
    }
    internal int Selected { get; private set; }
    internal event Action? ChoiceMade;
    internal void Select(int index) => Selected = index;
    internal void Choose(int index) { Select(index); ChoiceMade?.Invoke(); }

    internal HBoxContainer AddOption(int index, string name, bool disabled, Color accent)
    {
        var option = new Button { AccessibilityName = name, Disabled = disabled, CustomMinimumSize = new(0, 38) };
        Rows.AddChild(option);
        if (index == Selected) selectedRow = option;
        var empty = new StyleBoxEmpty();
        var highlight = new StyleBoxFlat { BgColor = new Color(accent, .16f) };
        foreach (var state in new[] { "normal", "disabled" }) option.AddThemeStyleboxOverride(state, empty);
        foreach (var state in new[] { "hover", "pressed", "focus" }) option.AddThemeStyleboxOverride(state, highlight);
        if (disabled) option.Modulate = new Color(1, 1, 1, .48f);
        option.Pressed += () => { Menu.Hide(); if (Selected != index) Choose(index); };

        var content = new HBoxContainer();
        content.AddThemeConstantOverride("separation", 9);
        option.AddChild(content);
        content.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        content.OffsetLeft = 3;
        content.AddChild(new TextureRect
        {
            Name = "SelectionDot",
            Texture = index == Selected ? GetThemeIcon("radio_checked", "PopupMenu") : null,
            CustomMinimumSize = new(16, 16),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            SizeFlagsVertical = SizeFlags.ShrinkCenter
        });
        return content;
    }
}
