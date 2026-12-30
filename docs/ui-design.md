# UI design

**Color** conveys meaning consistently within each view. Prefer Oklab for gradients. Use neutral highlights for controls affecting all color-coded groups. Preserve familiar game icons and item colors.

**Opacity** controls emphasis. Dim unavailable controls and unchosen options while keeping them legible. Adjust a preview’s backdrop opacity independently so underlying text never competes with its contents.

**Borders** mark state. Distinguish hover and focus from selection. Keep the selected item’s outline, underline or native indicator visible when the pointer moves away. Never rely on color alone.

**Layout** stays stable across states. Align related values. Omit redundant labels and icons. New UI text requires explicit user permission. Keep previews off their triggers and compared items.

**Icons** retain their proportions. Match icon sizes by type within rows and columns. Give icon buttons accessible names. Use only StS2’s native hover tips. Never use Godot text tooltips or custom tooltip popups.
