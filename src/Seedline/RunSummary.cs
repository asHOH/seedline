using System.Globalization;
using Godot;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using static Seedline.ComparisonUi;
using static Seedline.NoticeText;
using static Seedline.RunFormat;

namespace Seedline;

internal static class RunSummary
{
    internal static Texture2D? CharacterIcon(RunHistory run) => run.Players.Count == 1
        ? SaveUtil.CharacterOrDeprecated(run.Players[0].Character).IconTexture : null;

    internal static Label ResultLabel(RunHistory run) => Text(Result(run), 22, run.Win ? Gain : Loss);

    internal static TextureRect ProfileBadge(int profile, int size = 28)
    {
        var icon = (profile - 1) % ProfileSlots.NativeCount + 1;
        var badge = Icon(GD.Load<Texture2D>(ImageHelper.GetImagePath($"ui/profile/profile_icon_{icon}.png")), ProfileName(profile));
        badge.Name = "ProfileBadge";
        badge.MouseFilter = Control.MouseFilterEnum.Ignore;
        badge.Size = new(size, size);
        if (profile > ProfileSlots.NativeCount)
        {
            // Cover the native icon's Roman numeral with the actual slot number.
            var number = Text(profile.ToString(CultureInfo.InvariantCulture), size * 3 / 5, Colors.White, localizeFont: false);
            number.HorizontalAlignment = HorizontalAlignment.Center;
            number.VerticalAlignment = VerticalAlignment.Center;
            var plate = new StyleBoxFlat { BgColor = new Color("101624") };
            plate.SetCornerRadiusAll(size / 7);
            number.AddThemeStyleboxOverride("normal", plate);
            badge.AddChild(number);
            number.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            number.OffsetLeft = number.OffsetTop = size / 4;
        }
        return badge;
    }

    internal static void AddSourceBadge(HBoxContainer row, SavedRun run)
    {
        if (run.HistoryId.Source == HistorySource.Imported) row.AddChild(ImportedBadge());
        else if (run.HistoryId.Profile != 0) row.AddChild(ProfileBadge(run.HistoryId.Profile));
    }

    private static readonly Texture2D ImportIcon = SvgIcon("<path d='M16 4v15m-6-6 6 6 6-6M5 19v8h22v-8'/>", Neutral);

    internal static TextureRect ImportedBadge()
    {
        var badge = Icon(ImportIcon, Comparison("Imported"));
        badge.Name = "ImportedBadge";
        badge.MouseFilter = Control.MouseFilterEnum.Ignore;
        return badge;
    }

    internal static TextureRect AscensionBadge(string level)
    {
        var flame = Icon(GD.Load<Texture2D>("res://images/atlases/ui_atlas.sprites/top_bar/top_bar_ascension.tres"), "", 34);
        flame.Name = "AscensionBadge";
        flame.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        flame.MouseFilter = Control.MouseFilterEnum.Ignore;
        var number = Text(level, 16, new Color("fff6e2"));
        number.HorizontalAlignment = HorizontalAlignment.Center;
        number.VerticalAlignment = VerticalAlignment.Center;
        number.MouseFilter = Control.MouseFilterEnum.Ignore;
        // Character select uses an 18 px outline on a 36 px number.
        number.AddThemeConstantOverride("outline_size", 8);
        number.AddThemeColorOverride("font_shadow_color", new Color(0, 0, 0, .25f));
        number.AddThemeConstantOverride("shadow_offset_x", 2);
        number.AddThemeConstantOverride("shadow_offset_y", 2);
        number.AddThemeColorOverride("font_outline_color", new Color("593400"));
        flame.AddChild(number);
        number.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        number.OffsetTop = number.OffsetBottom = 5;
        return flame;
    }

    internal static HBoxContainer MenuTime(string value, int size, Color color, List<Control>[] columns)
    {
        var time = Row(0);
        time.Name = "Time";
        var parts = value.Split(':');
        for (int i = 0; i < parts.Length; i++)
        {
            if (i > 0) time.AddChild(Text(":", size, color));
            var part = Text(parts[i], size, color);
            part.Name = $"Part{i}";
            part.HorizontalAlignment = i + 1 < parts.Length ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            time.AddChild(part);
            columns[i].Add(part);
        }
        return time;
    }

    internal static HBoxContainer Metric(string icon, string value, string accessibleName, Color color, List<Control>[]? timeColumns = null)
    {
        var row = Row(5);
        row.AddChild(Icon(GD.Load<Texture2D>($"res://images/atlases/ui_atlas.sprites/top_bar/{icon}.tres"), Comparison(accessibleName)));
        row.AddChild(timeColumns != null ? MenuTime(value, 23, color, timeColumns) : Text(value, 23, color));
        return row;
    }

    internal static void AddSummary(SavedRun run, Color color, HBoxContainer metrics, bool showAscension = false,
        HBoxContainer? outcome = null, List<Control>[]? duration = null)
    {
        metrics.Visible = true;
        outcome ??= metrics;
        outcome.AddChild(ResultLabel(run.History));
        if (!run.History.Win)
            outcome.AddChild(Metric("top_bar_floor", SavedRun.FloorCount(run.History).ToString(), "Floor", run.Defeated ? Loss : color));
        var clock = Metric("timer_icon", RunDuration(run), "Duration", color, duration);
        clock.Name = "Duration";
        metrics.AddChild(clock);
        if ((int?)run.Records?["reloads"] is { } count) metrics.AddChild(Text(ReloadLabel(count), 22, color));
        if (showAscension) metrics.AddChild(AscensionBadge(run.History.Ascension.ToString()));
        if (ModeLabel(run.History.GameMode) is { } mode) metrics.AddChild(Text(mode, 22, color));
        AddSourceBadge(metrics, run);
        IgnoreMouse(metrics);
    }
}
