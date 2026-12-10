using System.Text.Json;
using System.Text.Json.Nodes;
using MegaCrit.Sts2.Core.Entities.Ascension;

namespace Seedline;

// The map has already established that these are corresponding, visited nodes.
internal sealed class LiveRoomMatch
{
    private sealed record Room(JsonArray Encounters, JsonObject Decisions, JsonObject Belt, JsonArray Menus, JsonArray Offers);
    private readonly int act;
    private readonly int ascension;
    private readonly int firstFloor;
    private readonly JsonNode? previousPoint;
    private readonly JsonArray points;
    private readonly JsonObject? data;
    private ILookup<int, JsonObject>? roomOffers;
    private ILookup<int, JsonObject>? roomMenus;
    private ILookup<int, JsonObject>? roomFights;
    private Dictionary<int, (JsonArray First, JsonArray Last)>? entryBelts;

    internal LiveRoomMatch(int act, int ascension, int firstFloor, JsonNode? previousPoint, JsonArray points, JsonObject? data)
    {
        this.act = act;
        this.ascension = ascension;
        this.firstFloor = firstFloor;
        this.previousPoint = previousPoint;
        this.points = points;
        this.data = data;
    }

    internal static LiveRoomMatch FromHistory(JsonObject run, JsonObject? data, int act)
    {
        var acts = run["map_point_history"] as JsonArray;
        if (acts == null || act < 0 || act >= acts.Count || acts[act] is not JsonArray actPoints)
            return new(act, 0, 1, null, [], data);
        var firstFloor = 1;
        JsonNode? previous = null;
        for (var i = 0; i < act; i++)
        {
            if (acts[i] is not JsonArray prior) return new(act, 0, 1, null, [], data);
            firstFloor += prior.Count;
            if (prior.Count > 0) previous = prior[^1];
        }
        var ascension = run["ascension"] is JsonValue value && value.TryGetValue<int>(out var level) ? level : 0;
        return new(act, ascension, firstFloor, previous, actPoints, data);
    }

    internal bool Matches(int index, LiveRoomMatch other, int otherIndex)
    {
        // Saved comparison history is optional JSON, not a validated live checkpoint.
        try
        {
            var a = Read(index);
            return a != null && other.Read(otherIndex) is { } b && MatchesRecordedRooms(a, b);
        }
        catch (Exception error) when (error is JsonException or InvalidDataException or InvalidOperationException or
            ArgumentException or NullReferenceException or FormatException or OverflowException)
        { return false; }
    }

    private static bool MatchesRecordedRooms(Room a, Room b)
    {
        if (a.Offers.Count != b.Offers.Count ||
            !JsonNode.DeepEquals(a.Encounters, b.Encounters) || !JsonNode.DeepEquals(a.Belt, b.Belt) ||
            !JsonNode.DeepEquals(a.Menus, b.Menus)) return false;
        for (var i = 0; i < a.Offers.Count; i++)
        {
            var x = a.Offers[i]!["items"]!.AsArray();
            var y = b.Offers[i]!["items"]!.AsArray();
            if (x.Count == y.Count + 1) DropUnchosenCandy(x, a.Offers[i]!, a.Decisions);
            if (y.Count == x.Count + 1) DropUnchosenCandy(y, b.Offers[i]!, b.Decisions);
        }
        if (!JsonNode.DeepEquals(a.Offers, b.Offers)) return false;
        if (JsonNode.DeepEquals(a.Decisions, b.Decisions)) return true;
        // Native history flattens skipped cards across rewards. The offers already establish their order and grouping.
        if (a.Decisions["card_choices"] is not JsonArray left || b.Decisions["card_choices"] is not JsonArray right ||
            !a.Encounters.Any(e => (string?)e![0] is "monster" or "boss" or "elite")) return false;
        SortSkipped(left);
        SortSkipped(right);
        return JsonNode.DeepEquals(a.Decisions, b.Decisions);
    }

    private static void SortSkipped(JsonArray cards)
    {
        var skipped = cards.Where(c => (bool?)c?["was_picked"] == false).ToArray();
        foreach (var card in skipped) cards.Remove(card);
        foreach (var card in skipped.OrderBy(c => c!.ToJsonString(), StringComparer.Ordinal)) cards.Add(card);
    }

    // Index only the selected act, once per refresh rather than once per marked node.
    private ILookup<int, JsonObject> ByRoom(JsonArray? rows) => (rows ?? []).OfType<JsonObject>()
        .Where(r => r["at"] is JsonArray { Count: 3 } at && (int?)at[0] == act)
        .ToLookup(r => (int)r["at"]![1]!);

