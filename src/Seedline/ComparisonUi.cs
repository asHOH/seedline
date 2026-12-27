using Godot;
using MegaCrit.Sts2.Core.Localization.Fonts;

namespace Seedline;

internal static class ComparisonUi
{
    internal static readonly Color Gold = new("dfbb72");
    internal static readonly Color Blue = new("82cbd8");
    internal static readonly Color Neutral = new("d4d7db");
    internal static readonly Color LeftOutline = new("dfb35c");
    internal static readonly Color RightOutline = new("67c7d8");
    internal static readonly Color Background = new("0b111b");
    internal static readonly Color PickerEdge = new("526170");
    internal static readonly Color ButtonText = new("ede7d9");
    internal static readonly Color Ink = new("121b26");
    internal static readonly Color Muted = new("aeb7c4");
    internal static readonly Color SeparatorGray = new("b3b3b3");
    internal static readonly Color Unchosen = new(1, 1, 1, .6f);
    internal static readonly Color Unavailable = new(1, 1, 1, .45f);
    internal static readonly Color Gain = new("99df9e");
    internal static readonly Color Loss = new("ff8a84");

    internal static VBoxContainer Column(int gap) { var box = new VBoxContainer(); box.AddThemeConstantOverride("separation", gap); return box; }
    internal static HBoxContainer Row(int gap) { var box = new HBoxContainer(); box.AddThemeConstantOverride("separation", gap); return box; }

    internal static void ClearChildren(Node parent)
    {
        foreach (var child in parent.GetChildren())
        {
            parent.RemoveChild(child);
            child.QueueFree();
        }
    }

    internal static void IgnoreMouse(Control control)
    {
        control.MouseFilter = Control.MouseFilterEnum.Ignore;
        foreach (var child in control.GetChildren().OfType<Control>()) IgnoreMouse(child);
    }

    private static void SetComparisonFont(Control control, bool localize = true)
    {
        control.AddThemeFontOverride("font", GD.Load<Font>("res://themes/kreon_bold_glyph_space_one.tres"));
        if (localize) control.ApplyLocaleFontSubstitution(FontType.Bold, "font");
    }

    internal static Label Text(string value, int size, Color color, bool localizeFont = true)
    {
        var label = new Label { Text = value, MouseFilter = Control.MouseFilterEnum.Ignore };
        SetComparisonFont(label, localizeFont);
        if (!localizeFont) label.Language = "en";
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", color);
        return label;
    }

    internal static Label PopupLabel(string text, RichTextLabel style)
    {
        var label = new Label { Text = text, MouseFilter = Control.MouseFilterEnum.Ignore };
        label.AddThemeFontOverride("font", style.GetThemeFont("normal_font"));
        label.AddThemeFontSizeOverride("font_size", style.GetThemeFontSize("normal_font_size"));
        label.AddThemeColorOverride("font_color", style.GetThemeColor("default_color"));
        label.AddThemeColorOverride("font_shadow_color", style.GetThemeColor("font_shadow_color"));
        label.AddThemeConstantOverride("shadow_offset_x", style.GetThemeConstant("shadow_offset_x"));
        label.AddThemeConstantOverride("shadow_offset_y", style.GetThemeConstant("shadow_offset_y"));
        return label;
    }

    internal static TextureRect Icon(Texture2D texture, string accessibleName, float size = 28) => new()
    {
        Texture = texture,
        AccessibilityName = accessibleName,
        CustomMinimumSize = new(size, size),
        ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
        StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
        MouseFilter = Control.MouseFilterEnum.Pass
    };

    internal static Texture2D SvgIcon(string paths, Color? stroke = null, int size = 32)
    {
        var image = new Image();
        image.LoadSvgFromString($"<svg xmlns='http://www.w3.org/2000/svg' width='{size}' height='{size}' viewBox='0 0 32 32'><g fill='none' stroke='#{(stroke ?? Gold).ToHtml(false)}' stroke-width='2.5' stroke-linecap='round' stroke-linejoin='round'>{paths}</g></svg>");
        return ImageTexture.CreateFromImage(image);
    }

