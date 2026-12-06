using System.Globalization;
using System.Text.Json.Nodes;
using Godot;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Relics;

namespace Seedline;

internal sealed partial class RunComparisonScreen
{
    private static string Words(string key) => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(
        key.Split('.').Last().Replace('_', ' ').ToLowerInvariant());

    private static IEnumerable<JsonObject> AtRoom(JsonNode? records, string key, int act, int point, int room) =>
        (records?[key] as JsonArray ?? []).OfType<JsonObject>().Where(row =>
            row["at"] is JsonArray at && (int)at[0]! == act && (int)at[1]! == point && (int)at[2]! == room);

    private static Control BootsMarker(int side)
    {
        var icon = RoomIcon(ModelDb.Relic<WingedBoots>().Icon, "Winged Boots used to reach this floor.", 20);
        icon.Name = $"BootsDestination{side}";
        icon.Position = new(36, side == 0 ? 0 : 30);
        icon.Size = icon.CustomMinimumSize;
        return icon;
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

    private static void FloorCheckpoints(VBoxContainer body, JsonNode? records, int floor, bool unvisited = false)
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
            var belt = Row(3);
            grid.AddChild(belt);
            if (slots is { Count: 0 }) belt.AddChild(Text("No slots", 16, Muted));
            foreach (var id in slots ?? [])
            {
                var frame = new PanelContainer { CustomMinimumSize = new(28, 28), TooltipText = "Empty potion slot" };
                frame.AddThemeStyleboxOverride("panel", Panel(new Color(Ink, .6f), new Color("526170")));
                if (id != null)
                {
                    var potion = ModelDb.GetByIdOrNull<PotionModel>(ModelId.Deserialize(id.GetValue<string>()));
                    frame.TooltipText = potion?.Title.GetFormattedText() ?? Words(id.GetValue<string>());
                    if (potion != null) frame.AddChild(RoomIcon(potion.Image, frame.TooltipText, 24));
                    else frame.AddChild(Text("?", 16, Muted));
                }
                belt.AddChild(frame);
            }
            grid.AddChild(Text(reloads == 0 ? "" : $"↻ {reloads}", 17, Gold));
        }
    }

    private static string Cause(JsonNode? cause)
    {
        if (cause == null) return "Unknown cause";
        if (cause is JsonArray move)
        {
            var monster = ModelId.Deserialize((string)move[0]!);
            var key = (string)move[1]!;
            if (key.EndsWith("_MOVE", StringComparison.Ordinal)) key = key[..^5];
            return $"{Words(monster.Entry)} · {LocString.GetIfExists("monsters", $"{monster.Entry}.moves.{key}.title")?.GetFormattedText() ?? Words(key)}";
        }
        return Words(cause.GetValue<string>());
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
        foreach (var title in new[] { "Turn", "Player", "Enemy" }) grid.AddChild(Text(title, 16, Muted));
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
                        cell.AddChild(Text($"{Cause(loss![0])}  −{(long)loss[1]!}", 15, Muted));
                }
            }
        }
        toggle.Pressed += () => { grid.Visible = !grid.Visible; toggle.Text = (grid.Visible ? "▾" : "▸") + "  HP loss by turn"; };
    }

    private static void RecordedMenus(VBoxContainer body, JsonObject menu)
    {
        var options = menu["options"]!.AsArray();
        var list = Column(2);
        body.AddChild(list);
        string Option(string key) => LocString.GetIfExists("events", key + ".title") is { } title &&
            !title.GetRawText().Contains('{') ? title.GetFormattedText() : Words(key);
        for (int i = 0; i < options.Count; i++)
        {
            var name = options[i] is JsonArray pair ? $"{Option((string)pair[0]!)} · {Words((string)pair[1]!)}" : Option((string)options[i]!);
            var chosen = (int?)menu["chosen"] == i;
            list.AddChild(Text((chosen ? "✓ " : "• ") + name, 18, chosen ? Gain : Muted));
        }
    }
}