    private Room? Read(int index)
    {
        if (!RunComparisonData.KnownSchema(data) || (bool?)data!["complete"] != true ||
            data["offers"] is not JsonArray offers || data["potion_belts"] is not JsonArray belts) return null;
        if (index < 0 || index >= points.Count || points[index] is not JsonObject point) return null;
        if (point["player_stats"] is not JsonArray { Count: 1 } players || players[0] is not JsonObject stats ||
            point["rooms"] is not JsonArray { Count: > 0 } rooms) return null;
        var floor = firstFloor + index;
        entryBelts ??= EntryBelts(belts);
        if (!entryBelts.TryGetValue(floor, out var entry) || !entryBelts.TryGetValue(floor + 1, out var exit)) return null;

        var local = (roomOffers ??= ByRoom(offers))[index];
        var menus = new JsonArray();
        foreach (var menu in (roomMenus ??= ByRoom(data["event_menus"] as JsonArray))[index])
        {
            var copy = menu.DeepClone();
            copy["at"] = (int)menu["at"]![2]!;
            menus.Add(copy);
        }
        var encounters = new JsonArray();
        var hasCombat = false;
        for (var n = 0; n < rooms.Count; n++)
        {
            var room = rooms[n]!;
            var type = (string?)room["room_type"];
            var encounter = new JsonArray(type, (string?)room["model_id"]);
            bool InSubroom(JsonNode row) => (int?)row["at"]![2] == n;
            switch (type)
            {
                case "boss" or "elite" or "monster":
                    hasCombat = true;
                    var fight = (roomFights ??= ByRoom(data["combat_hp_loss"] as JsonArray))[index].FirstOrDefault(InSubroom);
                    if (room["model_id"] == null || room["monster_ids"] is not JsonArray monsters ||
                        (int?)fight?["initial_count"] is not int count || count <= 0 || count > monsters.Count ||
                        fight!["potion_uses"] is not JsonArray uses) return null;
                    encounter.Add(new JsonArray(monsters.Take(count).Select(m => m!.DeepClone()).ToArray()));
                    encounter.Add(uses.DeepClone());
                    break;
                case "event":
                    if (room["model_id"] == null || !menus.Any(m => (int?)m!["at"] == n) &&
                        !local.Any(o => InSubroom(o) && (string?)o["source"] == (string?)room["model_id"])) return null;
                    break;
                case "shop":
                    if (!local.Any(o => InSubroom(o) && IsShopStock(o))) return null;
                    break;
                case "rest_site":
                    if (stats["rest_site_choices"] is not JsonArray { Count: > 0 }) return null;
                    break;
                case "treasure":
                    if (!local.Any(InSubroom)) return null;
                    break;
                default: return null;
            }
            encounters.Add(encounter);
        }
        if (hasCombat && !CombatFloorChoicesRecorded(stats, local)) return null;

        var previous = index > 0 ? points[index - 1] : previousPoint;
        var decisions = RoomDecisions(stats, previous?["player_stats"]?[0], rooms[0], ascension);
        if (decisions == null) return null;
        var observations = LocalOffers(offers, local);
        if (observations == null) return null;
        if (local.Any(IsShopStock))
        {
            foreach (var key in new[] { "card_choices", "relic_choices", "potion_choices" })
                if (decisions[key] is JsonArray choices)
                {
                    foreach (var item in choices.Where(c => (bool?)c?["was_picked"] == false).ToArray()) choices.Remove(item);
                    if (choices.Count == 0) decisions.Remove(key);
                }
        }
        NormalizeModels(decisions);
        return new(encounters, decisions, BeltChange(entry.Last, exit.First), menus, observations);
    }

    private static bool CombatFloorChoicesRecorded(JsonObject stats, IEnumerable<JsonObject> local)
    {
        // Vanilla pools choices across subrooms. Each recorded item can explain at most one choice.
        var evidence = new List<(string Type, string Id, bool Picked)>();
        foreach (var offer in local)
        {
            var kind = (string?)offer["kind"];
            if (kind is not ("reward" or "grant" or "fake_merchant")) continue;
            var items = offer["items"]!.AsArray();
            for (var i = 0; i < items.Count; i++)
            {
                var item = items[i]!;
                var type = (string?)item["type"];
                if (type is not ("card" or "relic" or "potion") || item["value"]?["id"] is not JsonValue id) continue;
                var taken = RunComparisonOffer.ForItem(offer, i).Taken;
                // Direct relic/potion grants write native choices only on acquisition. Card grants aren't card offers.
                if (kind == "grant" && (!taken || type == "card")) continue;
                evidence.Add((type, (string)id!, taken));
            }
        }
        foreach (var type in new[] { "card", "potion", "relic" })
            foreach (var choice in stats[type + "_choices"] as JsonArray ?? [])
            {
                var id = (string?)(type == "card" ? choice?["card"]?["id"] : choice?["choice"]);
                if (id == null || (bool?)choice?["was_picked"] is not bool picked || !evidence.Remove((type, id, picked))) return false;
            }
        return true;
    }

