using System.Text.Json.Nodes;
using Godot;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Localization.Fonts;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using MegaCrit.Sts2.Core.Nodes.Relics;
using MegaCrit.Sts2.Core.Saves;
using CardDifference = Seedline.RunComparisonInventory.CardDifference;

namespace Seedline;

internal abstract partial class ComparisonInventorySlot : NClickableControl
{
    internal Action? Activated, FocusedItem, UnfocusedItem;
    protected Control Icon = null!;
    protected Tween? Hover;
    protected abstract float HoverScale { get; }
    protected virtual void Animate(bool focused) =>
        Hover = AnimateIcon(Icon, Hover, focused ? HoverScale : 1);

    internal static Tween AnimateIcon(Control icon, Tween? previous, float scale)
    {
        previous?.Kill();
        var tween = icon.CreateTween().SetParallel();
        if (scale == 1) tween.SetTrans(Tween.TransitionType.Expo).SetEase(Tween.EaseType.Out);
        tween.TweenProperty(icon, "scale", Vector2.One * scale, scale == 1 ? .5 : .05);
        return tween;
    }

    protected ComparisonInventorySlot()
    {
        MouseDefaultCursorShape = CursorShape.Help;
        FocusMode = FocusModeEnum.All;
        Ready += ConnectSignals;
    }
    protected override void OnFocus() { Animate(true); FocusedItem?.Invoke(); }
    protected override void OnUnfocus()
    {
        NHoverTipSet.Remove(this);
        Animate(false);
        UnfocusedItem?.Invoke();
    }
    protected override void OnPress() => SfxCmd.Play("event:/sfx/ui/clicks/ui_click");
    protected override void OnRelease()
    {
        NHoverTipSet.Remove(this);
        Activated?.Invoke();
    }

    protected static TextureRect Sprite(Texture2D texture, int size) => new()
    {
        ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
        StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
        Texture = texture,
        Size = new(size, size),
        MouseFilter = MouseFilterEnum.Ignore,
        PivotOffset = new(size / 2, size / 2)
    };

    protected static readonly Color Cream = new("fff6e2");
    private static readonly Texture2D Plus = ComparisonUi.SvgIcon(
        "<path stroke='#0b111b' stroke-width='11' d='M16 6V26M6 16H26'/>" +
        "<path stroke-width='6' d='M16 6V26M6 16H26'/>", Colors.White);

    internal void MarkUnique(Color color, Vector2 position, bool alternate)
    {
        var mark = Sprite(Plus, 20);
        mark.Name = "UniqueMark";
        mark.Position = position - Icon.Position;
        mark.TextureFilter = TextureFilterEnum.Linear;
        if (alternate) mark.RotationDegrees = 45;
        mark.Modulate = color;
        Icon.AddChild(mark);
        AccessibilityName = (alternate ? "× " : "+ ") + AccessibilityName;
    }

    internal static readonly Color LostText = new("78828d");
    internal static Label ItemTitle(string text, Color color) => Caption(text, CaptionStyle.Title, color);
    protected enum CaptionStyle { Title, Loss, Counter }
    private static readonly Dictionary<(string Language, CaptionStyle Style), Theme> themes = [];
    protected static Label Caption(string text, CaptionStyle style, Color color)
    {
        var language = LocManager.Instance.Language;
        if (!themes.TryGetValue((language, style), out var theme))
        {
            bool counter = style == CaptionStyle.Counter;
            var font = counter ? GD.Load<Font>("res://themes/kreon_bold_glyph_space_one.tres")
                : FontManager.GetSubstituteFont(language, FontType.Regular) ?? GD.Load<Font>("res://themes/kreon_regular_shared.tres");
            theme = new Theme();
            theme.SetFont("font", "Label", font);
            theme.SetFontSize("font_size", "Label", counter ? 18 : 24);
            theme.SetColor("font_color", "Label", Cream);
            if (style != CaptionStyle.Loss)
            {
                theme.SetColor("font_shadow_color", "Label", new Color(counter ? "00000030" : "000000c0"));
                theme.SetConstant("shadow_offset_x", "Label", counter ? 2 : 3);
                theme.SetConstant("shadow_offset_y", "Label", 2);
            }
            if (counter)
            {
                theme.SetColor("font_outline_color", "Label", new Color(.15f, .1409f, .111f));
                theme.SetConstant("outline_size", "Label", 10);
                theme.SetConstant("shadow_outline_size", "Label", 10);
            }
            themes.Add((language, style), theme);
        }
        var label = new Label { Theme = theme, Text = text, MouseFilter = MouseFilterEnum.Ignore, VerticalAlignment = VerticalAlignment.Center };
        if (color != Cream) label.AddThemeColorOverride("font_color", color);
        return label;
    }
}

internal sealed partial class ComparisonRelicSlot : ComparisonInventorySlot
{
    protected override float HoverScale => 1.25f;
    internal ModelId RelicId { get; private set; } = null!;
    private static readonly ShaderMaterial RelicMaterial = GD.Load<ShaderMaterial>(NRelic.relicMatPath);

