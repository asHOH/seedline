using System.Globalization;
using System.Text.Json.Nodes;
using Godot;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Nodes.Potions;

namespace Seedline;

internal sealed partial class RunComparisonScreen
{
    private static string Words(string key) => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(
        key.Split('.').Last().Replace('_', ' ').ToLowerInvariant());

    private static IEnumerable<JsonObject> AtRoom(JsonNode? records, string key, int act, int point, int room) =>
        (records?[key] as JsonArray ?? []).OfType<JsonObject>().Where(row =>
            row["at"] is JsonArray at && (int)at[0]! == act && (int)at[1]! == point && (int)at[2]! == room);

    internal static void AddBootsMarker(Line2D edge, JsonNode? records, int floor, int side, Vector2 midpoint, bool sharedEndpoints = false)
    {
        if (!RunComparisonData.UsedBootsOnFloor(records, floor)) return;
        if (sharedEndpoints && side == 1 && edge.GetNodeOrNull<PanelContainer>("BootsUse0") is { } shared)
        {
            shared.Name = "SharedBootsUse";
            shared.AddThemeStyleboxOverride("panel", ItemStyle(Muted));
            shared.TooltipText = "Both runs used Winged Boots to reach this floor.";
            return;
        }
        const string hint = "Winged Boots used to reach this floor.";
        var badge = new PanelContainer { Name = $"BootsUse{side}", TooltipText = hint, MouseFilter = Control.MouseFilterEnum.Ignore };
        badge.AddThemeStyleboxOverride("panel", ItemStyle(side == 0 ? Gold : Blue));
        var icon = RoomIcon(ModelDb.Relic<WingedBoots>().Icon, hint, 17);
        icon.MouseFilter = Control.MouseFilterEnum.Ignore;
        badge.AddChild(icon);
        edge.AddChild(badge);
        var size = badge.GetCombinedMinimumSize();
        badge.Position = midpoint - size / 2;
        if (edge.GetNodeOrNull<Control>("BootsUse0") is { } first && side == 1)
        {
            first.Position -= new Vector2(0, size.Y / 2);
            badge.Position += new Vector2(0, size.Y / 2);
        }
    }

    internal static void UnvisitedStart(HBoxContainer row, SavedRun run, int side, NinePatchRect? background = null)
    {
        var box = Column(2);
        box.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        row.AddChild(box);
        if (Floors(run.History) != 0) return;
        UnvisitedCheckpoint(box, run.Json["seedline_comparison"], 1, Owner(run), background);
        if (box.GetChildCount() > 0)
            box.GetChild<Label>(0).AddThemeColorOverride("font_color", side == 0 ? Gold : Blue);
    }

    private static Dictionary<string, string> FloorTimes(SavedRun run, int floor)
    {
        var spans = new Dictionary<string, string>();
        var records = run.Json["seedline_comparison"];
        var precise = (long?)records?["run_time_ds"];
        if (records?[precise.HasValue ? "floor_times_ds" : "floor_times"] is not JsonArray times) return spans;
        static long? Entry(JsonNode? time) => (long?)(time is JsonArray pair ? pair[0] : time);
        var current = times.ElementAtOrDefault(floor - 1);
        if (Entry(current) is not { } start) return spans;
        long? end = floor < times.Count ? Entry(times[floor]) : floor == Floors(run.History) ? precise ?? (long)run.History.RunTime : null;
        void Span(string name, long from, long? to)
        {
            if (to is not { } t || t < from) return;
            var delta = t - from;
            long seconds = precise.HasValue ? delta / 10 : delta;
            spans[name] = $"{seconds / 60}:{seconds % 60:00}" + (precise.HasValue ? $".{delta % 10}" : "");
        }
        if (current is JsonArray victory)
        {
            Span("entry", start, (long)victory[1]!);
            Span("victory", (long)victory[1]!, end);
        }
        else Span("floor", start, end);
        return spans;
    }

    private static IEnumerable<(string Kind, JsonArray? Slots, int Reloads)> Checkpoints(JsonNode? records, int floor)
    {
        var reloads = (records?["reload_locations"] as JsonArray ?? []).OfType<JsonArray>()
            .Where(row => (int)row[0]! == floor).ToDictionary(row => (string)row[1]!, row => (int)row[2]!);
        JsonArray? slots = null;
        foreach (var row in (records?["potion_belts"] as JsonArray ?? []).OfType<JsonArray>())
        {
            if ((int)row[0]! > floor) break;
            if (row.Count == 3) slots = row[2]!.AsArray();
            if ((int)row[0]! != floor) continue;
            var kind = (string)row[1]!;
            reloads.Remove(kind, out var count);
            yield return (kind, slots, count);
        }
        foreach (var (kind, count) in reloads) yield return (kind, null, count);
    }

