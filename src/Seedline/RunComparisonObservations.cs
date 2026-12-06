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

    internal static void AddBootsMarker(Control hover, JsonNode? records, int floor, int side)
    {
        if (records?["winged_boots_floors"] is not JsonArray used || !used.Any(f => (int)f! == floor)) return;
        const string hint = "Winged Boots used to reach this floor.";
        var badge = new PanelContainer { Name = $"BootsDestination{side}", TooltipText = hint,
            Position = new(35, side == 0 ? 0 : 30), MouseFilter = Control.MouseFilterEnum.Pass };
        badge.AddThemeStyleboxOverride("panel", ItemStyle(side == 0 ? Gold : Blue));
        var icon = RoomIcon(ModelDb.Relic<WingedBoots>().Icon, hint, 17);
        icon.MouseFilter = Control.MouseFilterEnum.Ignore;
        badge.AddChild(icon);
        hover.AddChild(badge);
    }

    internal static void UnvisitedStart(HBoxContainer row, SavedRun run, int side, NinePatchRect? background = null)
    {
        var box = Column(2);
        box.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        row.AddChild(box);
        if (Floors(run.History) != 0) return;
        FloorCheckpoints(box, run.Json["seedline_comparison"], 1, Owner(run), background, unvisited: true);
        if (box.GetChildCount() > 0)
            box.GetChild<Label>(0).AddThemeColorOverride("font_color", side == 0 ? Gold : Blue);
    }

    private static void FloorTiming(VBoxContainer body, SavedRun run, int floor)
    {
        if (run.Json["seedline_comparison"]?["floor_times"] is not JsonArray times) return;
        static long? Entry(JsonNode? time) => (long?)(time is JsonArray pair ? pair[0] : time);
        var current = times.ElementAtOrDefault(floor - 1);
        if (Entry(current) is not { } start) return;
        long? end = floor < times.Count ? Entry(times[floor]) : floor == Floors(run.History) ? (long)run.History.RunTime : null;
        var row = Row(10);
        void Span(string name, long from, long? to)
        {
            if (to is not { } t || t < from) return;
            long seconds = t - from;
            row.AddChild(Text($"{name} {seconds / 60}:{seconds % 60:00}", 17, Muted));
        }
        if (current is JsonArray victory)
        {
            Span("Through victory", start, (long)victory[1]!);
            Span("After victory", (long)victory[1]!, end);
        }
        else Span("Floor time", start, end);
        if (row.GetChildCount() > 0) body.AddChild(row); else row.Free();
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

    private static void FloorCheckpoints(VBoxContainer body, JsonNode? records, int floor, Player owner, NinePatchRect? background, bool unvisited = false)
    {
        var rows = Checkpoints(records, floor).ToArray();
        if (rows.Length == 0) return;
        if (unvisited) body.AddChild(Text($"Last checkpoint · Floor {floor} (not visited)", 17, Muted));
        var grid = new GridContainer { Columns = 3 };
        grid.AddThemeConstantOverride("h_separation", 12);
        body.AddChild(grid);
        foreach (var (kind, slots, reloads) in rows)
        {
            grid.AddChild(Text(Words(kind), 17, Muted));
            grid.AddChild(slots is { Count: > 0 } ? PotionBelt(slots, owner, background) :
                Text(slots == null ? "" : "No slots", 16, Muted));
            grid.AddChild(Text(reloads == 0 ? "" : $"↻ {reloads}", 17, Gold));
        }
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
        if (cause is JsonArray move)
        {
            var monster = ModelId.Deserialize((string)move[0]!);
            var key = (string)move[1]!;
            if (key.EndsWith("_MOVE", StringComparison.Ordinal)) key = key[..^5];
            return $"{ModelName(monster.ToString())} · {LocString.GetIfExists("monsters", $"{monster.Entry}.moves.{key}.title")?.GetFormattedText() ?? Words(key)}";
        }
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

    private static void TurnLosses(VBoxContainer body, JsonObject fight)
    {
        var turns = fight["turns"]!.AsArray();
        if (turns.Count == 0) { body.AddChild(Text("No turns started", 17, Muted)); return; }
        var toggle = Button("▸  HP loss by turn", "TurnLossToggle");
        toggle.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
        toggle.AddThemeFontSizeOverride("font_size", 17);
        toggle.CustomMinimumSize = default;
        body.AddChild(toggle);
        var grid = new GridContainer { Columns = 3, Visible = false };
        grid.AddThemeConstantOverride("h_separation", 12);
        body.AddChild(grid);
        foreach (var title in new[] { "Turn", "Player turn", "Enemy turn" }) grid.AddChild(Text(title, 16, Muted));
        for (int i = 0; i < turns.Count; i++)
        {
            grid.AddChild(Text((i + 1).ToString(), 17, Muted));
            var sides = turns[i]!.AsArray();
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
                    foreach (var loss in losses)
                    {
                        var line = Text($"{Cause(loss![0])}  −{(long)loss[1]!}", 15, Muted);
                        line.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                        line.CustomMinimumSize = new(190, 0);
                        cell.AddChild(line);
                    }
                }
            }
        }
        toggle.Pressed += () => { grid.Visible = !grid.Visible; toggle.Text = (grid.Visible ? "▾" : "▸") + "  HP loss by turn"; };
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