    private static JsonObject? RoomDecisions(JsonObject stats, JsonNode? previous, JsonNode? room, int ascension)
    {
        foreach (var key in new[] { "current_hp", "max_hp", "current_gold" })
            if (stats[key] == null || previous != null && previous[key] == null) return null;
        int N(string key) => (int?)stats[key] ?? 0;
        int deltaHp, deltaMax, deltaGold;
        if (previous != null)
        {
            deltaHp = N("current_hp") - (int)previous["current_hp"]!;
            deltaGold = N("current_gold") - (int)previous["current_gold"]!;
            deltaMax = N("max_hp") - (int)previous["max_hp"]!;
        }
        else
        {
            deltaMax = N("max_hp_gained") - N("max_hp_lost");
            deltaHp = N("hp_healed") - N("damage_taken");
            deltaGold = N("gold_gained") - N("gold_spent") - N("gold_stolen") - N("gold_lost");
            if ((string?)room?["model_id"] == "EVENT.NEOW")
            {
                int startingMax = N("max_hp") - deltaMax;
                deltaHp = N("current_hp") - (ascension >= (int)AscensionLevel.WearyTraveler ? startingMax * 8 / 10 : startingMax);
            }
        }
        var decisions = new JsonObject { ["changes"] = new JsonArray(deltaHp, deltaMax, deltaGold) };
        foreach (var (key, value) in stats)
            if (key is not ("player_id" or "current_hp" or "current_gold" or "max_hp" or "hp_healed" or "damage_taken" or
                "gold_gained" or "gold_spent" or "gold_lost" or "gold_stolen" or "stolen_loot" or "max_hp_gained" or
                "max_hp_lost" or "is_affected_by_fur_coat")) decisions[key] = value?.DeepClone();
        return decisions;
    }

    private static Dictionary<int, (JsonArray First, JsonArray Last)> EntryBelts(JsonArray belts)
    {
        var entries = new Dictionary<int, (JsonArray First, JsonArray Last)>();
        JsonArray? slots = null;
        foreach (var row in belts.OfType<JsonArray>())
        {
            if (row.Count == 3) slots = row[2] as JsonArray;
            if ((string?)row[1] != "entry" || slots == null) continue;
            // The prior room ends at first entry. The next room starts at its latest recorded entry.
            var floor = (int)row[0]!;
            entries[floor] = (entries.TryGetValue(floor, out var previous) ? previous.First : slots, slots);
        }
        return entries;
    }

    private static JsonObject BeltChange(JsonArray entry, JsonArray exit)
    {
        var changes = new JsonObject { ["slots"] = exit.Count - entry.Count };
        if (ReferenceEquals(entry, exit)) return changes;
        foreach (var id in entry.Concat(exit).OfType<JsonValue>().Select(v => (string)v!).Distinct())
        {
            var delta = exit.Count(s => (string?)s == id) - entry.Count(s => (string?)s == id);
            if (delta != 0) changes[id] = delta;
        }
        return changes;
    }

    private static bool IsShopStock(JsonObject offer) => (string?)offer["kind"] == "shop" &&
        (string?)offer["source"] == "MerchantInventory.Setup";

    private static bool IsShopService(JsonObject offer) => IsShopStock(offer) || (string?)offer["kind"] == "shop_removal" ||
        (string?)offer["source"] == "MerchantEntry.RestockAfterPurchase";