    private static void UnvisitedCheckpoint(VBoxContainer body, JsonNode? records, int floor, Player owner, NinePatchRect? background)
    {
        var rows = CheckpointRows(records, floor, owner, background).ToArray();
        if (rows.Length == 0) return;
        body.AddChild(Text($"Last checkpoint · Floor {floor} (not visited)", 17, Muted));
        foreach (var (_, line) in rows) body.AddChild(line);
    }

    private static IEnumerable<(string Kind, Control Line)> CheckpointRows(JsonNode? records, int floor, Player owner,
        NinePatchRect? background, Dictionary<string, string>? times = null)
    {
        foreach (var (kind, slots, reloads) in Checkpoints(records, floor))
        {
            var line = Row(12);
            line.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            if (slots is { Count: > 0 }) line.AddChild(PotionBelt(slots, owner, background));
            else if (slots != null) line.AddChild(Text("No slots", 16, Muted));
            if (kind == "ancient") line.AddChild(Text(Words(kind), 17, Muted));
            if (reloads > 0) line.AddChild(Text($"↻ {reloads}", 17, Gold));
            var span = kind == "entry" && times?.ContainsKey("floor") == true ? "floor" : kind;
            if (times != null && times.Remove(span, out var duration)) line.AddChild(Duration(duration, span));
            yield return (kind, line);
        }
        if (times != null)
            foreach (var (kind, duration) in times)
            {
                var line = Row(12);
                if (kind == "floor") line.AddChild(Text("Floor", 17, Muted));
                line.AddChild(Duration(duration, kind));
                yield return (kind, line);
            }
    }
    private static Control Duration(string value, string kind)
    {
        var hint = kind switch { "entry" => "Combat duration", "victory" => "Time from victory to leaving the floor", _ => "Time on this floor" };
        var row = Metric("timer_icon", value, hint, Muted);
        row.GetChild<TextureRect>(0).CustomMinimumSize = new(16, 16);
        row.GetChild<TextureRect>(0).SelfModulate = ImageTint;
        row.GetChild<Label>(1).AddThemeFontSizeOverride("font_size", 16);
        return row;
    }