    internal static void ApplyState(TextureRect icon, RelicModel model)
    {
        if (!model.IsWax && !model.IsMelted && model.Status == default) return;
        icon.Material = (Material)RelicMaterial.Duplicate();
        model.UpdateTexture(icon);
    }

    internal void Bind(RelicModel model, bool lost)
    {
        RelicId = model.Id;
        AccessibilityName = model.Title.GetFormattedText();
        if (lost) Modulate = ComparisonUi.Unavailable;
        var icon = Sprite(model.Icon, 60);
        Icon = icon;
        icon.Position = new(4, 4);
        ApplyState(icon, model);
        var outline = Sprite(model.IconOutline, 60);
        outline.ShowBehindParent = true;
        outline.SelfModulate = new Color("00000080");
        icon.AddChild(outline);
        AddChild(icon);
        if (lost || !(model.ShowCounter || model.Id.Entry == "WINGED_BOOTS")) return;
        var counter = Caption(model.DisplayAmount.ToString(), CaptionStyle.Counter, Cream);
        counter.Name = "RelicCounter";
        counter.HorizontalAlignment = HorizontalAlignment.Right;
        counter.VerticalAlignment = VerticalAlignment.Bottom;
        counter.Position = new(32, 35);
        counter.Size = new(32, 32);
        AddChild(counter);
    }
}

internal sealed partial class ComparisonCardRow : ComparisonInventorySlot
{
    internal sealed record Display(CardModel Model, string Title, int Upgrade, Texture2D? Enchantment);
    internal ModelId CardId { get; private set; } = null!;
    internal int Upgrade { get; private set; }
    internal int Amount { get; private set; }
    internal Label Title { get; private set; } = null!;
    protected override float HoverScale => 1.5f;
    private const int TitleLeft = 42, HoverShift = 8;

    internal static Color TitleColor(int upgrade) => upgrade > 0 ? StsColors.green : Cream;

    internal static Display Describe(SavedRun run, RunComparisonInventory.Copy copy) =>
        Describe(copy.Value, () => run.Previews.Card(copy));

    internal static Display Describe(JsonNode state, Func<CardModel> read)
    {
        var model = SaveUtil.CardOrDeprecated(ModelId.Deserialize((string)state["id"]!));
        if (model.Id.Entry is "DINGY_DAGGER" or "MAD_SCIENCE" || HistoryCards.NeedsBinding(model))
        {
            model = read();
            return new(model, model.Title, model.CurrentUpgradeLevel, model.Enchantment?.Icon);
        }
        if (model.Id.Entry == "DEPRECATED_CARD") return new(model, model.Title, 0, null);
        var upgrade = (int?)state["current_upgrade_level"] ?? 0;
        var title = model.Title + (upgrade <= 0 ? "" : model.MaxUpgradeLevel > 1 ? $"+{upgrade}" : "+");
        var icon = state["enchantment"]?["id"] is { } id ? SaveUtil.EnchantmentOrDeprecated(ModelId.Deserialize((string)id!)).Icon : null;
        return new(model, title, upgrade, icon);
    }

    internal static TextureRect CardIcon(Display card, int size)
    {
        var back = Sprite(ComparisonCardFace.Texture("card_back"), size);
        back.TextureFilter = TextureFilterEnum.Nearest;
        back.SelfModulate = card.Model.Pool.DeckEntryCardColor;
        back.Material = card.Model.FrameMaterial;
        var scale = size / 32f;
        back.AddChild(new ComparisonCardFace(card.Model.Type, card.Model.Rarity) { Scale = Vector2.One * scale });
        if (card.Enchantment != null)
        {
            var enchantment = Sprite(card.Enchantment, Mathf.RoundToInt(24 * scale));
            enchantment.Position = new Vector2(18, 12) * scale;
            back.AddChild(enchantment);
        }
        return back;
    }

    private static readonly Texture2D Copies = ComparisonUi.SvgIcon(
        "<path stroke-width='3' d='M7 22H4V4H19V7'/><rect x='10' y='10' width='17' height='18' rx='2' stroke-width='3.5'/>", Colors.White);
    private static readonly Texture2D Sparkles = ComparisonUi.SvgIcon(
        "<path fill='white' stroke='none' d='M12 3Q14 15 24 17Q14 19 12 31Q10 19 0 17Q10 15 12 3M24 0Q25 6 31 7Q25 8 24 14Q23 8 17 7Q23 6 24 0'/>");

    private static IEnumerable<(CardDifference Kind, string Label, Control Mark)> DifferenceMarks(CardDifference differences)
    {
        if (differences.HasFlag(CardDifference.Copies))
            yield return (CardDifference.Copies, "More copies kept", Sprite(Copies, 20));
        if (differences.HasFlag(CardDifference.Upgrade))
        {
            var arrow = ComparisonUi.Text("↑", 20, Colors.White);
            arrow.AddThemeConstantOverride("outline_size", 1);
            arrow.AddThemeColorOverride("font_outline_color", Colors.White);
            arrow.HorizontalAlignment = HorizontalAlignment.Center;
            arrow.VerticalAlignment = VerticalAlignment.Center;
            arrow.Size = new(20, 48);
            yield return (CardDifference.Upgrade, "More upgrades", arrow);
        }
        if (differences.HasFlag(CardDifference.Enchantment))
            yield return (CardDifference.Enchantment, "Different enchantments", Sprite(Sparkles, 20));
        if (differences.HasFlag(CardDifference.Removed))
            yield return (CardDifference.Removed, "More copies removed", Sprite(ComparisonUi.Marks.Trash, 20));
    }