    private static JsonObject? ShopReceipt(JsonObject shop, JsonObject[] shelves)
    {
        if (shelves.Count(IsShopStock) != 1 || shelves.Any(s => (string?)s["state"] != "closed") ||
            JsonNode.Parse((string)shop["address"]!) is not JsonArray { Count: 2 } address ||
            (string?)address[0] != "shop" || (int?)address[1] is not >= 0) return null;
        var items = new JsonArray();
        var actions = new JsonArray();
        var purchases = from shelf in shelves
                        from action in shelf["actions"]!.AsArray()
                        where (string?)action!["result"] == "bought"
                        orderby (int)action!["order"]!
                        select (shelf, action);
        foreach (var (shelf, action) in purchases)
        {
            if ((int?)action!["paid"] is not >= 0 || action["items"] is not JsonArray { Count: 1 } selected) return null;
            var item = shelf["items"]![(int)selected[0]!]!.DeepClone().AsObject();
            if (item["value"] == null) return null;
            item.Remove("slot");
            item.Remove("initial_price");
            actions.Add(new JsonObject { ["order"] = (int)action["order"]!, ["paid"] = (int)action["paid"]! });
            items.Add(item);
        }
        return new JsonObject { ["kind"] = "shop", ["address"] = address, ["items"] = items, ["actions"] = actions };
    }

    private static JsonArray? LocalOffers(JsonArray all, IEnumerable<JsonObject> local)
    {
        var result = new JsonArray();
        var byIndex = new Dictionary<int, int>();
        var actions = new List<JsonNode>();
        foreach (var offer in local)
        {
            var originalIndex = all.IndexOf(offer);
            ComparisonState.ValidateOffer(offer, originalIndex);
            if ((string?)offer["state"] == "unresolved") return null;
            var shelves = IsShopService(offer) ? local.Where(o => JsonNode.DeepEquals(o["at"], offer["at"]) && IsShopService(o)).ToArray() : [];
            var shop = IsShopStock(offer);
            if (!shop && IsShopService(offer) && shelves.Any(IsShopStock)) continue;
            var copy = shop ? ShopReceipt(offer, shelves) : (JsonObject)offer.DeepClone();
            if (copy == null) return null;
            if (!shop) copy.Remove("address");
            copy["at"] = (int)offer["at"]![2]!;
            var items = copy["items"]!.AsArray();
            if (copy["parent"] is JsonObject parent)
            {
                if (!byIndex.TryGetValue((int)parent["offer"]!, out var relative)) return null;
                parent["offer"] = relative;
            }
            byIndex[originalIndex] = result.Count;
            foreach (var item in items.OfType<JsonObject>())
            {
                // Older combat rewards identify the appended Candy Power by its generation address.
                var entry = (string?)item["entry"];
                if ((string?)offer["source"] == "CardReward.OnSelect" && items.Count > 1 && (string?)offer["address"] is { } reward &&
                    reward.StartsWith("[\"card triple\",", StringComparison.Ordinal) &&
                    (entry?.StartsWith("[\"card identity\",\"Power\",", StringComparison.Ordinal) == true ||
                     entry?.StartsWith("[\"card identity\",\"Rug Power\",", StringComparison.Ordinal) == true))
                    item["lasting_candy"] = true;
                item.Remove("entry");
                item.Remove("original_entry");
            }
            NormalizeModels(copy);
            actions.AddRange(copy["actions"]!.AsArray().Select(a => a!));
            result.Add(copy);
        }
        int order = 0;
        foreach (var action in actions.OrderBy(a => (int)a["order"]!)) action["order"] = order++;
        return result;
    }

    private static void DropUnchosenCandy(JsonArray items, JsonNode offer, JsonObject stats)
    {
        if ((string?)offer["kind"] != "reward" || items.LastOrDefault() is not JsonObject bonus ||
            (bool?)bonus["lasting_candy"] != true || offer["actions"]!.AsArray().Any(a =>
                a!["items"]!.AsArray().Any(i => (int?)i == items.Count - 1))) return;
        if (stats["card_choices"] is JsonArray choices && choices.LastOrDefault(c =>
            (bool?)c?["was_picked"] == false && JsonNode.DeepEquals(c["card"], bonus["value"])) is { } unpicked)
            choices.Remove(unpicked);
        items.RemoveAt(items.Count - 1);
    }

    private static void NormalizeModels(JsonNode? node)
    {
        if (node is JsonArray array) foreach (var child in array) NormalizeModels(child);
        if (node is not JsonObject obj) return;
        if (obj["id"] is JsonValue id && ((string?)id)?.StartsWith("CARD.", StringComparison.Ordinal) == true)
            RunComparisonInventory.RemoveCardProvenance(obj);
        else if (obj.ContainsKey("id"))
        {
            obj.Remove("floor_added_to_deck");
            obj.Remove("slot_index");
        }
        foreach (var (_, child) in obj) NormalizeModels(child);
    }
}
