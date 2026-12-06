using Godot;

namespace Seedline;

internal sealed partial class RunPicker : Button
{
    internal PopupPanel Menu { get; } = new();
    internal ScrollContainer Scroll { get; } = new() { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
    internal VBoxContainer Rows { get; } = new() { SizeFlagsHorizontal = SizeFlags.ExpandFill };
    internal int Selected { get; private set; }
    internal event Action? ChoiceMade;
    internal void Select(int index) => Selected = index;
    internal void Choose(int index) { Select(index); ChoiceMade?.Invoke(); }
}