    internal static class Disclosure
    {
        internal static readonly Texture2D Closed = SvgIcon("<path fill='#939eab' stroke='none' d='M9 8L23 16L9 24Z'/>");
        internal static readonly Texture2D Open = SvgIcon("<path fill='#939eab' stroke='none' d='M8 9L24 9L16 23Z'/>");
    }

    internal static class Marks
    {
        internal const string CopiesOutline = "<path stroke-width='3' d='M3 22V3h19M9 9h20v20H9Z'/>";
        internal static readonly Texture2D Copies = SvgIcon(CopiesOutline, Colors.White);
        internal static readonly Texture2D Upgrade = SvgIcon(
            "<path stroke-width='4.5' d='M6 15L16 6L26 15M6 26L16 17L26 26'/>", Colors.White);
        private const string TrashPath = "M5 8h22M11 8V4h10v4M8 10l1 18h14l1-18M13 13v11m6-11v11";
        internal static readonly Texture2D Trash = SvgIcon(
            $"<path d='{TrashPath}' stroke='#4c555c' stroke-width='6'/><path d='{TrashPath}' stroke-width='2.8'/>", Colors.White);
    }

    internal static StyleBoxFlat ItemStyle(Color? edge = null)
    {
        var style = new StyleBoxFlat
        {
            BgColor = Colors.Transparent,
            BorderColor = edge ?? Colors.Transparent,
            ContentMarginLeft = 2,
            ContentMarginRight = 2,
            ContentMarginTop = 0,
            ContentMarginBottom = 0
        };
        style.SetBorderWidthAll(edge.HasValue ? 2 : 0);
        style.SetCornerRadiusAll(6);
        return style;
    }

    internal static StyleBoxFlat Panel(Color fill, Color edge, int width = 1)
    {
        var style = new StyleBoxFlat
        {
            BgColor = fill,
            BorderColor = edge,
            ContentMarginLeft = 12,
            ContentMarginRight = 12,
            ContentMarginTop = 5,
            ContentMarginBottom = 5
        };
        style.SetBorderWidthAll(width);
        style.SetCornerRadiusAll(8);
        return style;
    }

    internal static void StyleIconButton(Godot.Button button, int iconSize, StyleBoxFlat highlight, float opacity,
        StyleBoxFlat? selected = null)
    {
        button.IconAlignment = HorizontalAlignment.Center;
        button.AddThemeConstantOverride("icon_max_width", iconSize);
        highlight.BgColor = new Color(Colors.White, opacity);
        button.AddThemeStyleboxOverride("hover", highlight);
        button.AddThemeStyleboxOverride("focus", highlight);
        if (selected != null) selected.BgColor = highlight.BgColor;
        button.AddThemeStyleboxOverride("pressed", selected ?? highlight);
        button.AddThemeStyleboxOverride("hover_pressed", selected ?? highlight);
    }

    internal static void StyleButton(Godot.Button button, Color accent, bool framed = false)
    {
        SetComparisonFont(button);
        button.AddThemeFontSizeOverride("font_size", 22);
        button.AddThemeColorOverride("font_color", ButtonText);
        button.AddThemeStyleboxOverride("normal", framed ? Panel(Ink, PickerEdge) : ItemStyle());
        button.AddThemeStyleboxOverride("hover", Panel(new Color("29394a"), accent, 2));
        button.AddThemeStyleboxOverride("pressed", Panel(new Color("344c5d"), accent));
        button.AddThemeStyleboxOverride("focus", Panel(new Color(0, 0, 0, 0), accent, 2));
        if (!framed)
            foreach (var state in new[] { "normal", "hover", "pressed", "focus" })
            {
                var style = button.GetThemeStylebox(state);
                style.ContentMarginLeft = style.ContentMarginRight = 4;
                style.ContentMarginTop = style.ContentMarginBottom = 4;
            }
    }

    internal static Godot.Button Button(string text, string name, Color? accent = null, bool framed = false)
    {
        var button = new ComparisonButton { Text = text, Name = name, CustomMinimumSize = new(150, 38) };
        StyleButton(button, accent ?? Neutral, framed);
        return button;
    }
}
