using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Godot;
using static Seedline.NoticeText;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Potions;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Potions;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Runs;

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
        var boots = SaveUtil.RelicOrDeprecated(new("RELIC", "WINGED_BOOTS"));
        if (sharedEndpoints && side == 1 && edge.GetNodeOrNull<PanelContainer>("BootsUse0") is { } shared)
        {
            shared.Name = "SharedBootsUse";
            shared.AccessibilityName = Comparison("Both runs used {0} to reach this floor.", boots.Title.GetFormattedText());
            return;
        }
        var hint = Comparison("{0} used to reach this floor.", boots.Title.GetFormattedText());
        var badge = new PanelContainer { Name = $"BootsUse{side}", AccessibilityName = hint, MouseFilter = Control.MouseFilterEnum.Ignore };
        badge.AddThemeStyleboxOverride("panel", ItemStyle());
        var icon = Icon(boots.Icon, hint, 17);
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

    internal static void UnvisitedStart(HBoxContainer row, SavedRun run, int side)
    {
        var box = Column(2);
        box.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        row.AddChild(box);
        if (SavedRun.FloorCount(run.History) != 0) return;
        UnvisitedCheckpoint(box, run.Records, 1, run.Previews.Owner);
        if (box.GetChildCount() > 0)
            box.GetChild<Label>(0).AddThemeColorOverride("font_color", side == 0 ? Gold : Blue);
    }

    private static Dictionary<string, string> FloorTimes(RoomRun run, int floor, bool finalBoss) =>
        RunComparisonData.FloorTimes(run.Records, floor, run.TotalFloors, finalBoss, run.IsFinished, run.FinalRunTimeSeconds);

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

    private static void UnvisitedCheckpoint(VBoxContainer body, JsonNode? records, int floor, Player owner)
    {
        var rows = CheckpointRows(Checkpoints(records, floor), owner).ToArray();
        if (rows.Length == 0) return;
        body.AddChild(Text(Comparison("Last checkpoint · Floor {0} (not visited)", floor), 17, Muted));
        foreach (var (_, line) in rows) body.AddChild(line);
    }

    private static IEnumerable<(string Kind, Control Line)> CheckpointRows(IEnumerable<(string Kind, JsonArray? Slots, int Reloads)> snapshots,
        Player owner, Dictionary<string, string>? times = null, bool hasCombatChanges = false, bool showReloads = true)
    {
        JsonArray? previousSlots = null;
        float beltWidth = 0;
        foreach (var (kind, slots, reloads) in snapshots)
        {
            var showBelt = slots != null && (!JsonNode.DeepEquals(previousSlots, slots) || kind == "victory" && hasCombatChanges);
            var span = kind == "entry" && times?.ContainsKey("floor") == true ? "floor" : kind;
            string? duration = null;
            times?.Remove(span, out duration);
            if (!showBelt && !(showReloads && reloads > 0) && duration == null) continue;
            var line = Row(12);
            line.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            if (showBelt)
            {
                var belt = slots!.Count > 0 ? PotionBelt(slots, owner) : Text(Comparison("No slots"), 16, Muted);
                line.AddChild(belt);
                previousSlots = slots;
                beltWidth = belt.GetCombinedMinimumSize().X;
            }
            else if (slots != null) line.AddChild(new Control { CustomMinimumSize = new(beltWidth, 0) });
            if (showReloads && reloads > 0) line.AddChild(Text(ReloadLabel(reloads), 17, Muted));
            if (duration != null) line.AddChild(Duration(duration, span));
            yield return (kind, line);
        }
        if (times != null)
            foreach (var (kind, duration) in times)
            {
                var line = Row(12);
                if (kind == "floor") line.AddChild(Text(Comparison("Floor"), 17, Muted));
                line.AddChild(Duration(duration, kind));
                yield return (kind, line);
            }
    }
    private static Control Duration(string value, string kind)
    {
        var hint = kind switch { "entry" => "Combat duration", "victory" => "Time from victory to leaving the floor", _ => "Time on this floor" };
        var row = Metric("timer_icon", value, hint, Muted);
        row.GetChild<TextureRect>(0).CustomMinimumSize = new(16, 16);
        row.GetChild<Label>(1).AddThemeFontSizeOverride("font_size", 16);
        return row;
    }

    private static Control PotionBelt(JsonArray slots, Player owner)
    {
        const float scale = .5f;
        var size = new Vector2(30 + slots.Count * 62, 71);
        var frame = new Control { CustomMinimumSize = size * scale, SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin };
        var belt = new NinePatchRect
        {
            Texture = GD.Load<Texture2D>("res://images/atlases/ui_atlas.sprites/top_bar/top_bar_char_backdrop.tres"),
            PatchMarginLeft = 32,
            PatchMarginRight = 32,
            PatchMarginTop = 32,
            PatchMarginBottom = 32,
            Size = size,
            Scale = Vector2.One * scale
        };
        frame.AddChild(belt);
        for (int i = 0; i < slots.Count; i++)
        {
            var holder = NPotionHolder.Create(isUsable: false);
            holder.AddToGroup(NoComparisonHoverTip);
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

    private static void HpHistory(VBoxContainer body, MarginContainer hpCell, JsonObject[] fights, int floorHealing)
    {
        var rows = fights.SelectMany((fight, index) => TurnRows(fight).Select(row => (Fight: index + 1, row.Number, row.Values))).ToArray();
        var roomHealing = floorHealing - rows.Sum(row => row.Values.Where(v => v > 0).Sum());
        if (rows.Length == 0 && roomHealing <= 0) return;
        var overlay = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        hpCell.AddChild(overlay);
        var toggle = new ComparisonButton
        {
            Name = "HpHistoryToggle",
            Icon = DisclosureClosedIcon,
            IconAlignment = HorizontalAlignment.Center,
            AccessibilityName = Comparison("HP history")
        };
        // Keep the highlight between the hearts and inside the scroll area without shrinking the click target.
        toggle.StyleDisclosure(inset: 7);
        toggle.Size = new(40, 40);
        overlay.AddChild(toggle);
        var grid = hpCell.GetParent<GridContainer>();
        var hearts = grid.GetChildren().OfType<HBoxContainer>().SelectMany(metric => metric.GetChildren())
            .OfType<Control>().Where(icon => icon.Name == "Heart").ToArray();
        void Align()
        {
            var first = hearts[0].GetGlobalRect().GetCenter();
            var middle = hearts.Length > 1 ? (first.Y + hearts[^1].GetGlobalRect().GetCenter().Y) / 2 : hpCell.GetGlobalRect().GetCenter().Y;
            toggle.GlobalPosition = new Vector2(first.X, middle) - toggle.Size / 2;
        }
        grid.SortChildren += Align;
        foreach (var heart in hearts) heart.ItemRectChanged += Align;
        overlay.ItemRectChanged += Align;
        var strip = new ScrollContainer { Visible = false, VerticalScrollMode = ScrollContainer.ScrollMode.Disabled };
        var details = Column(3);
        strip.AddChild(details);
        body.AddChild(strip);
        toggle.Pressed += () =>
        {
            if (details.GetChildCount() == 0)
            {
                foreach (var group in rows.GroupBy(r => r.Fight))
                {
                    if (fights.Length > 1) details.AddChild(Text(Comparison("Fight {0}", group.Key), 16, Muted));
                    foreach (var row in group)
                        AddHpRow(details, Comparison("Turn {0}", row.Number), row.Values);
                }
                if (roomHealing > 0) AddHpRow(details, Comparison("Room healing"), [roomHealing]);
            }
            strip.CustomMinimumSize = new(Math.Min(520, details.GetCombinedMinimumSize().X), 0);
            strip.Visible = !strip.Visible;
            toggle.Icon = strip.Visible ? DisclosureOpenIcon : DisclosureClosedIcon;
        };
    }

    private static readonly Texture2D DisclosureClosedIcon = SvgIcon("<path fill='#939eab' stroke='none' d='M9 8L23 16L9 24Z'/>");
    private static readonly Texture2D DisclosureOpenIcon = SvgIcon("<path fill='#939eab' stroke='none' d='M8 9L24 9L16 23Z'/>");

    private static void AddHpRow(VBoxContainer details, string caption, long[] values)
    {
        var row = Row(8);
        details.AddChild(row);
        row.AddChild(Text(caption, 17, Muted));
        foreach (var value in values)
            row.AddChild(Text(value.ToString("+0;−0;0"), 17, value < 0 ? Loss : Gain));
    }

    private static IEnumerable<(int Number, long[] Values)> TurnRows(JsonObject fight)
    {
        if (fight["hp_changes"] is JsonArray changes)
        {
            for (var i = 0; i < changes.Count; i++)
            {
                var values = changes[i]!.AsArray().Select(v => (long)(int)v!).ToArray();
                if (values.Length > 0) yield return (i + 1, values);
            }
            yield break;
        }
        // Older histories grouped damage by cause; individual hit order is unknown.
        var turns = fight["turns"]!.AsArray();
        for (var i = 0; i < turns.Count; i++)
        {
            var lost = turns[i]!.AsArray().OfType<JsonArray>().SelectMany(side => side).Sum(loss => (long)loss![1]!);
            if (lost > 0) yield return (i + 1, [-lost]);
        }
    }

    private static string? ChosenTitleKey(JsonObject menu)
    {
        if ((int?)menu["chosen"] is not { } index) return null;
        if ((string?)menu["history_key"] is { } keyFromHistory) return keyFromHistory;
        var option = menu["options"]![index]!;
        var key = (string)(option is JsonArray pair ? pair[0]! : option)!;
        if (key.StartsWith("POTION.", StringComparison.Ordinal)) return DecisionComparison.FuturePotionOption + ".title";
        return (key.StartsWith("RELIC.", StringComparison.Ordinal) ? key[6..] : key) + ".title";
    }

    private static bool NavigationOption(string key) =>
        key.StartsWith("SLIPPERY_BRIDGE.", StringComparison.Ordinal) && key.Contains(".options.HOLD_ON_", StringComparison.Ordinal) ||
        key.StartsWith("ENDLESS_CONVEYOR.", StringComparison.Ordinal) && key.Contains(".options.LEAVE", StringComparison.Ordinal);

    private static bool HasFixedVariables(LocString title) =>
        title.LocEntryKey.StartsWith("GRAVE_OF_THE_FORGOTTEN.", StringComparison.Ordinal) ||
        title.LocEntryKey == DecisionComparison.RanwidOptions + "GOLD.title";

    private static string FormatEventTitle(LocString title)
    {
        // Use the game's fixed values in the viewer's language, including Ranwid's price.
        if (HasFixedVariables(title))
            ModelDb.GetByIdOrNull<EventModel>(new("EVENT", title.LocEntryKey.Split('.')[0]))?.DynamicVars.AddTo(title);
        return title.GetFormattedText();
    }

    private static string PaymentTitle(string key, JsonObject payment)
    {
        // The native history stores these names in the run's language. The menu retains their IDs.
        var title = new LocString("events", key + ".title");
        if (key == DecisionComparison.FuturePotionOption)
        {
            var potion = SaveUtil.PotionOrDeprecated(ModelId.Deserialize((string)payment["id"]!));
            if (potion.Rarity == PotionRarity.None) return "";
            title.Add("Rarity", potion.Rarity.ToLocString());
        }
        else if (key == DecisionComparison.RanwidOptions + "RELIC")
            title.Add("Relic", RelicModel.FromSerializable(payment.Deserialize(JsonSerializationUtility.GetTypeInfo<SerializableRelic>())!).Title);
        else title.Add("Potion", ModelName((string)payment["id"]!));
        return title.GetFormattedText();
    }

    private static string EventOptionTitle(string key)
    {
        if (LocString.GetIfExists("events", key + ".title") is { } title &&
            (HasFixedVariables(title) || !title.GetRawText().Contains('{'))) return FormatEventTitle(title);
        return key.Contains(".pages.", StringComparison.Ordinal) ? Comparison(Words(key)) : ModelName(key);
    }

    private enum ChoicePages { Separate, Continuous, ChosenOnly }

    private static void RecordedMenu(VBoxContainer groups, JsonObject menu, ChoicePages pages, string? chosenTitle, long? dishPosition,
        CheckpointInventory? entry)
    {
        var options = menu["options"]!.AsArray();
        var locked = menu["locked"]?.AsArray().Select(v => (int)v!).ToHashSet() ?? [];
        var selectable = Enumerable.Range(0, options.Count).Where(i =>
        {
            var key = (string)(options[i] is JsonArray pair ? pair[0]! : options[i]!)!;
            return !NavigationOption(key) && !locked.Contains(i) && !key.EndsWith("_LOCKED", StringComparison.Ordinal) && !key.EndsWith(".LOCKED", StringComparison.Ordinal);
        }).ToArray();
        if (selectable.Length < (pages == ChoicePages.Separate ? 2 : 1)) return;
        var list = Column(2);

        foreach (var i in selectable)
        {
            var chosen = (int?)menu["chosen"] == i;
            if (!chosen && (pages == ChoicePages.ChosenOnly ||
                options[i] is JsonValue key && key.GetValue<string>() == "ENDLESS_CONVEYOR.pages.INITIAL.options.OBSERVE_CHEF")) continue;
            string name;
            if (options[i] is JsonArray pair)
            {
                var optionKey = (string)pair[0]!;
                var id = (string)pair[1]!;
                name = DecisionComparison.RanwidPayment(optionKey, id, entry) is { } payment
                    ? PaymentTitle(optionKey, payment.Item) : $"{EventOptionTitle(optionKey)} · {DecisionName(id)}";
                if (optionKey.StartsWith("POTION.", StringComparison.Ordinal) &&
                    PaymentTitle(DecisionComparison.FuturePotionOption, new JsonObject { ["id"] = optionKey }) is { Length: > 0 } insert)
                    name = $"{insert} · {name}";
            }
            else name = EventOptionTitle((string)options[i]!);
            if (chosen && chosenTitle != null && options[i] is not JsonArray && !((string)options[i]!).StartsWith("RELIC.", StringComparison.Ordinal))
                name = chosenTitle;
            var row = AddChoice(list, name, menu["chosen"] == null ? null : chosen);
            if (i == 0 && dishPosition is long draw)
            {
                row.Name = "DishPosition";
                WithRoomTip(row, () => new HoverTip(TipTitle([name]), Comparison("Dish {0}", Number(draw))));
            }
            else if (options[i] is JsonArray option && (string?)option[1] is { } id && id.StartsWith("CARD.", StringComparison.Ordinal))
                WithRoomTip(row, () => new HoverTip(
                    SaveUtil.CardOrDeprecated(ModelId.Deserialize(id)).TitleLocString, name));
        }
        AddChoiceGroup(groups, list, separate: pages == ChoicePages.Separate);
    }

    private static Control AddChoice(VBoxContainer page, string name, bool? chosen)
    {
        var row = Row(4);
        var color = chosen == true ? Gain : Muted;
        row.AddChild(ChoiceMark(chosen));
        AppendItemText(row, name, 18, color);
        page.AddChild(row);
        return row;
    }

    private static Label ChoiceMark(bool? chosen)
    {
        var color = chosen == true ? Gain : Muted;
        var mark = chosen.HasValue ? OutcomeMark(chosen.Value, 18, color) : Text("•", 18, color);
        mark.CustomMinimumSize = new(18, 0);
        mark.HorizontalAlignment = HorizontalAlignment.Center;
        return mark;
    }

    private static void AddChoiceGroup(VBoxContainer groups, VBoxContainer page, bool separate = true)
    {
        if (page.GetChildCount() == 0) { page.Free(); return; }
        if (separate && groups.GetChildCount() > 0)
            groups.AddChild(new ColorRect
            {
                Name = "ChoiceDivider",
                Color = new Color(Muted, .25f),
                CustomMinimumSize = new(0, 1),
                MouseFilter = Control.MouseFilterEnum.Ignore
            });
        groups.AddChild(page);
    }
}