    private static Control PotionBelt(JsonArray slots, Player owner, NinePatchRect? background)
    {
        const float scale = .5f;
        var size = new Vector2(30 + slots.Count * 62, 71);
        var frame = new Control { CustomMinimumSize = size * scale, SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin };
        var belt = background == null ? new NinePatchRect() : (NinePatchRect)background.Duplicate(0);
        belt.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopLeft);
        belt.Position = Vector2.Zero;
        belt.Size = size;
        belt.Scale = Vector2.One * scale;
        belt.Modulate = ImageTint;
        frame.AddChild(belt);
        for (int i = 0; i < slots.Count; i++)
        {
            var holder = NPotionHolder.Create(isUsable: false);
            holder.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopLeft);
            holder.Size = new(60, 60);
            holder.Position = new(15 + 62 * i, 5);
            if (slots[i] is JsonValue value)
            {
                var id = ModelId.Deserialize(value.GetValue<string>());
                var model = ModelDb.GetByIdOrNull<PotionModel>(id)?.ToMutable();
                if (model != null)
                {
                    model.Owner = owner;
                    holder.Ready += () =>
                    {
                        var potion = NPotion.Create(model)!;
                        holder.AddPotion(potion);
                        potion.Position = Vector2.Zero;
                    };
                }
                else holder.AddChild(Text(Words(id.Entry), 16, Muted));
            }
            belt.AddChild(holder);
        }
        return frame;
    }

    private static string Cause(JsonNode? cause)
    {
        if (cause == null) return "Unknown cause";
        if (cause is JsonArray move) return ModelName((string)move[0]!);
        return ModelName(cause.GetValue<string>());
    }

    private static string ModelName(string key)
    {
        if (key.Count(c => c == '.') != 1) return Words(key);
        return ModelDb.GetByIdOrNull<AbstractModel>(ModelId.Deserialize(key)) switch
        {
            MonsterModel monster => monster.Title.GetFormattedText(),
            PotionModel potion => potion.Title.GetFormattedText(),
            RelicModel relic => relic.Title.GetFormattedText(),
            CardModel card => card.Title,
            PowerModel power => power.Title.GetFormattedText(),
            _ => Words(key)
        };
    }

    private static void TurnLosses(VBoxContainer body, MarginContainer hpCell, JsonObject[] fights)
    {
        var overlay = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        hpCell.AddChild(overlay);
        var toggle = new Button { Name = "TurnLossToggle", Text = "▸", Flat = true, AccessibilityName = "HP loss by turn",
            MouseDefaultCursorShape = Control.CursorShape.PointingHand };
        toggle.AddThemeFontSizeOverride("font_size", 18);
        foreach (var state in new[] { "normal", "hover", "pressed", "hover_pressed", "focus" })
            toggle.AddThemeStyleboxOverride(state, new StyleBoxEmpty());
        toggle.AddThemeColorOverride("font_color", new Color("939eab"));
        toggle.AddThemeColorOverride("font_hover_color", Muted);
        toggle.AddThemeColorOverride("font_pressed_color", Muted);
        overlay.AddChild(toggle);
        toggle.AnchorBottom = 1;
        toggle.OffsetLeft = -hpCell.GetThemeConstant("margin_left");
        toggle.OffsetRight = -2;
        var details = Column(3);
        details.Visible = false;
        body.AddChild(details);
        toggle.Pressed += () =>
        {
            if (details.GetChildCount() == 0)
                for (int i = 0; i < fights.Length; i++)
                {
                    if (fights.Length > 1) details.AddChild(Text($"Fight {i + 1}", 16, Muted));
                    TurnGrid(details, fights[i]["turns"]!.AsArray());
                }
            details.Visible = !details.Visible;
            toggle.Text = details.Visible ? "▾" : "▸";
        };
    }

    private static void TurnGrid(VBoxContainer body, JsonArray turns)
    {
        if (turns.Count == 0) { body.AddChild(Text("No turns started", 17, Muted)); return; }
        var damaging = turns.Select((turn, index) => (Sides: turn!.AsArray(), Number: index + 1))
            .Where(t => t.Sides.OfType<JsonArray>().Any(losses => losses.Any(loss => (long)loss![1]! > 0))).ToArray();
        if (damaging.Length == 0) { body.AddChild(Text("No HP lost", 17, Muted)); return; }
        var grid = new GridContainer { Columns = 3 };
        grid.AddThemeConstantOverride("h_separation", 12);
        body.AddChild(grid);
        foreach (var title in new[] { "Turn", "Player turn", "Enemy turn" }) grid.AddChild(Text(title, 16, Muted));
        foreach (var (sides, number) in damaging)
        {
            grid.AddChild(Text(number.ToString(), 17, Muted));
            for (int side = 0; side < 2; side++)
            {
                var losses = sides.ElementAtOrDefault(side) as JsonArray;
                var cell = Column(1);
                grid.AddChild(cell);
                if (losses == null) cell.AddChild(Text("Not started", 16, Muted));
                else if (losses.Count == 0) cell.AddChild(Text("0", 17, Muted));
                else
                {
                    cell.AddChild(Text($"−{losses.Sum(l => (long)l![1]!)}", 17, Loss));
                    foreach (var source in losses.GroupBy(loss => Cause(loss![0])))
                    {
                        var line = Text($"{source.Key}  −{source.Sum(loss => (long)loss![1]!)}", 15, Muted);
                        line.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                        line.CustomMinimumSize = new(190, 0);
                        cell.AddChild(line);
                    }
                }
            }
        }
    }

    private static string? ChosenTitleKey(JsonObject menu)
    {
        if ((int?)menu["chosen"] is not { } index) return null;
        var option = menu["options"]![index]!;
        var key = (string)(option is JsonArray pair ? pair[0]! : option)!;
        if (key.StartsWith("POTION.", StringComparison.Ordinal)) return "THE_FUTURE_OF_POTIONS.pages.INITIAL.options.POTION.title";
        return (key.StartsWith("RELIC.", StringComparison.Ordinal) ? key[6..] : key) + ".title";
    }

    private static void RecordedMenu(VBoxContainer body, JsonObject menu)
    {
        var options = menu["options"]!.AsArray();
        var list = Column(2);
        body.AddChild(list);
        string Option(string key) => LocString.GetIfExists("events", key + ".title") is { } title &&
            !title.GetRawText().Contains('{') ? title.GetFormattedText() : ModelName(key);
        for (int i = 0; i < options.Count; i++)
        {
            var name = options[i] is JsonArray pair ? $"{Option((string)pair[0]!)} · {ModelName((string)pair[1]!)}" : Option((string)options[i]!);
            var chosen = (int?)menu["chosen"] == i;
            list.AddChild(Text((chosen ? "✓ " : "• ") + name, 18, chosen ? Gain : Muted));
        }
    }
}