    internal void Bind(Display card, int remaining, int lost, CardDifference differences, Color sideColor)
    {
        CardId = card.Model.Id;
        Upgrade = card.Upgrade;
        Amount = remaining == 0 ? lost : remaining;
        var text = Amount > 1 ? $"{Amount}x {card.Title}" : card.Title;
        var color = remaining == 0 ? LostText : card.Enchantment != null ? StsColors.purple : TitleColor(Upgrade);
        AccessibilityName = lost == 0 ? text : $"{text} (-{lost})";
        Icon = CardIcon(card, 32);
        if (remaining == 0) Icon.Modulate = ComparisonUi.Unavailable;
        AddChild(Icon);
        Title = ItemTitle(text, color);
        Title.Name = "Label";
        Title.Position = new(TitleLeft, -7);
        Title.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        AddChild(Title);
        // Before the row enters the tree, GetThemeFont can still return the fallback font.
        var font = Title.Theme.GetFont("font", "Label");
        var suffix = remaining > 0 && lost > 0 ? $"(-{lost})" : "";
        var icons = differences == CardDifference.None ? [] : DifferenceMarks(differences).ToArray();
        const int step = 21;
        var gap = suffix.Length == 0 ? 7 : 11;
        var available = icons.Length == 0 ? 222 : 222 - gap - HoverShift - step * icons.Length;
        var title = suffix.Length == 0 ? text : text + " ";
        var width = font.GetStringSize(title + suffix, fontSize: 24).X;
        var size = width > available ? Math.Max(20, (int)(24 * available / width)) : 24;
        if (size != 24) Title.AddThemeFontSizeOverride("font_size", size);
        var suffixWidth = suffix.Length == 0 ? 0 : Mathf.Ceil(font.GetStringSize(suffix, fontSize: size).X);
        var titleWidth = available - suffixWidth;
        var end = Math.Min(titleWidth, Mathf.Ceil(font.GetStringSize(title, fontSize: size).X));
        Title.Size = new(suffix.Length == 0 ? titleWidth : end, 48);
        if (suffix.Length > 0)
        {
            var count = Caption(suffix, CaptionStyle.Loss, LostText);
            if (size != 24) count.AddThemeFontSizeOverride("font_size", size);
            count.Name = "LostCount";
            count.Position = new(end, 0);
            count.Size = new(0, 48);
            Title.AddChild(count);
        }
        var x = end + suffixWidth + gap;
        foreach (var (kind, label, badge) in icons)
        {
            badge.Name = $"Difference{kind}";
            badge.Position = new(x, (Title.Size.Y - badge.Size.Y) / 2);
            badge.Modulate = sideColor;
            Title.AddChild(badge);
            AccessibilityName += " · " + NoticeText.Comparison(label);
            x += step;
        }
    }

    protected override void Animate(bool focused)
    {
        base.Animate(focused);
        var shift = IsLayoutRtl() ? -HoverShift : HoverShift;
        Hover!.TweenProperty(Title, "position:x", focused ? TitleLeft + shift : TitleLeft, focused ? .05 : .5);
    }
}

// The back uses the game's frame shader. Its five unshaded foreground layers share one canvas item.
internal sealed partial class ComparisonCardFace : Node2D
{
    internal static Texture2D Texture(string name) =>
        PreloadManager.Cache.GetCompressedTexture2D($"res://images/packed/run_history/{name}.png");
    private readonly Texture2D portrait, shadow;
    private readonly Color banner;
    internal ComparisonCardFace(CardType type, CardRarity rarity)
    {
        Draw += DrawFace;
        var shape = type switch { CardType.Attack => "attack", CardType.Power => "power", _ => "skill" };
        portrait = Texture(shape + "_portrait");
        shadow = Texture(shape + "_portrait_shadow");
        banner = rarity switch
        {
            CardRarity.Basic or CardRarity.Common => new("9c9c9c"),
            CardRarity.Uncommon => new("64ffff"),
            CardRarity.Rare => new("ffda36"),
            CardRarity.Curse => new("e669ff"),
            CardRarity.Event => new("13be1a"),
            CardRarity.Quest => new("f46836"),
            _ => Colors.White
        };
    }
    private void DrawFace()
    {
        var rect = new Rect2(0, 0, 32, 32);
        DrawTextureRect(Texture("desc_box"), rect, false, new Color("00000040"));
        DrawTextureRect(shadow, rect, false);
        DrawTextureRect(portrait, rect, false, new Color(.95f, .920075f, .6935f));
        DrawTextureRect(Texture("banner_shadow"), rect, false, banner * new Color("64ffff"));
        DrawTextureRect(Texture("banner"), rect, false, banner);
    }
}
