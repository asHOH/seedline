using System.Text.Json;
using System.Text.Json.Nodes;
using Godot;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Runs.History;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Runs;
using static Seedline.ComparisonUi;
using static Seedline.NoticeText;
using static Seedline.RunFormat;
using static Seedline.RunSummary;

namespace Seedline;

internal sealed class RoomRun
{
    internal RunHistory? History { get; private init; }
    internal IReadOnlyList<IReadOnlyList<MapPointHistoryEntry>> MapPointHistory { get; }
    internal ulong PlayerId { get; }
    internal int Ascension { get; }
    internal JsonObject? Records { get; }
    internal bool IsFinished { get; }
    internal bool Win { get; }
    internal bool Defeated { get; }
    internal long? FinalRunTimeSeconds { get; }
    internal int TotalFloors => MapPointHistory.Sum(a => a.Count);
    internal int Floor(int act, int point) => MapPointHistory.Take(act).Sum(a => a.Count) + point + 1;
    internal bool IsFinalBoss(int floor, MapPointHistoryEntry point) =>
        Win && floor == TotalFloors && point.Rooms.Any(r => r.RoomType == RoomType.Boss);

    internal RunComparisonData.FloorTiming Timing(int floor, bool finalBoss) =>
        RunComparisonData.FloorTimes(Records, floor, TotalFloors, finalBoss, IsFinished, FinalRunTimeSeconds);

    private RoomRun(
        IReadOnlyList<IReadOnlyList<MapPointHistoryEntry>> mapPointHistory,
        ulong playerId,
        int ascension,
        JsonObject? records,
        bool isFinished,
        bool win,
        bool defeated,
        long? finalRunTimeSeconds)
    {
        MapPointHistory = mapPointHistory;
        PlayerId = playerId;
        Ascension = ascension;
        Records = RunComparisonData.KnownSchema(records) ? RunComparisonOffer.WithToothSources(records, Removed) : null;
        IEnumerable<string?> Removed(int act, int point)
        {
            var visit = mapPointHistory.ElementAtOrDefault(act)?.ElementAtOrDefault(point);
            if (visit == null) yield break;
            foreach (var card in visit.GetEntry(playerId).CardsRemoved)
                if (card.Props?.strings?.FirstOrDefault(p => p.name == CardOccurrences.SavedName).value is { } json)
                    yield return RunComparisonInventory.OccurrenceAddress(json);
        }
        IsFinished = isFinished;
        Win = win;
        Defeated = defeated;
        FinalRunTimeSeconds = finalRunTimeSeconds;
    }

    internal static RoomRun FromHistory(RunHistory history, JsonObject? records) => new(
        history.MapPointHistory,
        history.Players[0].Id,
        history.Ascension,
        records,
        isFinished: true,
        win: history.Win,
        defeated: !history.Win && !history.WasAbandoned,
        finalRunTimeSeconds: (long)history.RunTime)
    { History = history };

    internal static RoomRun FromLive(RunState run, JsonObject? records) => new(
        run.MapPointHistory,
        run.Players[0].NetId,
        run.AscensionLevel,
        records,
        isFinished: false,
        win: false,
        defeated: false,
        finalRunTimeSeconds: null);
}

internal sealed partial class RunComparisonScreen
{
    private const int RewardIconSize = 46;
    private const int CardFaceWidth = 100;
    private const int RoomContentWidth = 614;
    private static int CardColumns(int count) => count == 4 ? 4 : Math.Clamp(count, 1, 3);
    private const int PotionChangeSize = 21;
    private static readonly Color HpSeparatorGray = new("858585");
    private static readonly Color GoldRoomFill = new("574b1e");
    private static readonly Color BlueRoomFill = new("233c4d");

    internal const float RoomHeightFraction = .70f;
    private const int RoomFrameTop = 16, RoomFrameBottom = 12;

    // Keep only the vanilla map-history artwork, not its scripted content or input handling.
    private static readonly Lazy<PackedScene> RoomFrameScene = new(() =>
    {
        var native = GD.Load<PackedScene>("res://scenes/ui/map_point_history_hover_tip.tscn").Instantiate<Control>();
        var frame = new CanvasGroup { Name = "RoomFrame" };
        foreach (var name in new[] { "Shadow", "Bg" })
        {
            var patch = native.GetNode<NinePatchRect>(name);
            patch.Reparent(frame, false);
            patch.Owner = frame;
            patch.MouseFilter = Control.MouseFilterEnum.Ignore;
        }
        var scene = new PackedScene();
        scene.Pack(frame);
        native.Free();
        frame.Free();
        return scene;
    });

    private static PanelContainer RoomFrame(int side, Color fill, float opacity)
    {
        var panel = new PanelContainer { Name = $"RoomPanel{side}", SizeFlagsVertical = Control.SizeFlags.ShrinkBegin };
        panel.AddThemeStyleboxOverride("panel", new StyleBoxEmpty
        {
            ContentMarginLeft = 20,
            ContentMarginRight = 16,
            ContentMarginTop = RoomFrameTop,
            ContentMarginBottom = RoomFrameBottom
        });
        var frame = RoomFrameScene.Value.Instantiate<CanvasGroup>();
        panel.AddChild(frame);
        // Fade the artwork and its shadow together; the scrollable contents are a sibling.
        frame.SelfModulate = new Color(1, 1, 1, opacity);
        var bg = frame.GetNode<NinePatchRect>("Bg");
        var shadow = frame.GetNode<NinePatchRect>("Shadow");
        // The unmodulated texture's center is #222d32. Preserve its bevel around the run's fill.
        bg.SelfModulate = fill / new Color("222d32");
        void FitFrame() => shadow.Size = bg.Size = panel.Size + bg.RegionRect.Size - bg.Texture.GetSize();
        panel.Resized += FitFrame;
        FitFrame();
        return panel;
    }

    internal static Control RoomPanel(SavedRun run, int side, int act, int index, float maxHeight, string? sideTitle = null,
        RewardFloorLinks? rewardFloors = null) =>
        RoomPanel(run.Room, run.Previews.Owner, side, act, index, maxHeight, sideTitle, rewardFloors: rewardFloors);

    internal static Control RoomPanel(RoomRun run, Player player, int side, int act, int index, float maxHeight,
        string? sideTitle = null, Control? pinButton = null, bool persistent = false, RewardFloorLinks? rewardFloors = null)
    {
        using var cards = HistoryCards.Enter(run.History);
        var point = run.MapPointHistory[act][index];
        var stats = point.GetEntry(run.PlayerId);
        var floor = run.Floor(act, index);
        var floors = new RewardFloors(rewardFloors, side, floor);
        var records = run.Records;
        var offers = RunComparisonOffer.AtPoint(records, act, index);
        var shop = offers.Any(RunComparisonOffer.IsStock);
        var color = side == 0 ? Gold : Blue;
        var panel = RoomFrame(side, side == 0 ? GoldRoomFill : BlueRoomFill, persistent ? .96f : sideTitle == null ? .75f : .85f);
        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        // Keep both pin controls outside the scrollbar gutter.
        var fixedHeader = pinButton != null ? Column(0) : null;
        var headerGap = fixedHeader != null ? 5 : 0;
        if (fixedHeader != null)
        {
            panel.AddChild(fixedHeader);
            // Put the gap inside the scroll area so a top-row potion can bounce into it.
            scroll.AddThemeStyleboxOverride("panel", new StyleBoxEmpty { ContentMarginTop = headerGap });
        }
        var body = Column(5);
        scroll.AddChild(body);
        if (sideTitle != null) body.AddChild(Text(sideTitle, 19, color));
        var firstHeader = Row(7);
        var header = firstHeader;
        header.Name = "RoomHeader";
        (fixedHeader ?? body).AddChild(header);
        if (fixedHeader != null) fixedHeader.AddChild(scroll);
        else panel.AddChild(scroll);
        var lastFloor = run.IsFinished && floor == run.TotalFloors;
        header.AddChild(Metric("top_bar_floor", floor.ToString(), "Floor", lastFloor && run.Defeated ? Loss : Muted));
        var snapshots = Checkpoints(records, floor).ToArray();
        var combatRoom = point.Rooms.FirstOrDefault(r => r.RoomType.IsCombatRoom());
        var potionChecks = new List<JsonArray>();
        var floorReloads = snapshots.Sum(s => s.Reloads);
        for (int subroom = 0; subroom < point.Rooms.Count; subroom++)
        {
            var room = point.Rooms[subroom];
            var special = point.MapPointType is MapPointType.Ancient or MapPointType.Boss;
            var path = ImageHelper.GetRoomIconPath(point.MapPointType, room.RoomType, special ? room.ModelId : null);
            var name = RoomSource.RoomName(room);
            if (room != point.Rooms[0])
            {
                header = Row(7);
                body.AddChild(header);
            }
            if (path != null || room.ModelId != null)
            {
                var heading = Row(7);
                if (path != null) heading.AddChild(Icon(GD.Load<Texture2D>(path), name, 31));
                if (room.ModelId != null) heading.AddChild(Text(name, 22, new Color("c4cbd4")));
                header.AddChild(heading);
                if (subroom == 0 && RoomPosition(run, act, index) is { } position)
                {
                    heading.Name = "RoomPosition";
                    WithRoomTip(heading, () => new HoverTip(TipTitle([name]), position));
                }
            }
            if (room.RoomType.IsCombatRoom())
            {
                var turns = Text(Comparison("{0} turns", room.TurnsTaken), 17, Muted);
                // Align font baselines, not the bottom of the two different line boxes.
                var font = turns.GetThemeFont("font");
                float Baseline(int size) => font.GetAscent(size) - font.GetHeight(size) / 2;
                var offset = new MarginContainer();
                offset.AddThemeConstantOverride("margin_top", Mathf.RoundToInt(2 * (Baseline(22) - Baseline(17))));
                header.AddChild(offset);
                var combatStats = Row(7);
                offset.AddChild(combatStats);
                combatStats.AddChild(turns);
                // Reload locations identify the floor and checkpoint, not individual subrooms.
                if (room == combatRoom && floorReloads > 0)
                    combatStats.AddChild(Text(ReloadLabel(floorReloads), 17, Muted));
                potionChecks.AddRange(PotionChecks(records, act, index, subroom));
                if (room.MonsterIds.Count > 0)
                {
                    var monsters = Row(3);
                    body.AddChild(monsters);
                    var count = (int?)AtRoom(records, "combat_hp_loss", act, index, subroom).FirstOrDefault()?["initial_count"]
                        ?? LegacyInitialCount(room.ModelId?.Entry, room.MonsterIds.Count);
                    PopulatePortraits(monsters, room.MonsterIds.Take(count).Select(SaveUtil.MonsterOrDeprecated).ToArray());
                }
            }
        }
        if (pinButton != null)
        {
            firstHeader.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore });
            firstHeader.AddChild(pinButton);
        }
        var previous = run.MapPointHistory.SelectMany(a => a).Take(floor - 1).LastOrDefault()?.GetEntry(run.PlayerId);
        var finalBoss = run.IsFinalBoss(floor, point);
        var entry = snapshots.FirstOrDefault(c => c.Kind == "entry").Slots;
        var victory = snapshots.LastOrDefault(c => c.Kind == "victory").Slots;
        var fights = Enumerable.Range(0, point.Rooms.Count).SelectMany(i => AtRoom(records, "combat_hp_loss", act, index, i)).ToArray();
        var combatUses = fights.SelectMany(f => (f["potion_uses"] as JsonArray ?? []).Select(v => (string)v!)).ToList();
        if (entry != null && victory != null && !fights.Any(f => f["potion_uses"] != null))
        {
            // Legacy native history totals the whole floor. Fold only uses backed by a loss between belts.
            foreach (var id in stats.PotionUsed.Select(id => id.ToString()).Distinct())
                combatUses.AddRange(Enumerable.Repeat(id, Math.Max(0, entry.Count(v => (string?)v == id) - victory.Count(v => (string?)v == id))));
        }
        var combatGrants = offers.SelectMany(o => o["items"]!.AsArray().Where((item, i) =>
            (bool?)item?["in_combat"] == true && (string?)item["type"] == "potion" && RunComparisonOffer.ForItem(o, i).Taken)
            .Select(item => item!)).ToArray();
        var potionChanges = entry != null && victory != null && (combatUses.Count > 0 || combatGrants.Length > 0)
            ? new HBoxContainer { Name = "PotionChanges", SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin } : null;
        var checkpoints = CheckpointRows(snapshots, player, run.Timing(floor, finalBoss).Details(), potionChanges != null, showReloads: combatRoom == null)
            .ToLookup(row => row.Kind is "entry" or "floor", row => row.Line);
        var hpCell = RoomVitals(body, stats, previous, run.Ascension, point, checkpoints, potionChanges, offers);
        if (hpCell != null && fights.Length > 0) HpHistory(body, hpCell, fights, stats.HpHealed);
        if (lastFloor) UnvisitedCheckpoint(body, records, floor + 1, player);
        var eventOffers = offers.Where(o => (string?)o["kind"] is "ancient" or "trade" ||
            (string?)o["kind"] == "shop" && o["items"]!.AsArray().Any(i => (string?)i?["type"] == "option")).ToArray();
        var menus = Enumerable.Range(0, point.Rooms.Count).SelectMany(room => AtRoom(records, "event_menus", act, index, room)).ToList();
        // This trade goes through PotionCmd.Discard, but the potion paid for the card offer.
        var tradedPotions = menus.Where(m => point.Rooms[(int)m["at"]![2]!].ModelId?.Entry == "THE_FUTURE_OF_POTIONS" &&
                m["chosen"] != null && m["options"]![(int)m["chosen"]!] is JsonArray)
            .Select(m => (string)m["options"]![(int)m["chosen"]!]![0]!).ToList();
        var steps = RoomSequenceStep.AtFloor(records, floor);
        var paymentEntry = point.FirstRoomOfType(RoomType.Event)?.ModelId?.Entry == "RANWID_THE_ELDER"
            ? CheckpointInventories.Entries(records).GetValueOrDefault(floor) : null;
        EventChoices(body, point, stats, eventOffers, player, menus, steps, paymentEntry, floors);
        foreach (var rest in stats.RestSiteChoices)
        {
            // Show the native button face without attaching its live rest-site action.
            var title = new LocString("rest_site_ui", $"OPTION_{rest}.name").GetFormattedText();
            var path = ImageHelper.GetImagePath($"ui/rest_site/option_{rest.ToLowerInvariant()}.png");
            if (ResourceLoader.Exists(path))
            {
                var face = Icon(GD.Load<Texture2D>(path), title, 56);
                face.Name = "CampfireChoice";
                face.CustomMinimumSize = face.Texture.GetSize() * (56f / face.Texture.GetHeight());
                face.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
                body.AddChild(face);
            }
            else body.AddChild(Text(title, 18, Muted));
        }
        if (shop) Shop(body, offers, player);
        if (combatRoom?.MonsterIds.Any(id => id.Entry == "THIEVING_HOPPER") == true &&
            RunComparisonOffer.HopperEscaped(offers, stats.StolenLoot > 0, victory != null || floor < run.TotalFloors,
                (bool?)records?["complete"] == true))
            body.AddChild(Text(Comparison(RunComparisonOffer.HopperEscape), 18, Muted));
        var rewards = new GridContainer { Name = "RoomRewards", Columns = 8 };
        body.AddChild(rewards);
        RoomRewards(rewards, offers, stats, player, potionChecks, steps, floors);
        for (var i = 0; i < offers.Length;)
        {
            var start = i;
            var offer = offers[i++];
            if (eventOffers.Contains(offer) || RunComparisonOffer.IsStock(offer) || IsItemReward(offer)) continue;
            if (DirectCardSource(offer) is { } source)
                while (i < offers.Length && DirectCardSource(offers[i]) == source) i++;
            if (i - start > 1)
            {
                // Share layout only. Each card keeps its own recorded outcome and hover tip.
                var grid = new GridContainer { Columns = CardColumns(i - start) };
                body.AddChild(grid);
                for (var slot = start; slot < i; slot++) DrawOffer(grid, offers[slot], player, floors);
            }
            else DrawOffer(body, offer, player, floors);
        }
        // The Architect has no map node. Native history attributes its potion use to the final boss floor.
        RoomActions(body, point, offers, player, tradedPotions, potionChanges, combatUses, combatGrants, finalBoss, new(run, floor), steps, paymentEntry, floors);

        void Fit() => scroll.CustomMinimumSize = new(Math.Max(shop ? 510 : 300, Math.Min(body.GetCombinedMinimumSize().X, RoomContentWidth) + 16),
            Math.Min(body.GetCombinedMinimumSize().Y + headerGap, maxHeight - (fixedHeader != null ? firstHeader.GetCombinedMinimumSize().Y : 0)));
        body.MinimumSizeChanged += Fit;
        Fit();
        return panel;
    }

    private static string? RoomPosition(RoomRun run, int act, int index)
    {
        var points = run.MapPointHistory[act];
        var point = points[index];
        var prior = points.Take(index);
        var lines = new List<string>();
        // Golden Compass forces the whole act. Lantern Key forces just War Historian Repy.
        static bool IsRepy(MapPointHistoryEntry p) => p.Rooms[0].ModelId?.Entry == "WAR_HISTORIAN_REPY";
        static bool Rolled(MapPointHistoryEntry p) => p.MapPointType == MapPointType.Unknown && p.Rooms.Count > 0 && !IsRepy(p);
        static bool OrdinaryEvent(MapPointHistoryEntry p) => p.MapPointType != MapPointType.Ancient &&
            p.Rooms.FirstOrDefault()?.RoomType == RoomType.Event && !IsRepy(p);
        if (Rolled(point) && !points[0].GetEntry(run.PlayerId).RelicChoices.Any(c => c.wasPicked && c.choice.Entry == "GOLDEN_COMPASS"))
            lines.Add(Comparison("? roll {0}", Number(prior.Count(Rolled))));

        if (OrdinaryEvent(point))
            lines.Add(Comparison("Ordinary event {0}", Number(prior.Count(OrdinaryEvent))));

        // Only the first room consumes an ordinary encounter. Event battles are subrooms.
        var type = point.Rooms[0].RoomType;
        if (type is RoomType.Monster or RoomType.Elite)
        {
            var count = prior.Count(p => p.Rooms.FirstOrDefault()?.RoomType == type);
            lines.Add(Comparison(type == RoomType.Monster ? "Normal fight {0}" : "Elite {0}", Number(count)));
        }
        return lines.Count == 0 ? null : Comparison("Act {0} · {1}", act + 1, string.Join("\n", lines));
    }

    // Native history appends summons after the opening roster. These vanilla encounters
    // spawn reinforcements; their starting counts are fixed even when move order varies.
    private static int LegacyInitialCount(string? encounter, int recorded) => encounter switch
    {
        "PHROG_PARASITE_ELITE" or "AXEBOTS_NORMAL" or "THE_OBSCURA_NORMAL" or "FABRICATOR_NORMAL"
            or "FOGMOG_NORMAL" or "LIVING_FOG_NORMAL" or "OVICOPTER_NORMAL" or "GREMLIN_MERC_NORMAL" => 1,
        "TWO_TAILED_RATS_NORMAL" => 3,
        _ => recorded
    };

    private static readonly Vector2 PortraitSize = new(97.5f, 80);
    private sealed record Portrait(ImageTexture Texture, float Zoom);
    private static readonly Dictionary<(ModelId, bool), Task<Portrait>> portraits = [];

    private static async void PopulatePortraits(HBoxContainer row, MonsterModel[] monsters)
    {
        if (monsters.Length == 0) return;
        var cells = new List<TextureRect>();
        foreach (var monster in monsters)
        {
            var cell = new TextureRect
            {
                Name = "MonsterPortrait",
                CustomMinimumSize = PortraitSize,
                SizeFlagsVertical = Control.SizeFlags.ShrinkEnd,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                AccessibilityName = monster.Title.GetFormattedText()
            };
            row.AddChild(cell);
            cells.Add(cell);
        }
        if (!row.IsInsideTree()) await row.ToSignal(row, Node.SignalName.Ready);
        var tree = row.GetTree();
        var stills = await Task.WhenAll(monsters.Select(monster => GetPortrait(monster, tree)));
        if (!GodotObject.IsInstanceValid(row)) return;
        var roomZoom = stills.OfType<Portrait>().Select(p => p.Zoom).DefaultIfEmpty(1f).Min();
        for (int i = 0; i < stills.Length; i++)
        {
            if (stills[i] is not { } still) continue;
            cells[i].CustomMinimumSize = PortraitSize * (roomZoom / still.Zoom);
            cells[i].Texture = still.Texture;
        }
    }

    private static async Task<Portrait?> GetPortrait(MonsterModel monster, SceneTree tree)
    {
        var key = (monster.Id, SaveManager.Instance.PrefsSave.PhobiaMode);
        if (!portraits.TryGetValue(key, out var capture)) portraits[key] = capture = CapturePortrait(monster, tree);
        try { return await capture; }
        catch (Exception error)
        {
            if (portraits.GetValueOrDefault(key) == capture)
            {
                portraits.Remove(key);
                MegaCrit.Sts2.Core.Logging.Log.Warn($"Seedline: could not capture {monster.Id}: {error.Message}");
            }
            return null;
        }
    }

    private static async Task<Portrait> CapturePortrait(MonsterModel monster, SceneTree tree)
    {
        var view = new SubViewport
        {
            Size = new(156, 128),
            TransparentBg = true,
            World2D = new World2D(),
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always
        };
        try
        {
            var art = monster.CreateVisuals();
            view.AddChild(art);
            tree.Root.AddChild(view);
            art.SetUpSkin(monster);
            art.UpdatePhobiaMode(monster);
            var bounds = art.Bounds.GetRect();
            var scale = Math.Min(148 / bounds.Size.X, 120 / bounds.Size.Y);
            var zoom = scale / art.Scale.X;
            art.Scale = Vector2.One * scale;
            art.Position = (Vector2)view.Size / 2 - bounds.GetCenter() * scale;
            // Spine builds its first mesh on an idle frame after entering the tree.
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            await tree.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var image = view.GetTexture().GetImage();
            return new Portrait(ImageTexture.CreateFromImage(image), zoom);
        }
        finally { view.QueueFree(); }
    }

    private static readonly Lazy<(AtlasTexture Full, AtlasTexture Fill)> HeartTextures = new(() =>
    {
        var sprite = GD.Load<AtlasTexture>("res://images/atlases/ui_atlas.sprites/top_bar/top_bar_heart.tres");
        // The 93×77 sprite includes a drop shadow. Only the 86×69 red face measures HP.
        var full = new AtlasTexture { Atlas = sprite.Atlas, Region = sprite.Region };
        var fill = new AtlasTexture { Atlas = sprite.Atlas, Region = sprite.Region.GrowIndividual(0, -1, -7, -7) };
        return (full, fill);
    });

    private static readonly Lazy<Bitmap> HeartMask = new(() =>
    {
        // Godot cannot crop a compressed atlas directly. Read it once for the hover mask.
        var heart = HeartTextures.Value.Full;
        using var atlas = heart.Atlas.GetImage();
        if (atlas.IsCompressed()) atlas.Decompress();
        using var image = atlas.GetRegion((Rect2I)heart.Region);
        var mask = new Bitmap();
        mask.CreateFromImageAlpha(image);
        return mask;
    });

    private static double HeartFillHeight(int hp, int maxHp)
    {
        if (hp <= 0 || maxHp <= 0) return 0;
        if (hp >= maxHp) return 1;
        // Cumulative red pixels from the tip up, excluding the shadow. Keep the atlas readback
        // out of the fill calculation so opening a room never has to decompress the full UI atlas.
        ReadOnlySpan<ushort> area =
        [
            0, 3, 9, 17, 27, 39, 54, 72, 92, 115, 141, 171, 204, 240, 279, 322, 368, 416, 467, 522,
            580, 641, 705, 772, 842, 913, 985, 1059, 1135, 1211, 1289, 1367, 1447, 1528, 1609, 1690,
            1773, 1856, 1940, 2024, 2108, 2192, 2277, 2362, 2446, 2530, 2614, 2699, 2783, 2866, 2949,
            3032, 3115, 3197, 3278, 3358, 3437, 3513, 3587, 3657, 3722, 3784, 3841, 3893, 3941, 3983,
            4020, 4047, 4056, 4062
        ];
        var target = (double)hp / maxHp * area[^1];
        int row = 0;
        while (area[row + 1] < target) row++;
        var fraction = (target - area[row]) / (area[row + 1] - area[row]);
        return (row + fraction) / (area.Length - 1);
    }

    private static Control RoomHeart(int hp, int maxHp)
    {
        var (full, fill) = HeartTextures.Value;
        var slot = new Control
        {
            Name = "Heart",
            CustomMinimumSize = new(28, 28),
            MouseFilter = Control.MouseFilterEnum.Pass
        };
        // Room max HP, p5–p95, weighting each of 190,686 standard solo v0.111.0 runs equally.
        // Area is proportional to max HP in this range. Taper beyond it so even the
        // largest face and shadow fit before the digits.
        float areaHp = maxHp switch
        {
            < 62 => 62 - (62f - maxHp) / (1 + (62f - maxHp) / 40),
            > 89 => 89 + (maxHp - 89f) / (1 + (maxHp - 89f) / 26),
            _ => maxHp
        };
        var width = 28 * MathF.Sqrt(areaHp / 89);
        var scale = width / fill.GetWidth();
        var heart = new TextureProgressBar
        {
            AccessibilityName = Comparison("HP"),
            Size = fill.GetSize() * scale,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            NinePatchStretch = true,
            TextureProgress = fill,
            FillMode = (int)TextureProgressBar.FillModeEnum.BottomToTop,
            MaxValue = 1,
            Step = 0,
            Value = HeartFillHeight(hp, maxHp)
        };
        slot.AddChild(heart);
        heart.SetAnchorsPreset(Control.LayoutPreset.Center);
        heart.Position = (slot.Size - heart.Size) / 2;
        heart.AddChild(new TextureRect
        {
            Texture = full,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            Size = full.GetSize() * scale,
            Position = (full.Region.Position - fill.Region.Position) * scale,
            ShowBehindParent = true,
            SelfModulate = new Color(.48f, .68f, .8f),
            MouseFilter = Control.MouseFilterEnum.Ignore
        });
        return slot;
    }

    internal static HBoxContainer RoomHp(int hp, int maxHp, bool showCurrent = true, bool showMax = true,
        List<Control[]>? columns = null)
    {
        static Label Number(int? value)
        {
            var label = Text(value?.ToString() ?? "", 23, Muted);
            label.HorizontalAlignment = HorizontalAlignment.Right;
            return label;
        }
        var metric = Row(5);
        // Exit labels omit unchanged values, but the heart needs both.
        metric.AddChild(RoomHeart(hp, maxHp));
        var digits = Row(0);
        metric.AddChild(digits);
        Control[] parts = [Number(showCurrent ? hp : null), Text(showCurrent && showMax ? "/" : "", 14, HpSeparatorGray),
            Number(showMax ? maxHp : null)];
        foreach (var part in parts) digits.AddChild(part);
        columns?.Add(parts);
        return metric;
    }

    private static MarginContainer? RoomVitals(VBoxContainer body, PlayerMapPointHistoryEntry stats,
        PlayerMapPointHistoryEntry? previous, int ascension, MapPointHistoryEntry point, ILookup<bool, Control> checkpoints, HBoxContainer? potionChanges, JsonObject[] offers)
    {
        var maxHp = previous?.MaxHp ?? stats.MaxHp - stats.MaxHpGained + stats.MaxHpLost;
        var healed = stats.HpHealed;
        var hp = previous?.CurrentHp ?? stats.CurrentHp + stats.DamageTaken - healed;
        if (previous == null && point.Rooms.FirstOrDefault()?.ModelId?.Entry == "NEOW")
        {
            hp = RunComparisonData.StartingHp(maxHp, ascension);
            healed -= hp;
        }
        var lostGold = stats.GoldSpent + stats.GoldLost + stats.GoldStolen;
        var gold = previous?.CurrentGold ?? stats.CurrentGold + lostGold - stats.GoldGained;
        var grid = new GridContainer { Name = "RoomVitals", Columns = checkpoints.Count == 0 ? 2 : 3 };
        grid.AddThemeConstantOverride("h_separation", 20);
        grid.AddThemeConstantOverride("v_separation", 0);
        body.AddChild(grid);
        void AddTotal(bool show, string icon, string value, string hint, Color color)
        {
            if (!show) { grid.AddChild(new Control()); return; }
            var metric = Metric("top_bar_" + icon, value, hint, color);
            var number = metric.GetChild<Label>(1);
            number.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            number.HorizontalAlignment = HorizontalAlignment.Right;
            // Ectoplasm can leave a collected reward without a positive gain row.
            if (stats.GoldGained == 0 && grid.GetChildCount() == 1)
                BindGoldTip(metric, offers.Where(IsCollectedGold));
            grid.AddChild(metric);
        }
        var hpRows = new List<Control[]>();
        void AlignHpColumns()
        {
            if (hpRows.Count < 2) return;
            // Only entry and exit share digit widths. Center the signed groups, not their last digit.
            var totals = hpRows.Where(parts => parts[0] is Label).ToArray();
            for (int i = 0; i < 3; i++)
            {
                var width = totals.Max(parts => parts[i].GetCombinedMinimumSize().X);
                foreach (var parts in totals) parts[i].CustomMinimumSize = new(width, 0);
            }
            void CenterOn(int anchor, int insertBefore)
            {
                float Center(Control[] parts) => parts[anchor].GetParent().GetChildren().OfType<Control>()
                    .TakeWhile(c => c != parts[anchor]).Sum(c => c.GetCombinedMinimumSize().X) + parts[anchor].GetCombinedMinimumSize().X / 2;
                var center = hpRows.Max(Center);
                foreach (var parts in hpRows)
                {
                    var offset = Mathf.RoundToInt(center - Center(parts));
                    if (offset == 0) continue;
                    var row = parts[0].GetParent<HBoxContainer>();
                    var spacer = new Control { CustomMinimumSize = new(offset, 0) };
                    row.AddChild(spacer);
                    row.MoveChild(spacer, parts[insertBefore].GetIndex());
                }
            }
            bool hasHpChanges = stats.DamageTaken != 0 || healed != 0;
            if (hasHpChanges) CenterOn(0, 0);
            if (stats.MaxHpLost != 0 || stats.MaxHpGained != 0) CenterOn(2, hasHpChanges ? 1 : 0);
        }
        grid.Ready += AlignHpColumns;
        void Totals(int? current, int? max, int coins, bool showGold = true)
        {
            grid.AddChild(current.HasValue || max.HasValue
                ? RoomHp(current ?? stats.CurrentHp, max ?? stats.MaxHp, current.HasValue, max.HasValue, hpRows)
                : new Control());
            AddTotal(showGold, "gold", coins.ToString(), "Gold", Gold);
        }

        // The third column shares each total row's height; the signed changes have no belt.
        void AddCheckpoints(bool atEntry)
        {
            if (grid.Columns == 2) return;
            var lines = checkpoints[atEntry].ToArray();
            grid.AddChild(lines.FirstOrDefault() ?? new Control());
            foreach (var line in lines.Skip(1))
            {
                grid.AddChild(new Control());
                grid.AddChild(new Control());
                grid.AddChild(line);
            }
        }
        bool hpChanged = stats.DamageTaken != 0 || healed != 0 || stats.MaxHpLost != 0 || stats.MaxHpGained != 0 ||
            (hp, maxHp) != (stats.CurrentHp, stats.MaxHp);
        bool goldChanged = lostGold != 0 || stats.GoldGained != 0 || gold != stats.CurrentGold;
        if (point.Rooms.Any(r => r.RoomType.IsCombatRoom()) || hpChanged || goldChanged || potionChanges != null)
        {
            Totals(hp, maxHp, gold);
            AddCheckpoints(atEntry: true);
            HBoxContainer ChangesBelow(HBoxContainer metric)
            {
                var inset = new MarginContainer();
                inset.AddThemeConstantOverride("margin_left", (int)metric.GetChild<Control>(0).CustomMinimumSize.X + metric.GetThemeConstant("separation"));
                grid.AddChild(inset);
                var changes = Row(5);
                changes.Alignment = BoxContainer.AlignmentMode.Center;
                inset.AddChild(changes);
                return changes;
            }
            var hpLine = ChangesBelow(grid.GetChild<HBoxContainer>(0));
            hpLine.AddThemeConstantOverride("separation", 0);
            hpLine.Alignment = BoxContainer.AlignmentMode.Begin;
            var hpChanges = Row(5);
            var maxChanges = Row(5);
            hpChanges.Alignment = maxChanges.Alignment = BoxContainer.AlignmentMode.Center;
            var goldChanges = ChangesBelow(grid.GetChild<HBoxContainer>(1));
            void Change(HBoxContainer row, int amount, string reason)
            {
                if (amount == 0) return;
                var sign = amount < 0 ? "−" : "+";
                var color = amount < 0 ? Loss : Gain;
                var digits = Math.Abs(amount).ToString();
                Control change;
                if (row == goldChanges)
                {
                    var pair = Row(0);
                    pair.AddChild(Text(sign, 17, color));
                    pair.AddChild(Text(digits, 17, Gold));
                    if (amount > 0) BindGoldTip(pair, offers.Where(IsCollectedGold));
                    change = pair;
                }
                else change = Text(sign + digits, 17, color);
                change.MouseFilter = Control.MouseFilterEnum.Pass;
                change.AccessibilityName = Comparison(reason);
                row.AddChild(change);
            }
            Change(hpChanges, -stats.DamageTaken, "Damage");
            Change(hpChanges, healed, "Healing");
            Change(maxChanges, -stats.MaxHpLost, "Max HP lost");
            Change(maxChanges, stats.MaxHpGained, "Max HP gained");
            var slash = Text(maxChanges.GetChildCount() == 0 ? "" : "/", 11, HpSeparatorGray);
            slash.HorizontalAlignment = HorizontalAlignment.Center;
            hpLine.AddChild(hpChanges);
            hpLine.AddChild(slash);
            hpLine.AddChild(maxChanges);
            hpRows.Add([hpChanges, slash, maxChanges]);
            Change(goldChanges, -stats.GoldSpent, "Spent");
            Change(goldChanges, -stats.GoldLost, "Lost");
            Change(goldChanges, -stats.GoldStolen, "Stolen");
            Change(goldChanges, stats.GoldGained, "Gained");
            if (grid.Columns == 3) grid.AddChild((Control?)potionChanges ?? new Control());
            Totals(hp != stats.CurrentHp ? stats.CurrentHp : null, maxHp != stats.MaxHp ? stats.MaxHp : null,
                stats.CurrentGold, goldChanged || !hpChanged);
            AddCheckpoints(atEntry: false);
            return hpLine.GetParent<MarginContainer>();
        }
        Totals(stats.CurrentHp, stats.MaxHp, stats.CurrentGold);
        AddCheckpoints(atEntry: checkpoints.Contains(true));
        if (checkpoints.Contains(true) && checkpoints.Contains(false))
        {
            grid.AddChild(new Control());
            grid.AddChild(new Control());
            AddCheckpoints(atEntry: false);
        }
        return null;
    }
    private static bool IsItemReward(JsonObject offer) => (string?)offer["kind"] is "reward" or "grant" &&
        offer["items"]!.AsArray().All(i => (string?)i?["type"] is "relic" or "potion");

    private static void RoomRewards(GridContainer row, JsonObject[] offers, PlayerMapPointHistoryEntry stats, Player player,
        List<JsonArray> potionChecks, RoomSequenceStep[] steps, RewardFloors floors)
    {
        foreach (var type in new[] { "relic", "potion" })
        {
            if (type == "potion")
                foreach (var miss in potionChecks.Where(check => !(bool)check[2]!))
                    row.AddChild(MissedPotion(miss));
            var represented = new List<(string Id, bool Taken)>();
            foreach (var offer in offers)
            {
                var items = offer["items"]!.AsArray();
                for (int i = 0; i < items.Count; i++)
                {
                    var item = items[i]!;
                    var value = (string?)item["type"] == type ? item["value"] :
                        type == "relic" && (string?)item["type"] == "option" ? item["value"]?["relic"] : null;
                    if (value?["id"] == null) continue;
                    represented.Add(((string)value["id"]!, RunComparisonOffer.ForItem(offer, i).Taken));
                    if (!IsItemReward(offer) || (bool?)item["in_combat"] == true) continue;
                    var drop = type == "potion"
                        ? potionChecks.FirstOrDefault(c => RunComparisonOffer.PotionDropReward(offers, c) == offer) : null;
                    var detail = drop == null ? null : PotionCheckDetail(drop);
                    if (type == "potion" && EffectDetail(RoomSequenceStep.UnclaimedPotion(steps, offers, offer)) is { } effect)
                        detail = detail == null ? effect : detail + "\n" + effect;
                    row.AddChild(OfferItem(offer, i, player, out _, potionDetail: detail, floors: floors));
                }
            }
            foreach (var choice in type == "relic" ? stats.RelicChoices : stats.PotionChoices)
            {
                if (represented.Remove((choice.choice.ToString(), choice.wasPicked))) continue;
                var texture = type == "relic" ? SaveUtil.RelicOrDeprecated(choice.choice).Icon : SaveUtil.PotionOrDeprecated(choice.choice).Image;
                var title = type == "relic" ? SaveUtil.RelicOrDeprecated(choice.choice).Title : SaveUtil.PotionOrDeprecated(choice.choice).Title;
                var outcome = choice.wasPicked ? "success" : "skipped";
                var frame = Marked(Icon(texture, title.GetFormattedText(), RewardIconSize), outcome, $"{title.GetFormattedText()} · {Comparison(outcome)}", reward: true);
                if (type == "relic" && choice.wasPicked) frame.SetMeta(RoomDetailsBox.InventoryRelic, choice.choice.ToString());
                row.AddChild(frame);
            }
        }
        row.Visible = row.GetChildCount() != 0;
    }

    private static void RoomActions(VBoxContainer body, MapPointHistoryEntry point, JsonObject[] offers, Player player, List<string> tradedPotions, HBoxContainer? potionChanges, List<string> combatUses, JsonNode[] combatGrants, bool finalBoss, HistoryCards.Floor cards, RoomSequenceStep[] steps, CheckpointInventory? paymentEntry, RewardFloors floors)
    {
        var stats = point.GetEntry(cards.Run.PlayerId);
        // Offers own the candidate list. Native history also has acquisitions and changes that were never offers.
        var taken = offers.SelectMany(o => o["items"]!.AsArray().Where((item, i) =>
            (string?)item?["type"] == "card" && RunComparisonOffer.ForItem(o, i).Taken).Select(item => (string?)item!["value"]!["id"])).ToList();
        foreach (var card in stats.CardsGained)
            if (!taken.Remove(card.Id?.ToString())) body.AddChild(CardReward(cards.Read(card), player, "success", Comparison("Added to deck")));
        // Do not manufacture offer groups for choices known only from native history.
        var representedSkips = offers.SelectMany(o => o["items"]!.AsArray().Where((item, i) =>
            (string?)item?["type"] == "card" && !RunComparisonOffer.ForItem(o, i).Taken).Select(item => item!["value"]!)).ToList();
        var skipped = new GridContainer();
        foreach (var choice in stats.CardChoices.Where(c => !c.wasPicked))
        {
            var match = representedSkips.FindIndex(c => (string?)c["id"] == choice.Card.Id?.ToString() &&
                ((int?)c["current_upgrade_level"] ?? 0) == choice.Card.CurrentUpgradeLevel);
            if (match >= 0) representedSkips.RemoveAt(match);
            else skipped.AddChild(CardReward(cards.Read(choice.Card), player, "skipped", Comparison("Skipped")));
        }
        if (skipped.GetChildCount() > 0)
        {
            skipped.Columns = CardColumns(skipped.GetChildCount());
            body.AddChild(skipped);
        }
        else skipped.Free();
        var actions = new HFlowContainer();
        body.AddChild(actions);
        void AddAction(Control marker, Control item, Container? destination = null)
        {
            var change = Row(4);
            marker.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            item.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            change.AddChild(marker);
            change.AddChild(item);
            (destination ?? actions).AddChild(change);
        }

        var uses = RoomSequenceStep.PotionActions(steps, stats.PotionUsed.Select(id => id.Entry), "use");
        for (int i = 0; i < stats.PotionUsed.Count; i++)
        {
            var id = stats.PotionUsed[i];
            var inFight = combatUses.Remove(id.ToString());
            if (finalBoss && !inFight) continue;
            var potion = SaveUtil.PotionOrDeprecated(id);
            var folded = inFight && potionChanges != null;
            var icon = Icon(potion.Image, potion.Title.GetFormattedText(), folded ? PotionChangeSize : RewardIconSize);
            BindEffectTip(icon, icon.AccessibilityName, uses[i]);
            AddAction(Text("−", 20, Loss), icon, folded ? potionChanges : actions);
        }
        foreach (var item in combatGrants)
        {
            var potion = SaveUtil.PotionOrDeprecated(ModelId.Deserialize((string)item["value"]!["id"]!));
            var icon = Icon(potion.Image, potion.Title.GetFormattedText(), potionChanges == null ? RewardIconSize : PotionChangeSize);
            BindItemTip(icon, item, icon.AccessibilityName, taken: true, floors: floors);
            AddAction(Text("+", 20, Gain), icon, potionChanges);
        }
        var discards = RoomSequenceStep.PotionActions(steps, stats.PotionDiscarded.Select(id => id.Entry), "discard-or-trade");
        for (int i = 0; i < stats.PotionDiscarded.Count; i++)
        {
            var id = stats.PotionDiscarded[i];
            var potion = SaveUtil.PotionOrDeprecated(id);
            var icon = Icon(potion.Image, potion.Title.GetFormattedText(), RewardIconSize);
            var traded = tradedPotions.Remove(id.ToString());
            Control owner = traded ? icon : Trashed(icon, potion.Title.GetFormattedText());
            BindEffectTip(owner, icon.AccessibilityName, discards[i]);
            if (traded) AddAction(Text(Comparison("Traded"), 17, Muted), owner);
            else actions.AddChild(owner);
        }
        var exchanged = offers.Where(IsRelicTrade).SelectMany(o => o["items"]!.AsArray()
            .Where((_, i) => RunComparisonOffer.ForItem(o, i).Taken).Select(item => (string?)item?["original"]?["id"])).ToList();
        foreach (var id in stats.RelicsRemoved)
        {
            if (exchanged.Remove(id.ToString())) continue;
            var relic = paymentEntry?.UniqueActiveRelic(id.ToString()) is { } saved
                ? RelicModel.FromSerializable(saved.Deserialize(JsonSerializationUtility.GetTypeInfo<SerializableRelic>())!)
                : SaveUtil.RelicOrDeprecated(id);
            var icon = RelicIcon(relic, RewardIconSize);
            var frame = Trashed(icon, icon.AccessibilityName);
            frame.SetMeta(RoomDetailsBox.InventoryRelic, id.ToString());
            actions.AddChild(frame);
        }
        void CardAction(CardModel card, Control title, string detail) =>
            actions.AddChild(WithRoomTip(title, () => new HoverTip(card.TitleLocString, detail)));
        void LevelChange(CardModel card, bool upgrade)
        {
            var color = upgrade ? Gain : Loss;
            var mark = UpgradeMark(upgrade, color);
            var row = Row(4);
            row.AddChild(mark);
            row.AddChild(Text(card.Title, 20, color));
            CardAction(card, row, mark.AccessibilityName);
        }
        var gainedDaggers = stats.CardsGained.Count(c => c.Id?.Entry == "DINGY_DAGGER");
        var upgrades = stats.UpgradedCards.Select(c => c.ToString());
        foreach (var card in stats.UpgradedCards.Select((id, index) =>
            cards.Changed(id, upgrade: true, downgrades: stats.DowngradedCards.Count(other => other == id),
                step: new(point.Rooms.FirstOrDefault()?.ModelId?.ToString(), upgrades, index, gainedDaggers))))
            LevelChange(card, upgrade: true);
        foreach (var card in stats.DowngradedCards.Select(id => cards.Changed(id, upgrade: false)))
            LevelChange(card, upgrade: false);
        foreach (var card in stats.CardsRemoved)
            if (!offers.Any(o => (string?)o["kind"] == "shop_removal" && o["actions"]!.AsArray().Count > 0 && (string?)o["items"]![0]!["value"]?["id"] == card.Id?.ToString()))
                actions.AddChild(RemovedCard(cards.Read(card), player));
        if (stats.CardsTransformed.Count > 0)
        {
            const int gap = 20;
            var changes = new GridContainer { Columns = CardColumns(stats.CardsTransformed.Count) };
            changes.AddThemeConstantOverride("h_separation", gap);
            actions.AddChild(changes);
            var maxWidth = (RoomContentWidth - gap * (changes.Columns - 1)) / changes.Columns;
            foreach (var change in stats.CardsTransformed)
            {
                var before = cards.Read(change.OriginalCard).Title;
                var after = cards.Read(change.FinalCard);
                var label = Text($"{before} → {after.Title}", 20, Muted);
                if (label.GetCombinedMinimumSize().X > maxWidth)
                {
                    label.CustomMinimumSize = new(maxWidth, 0);
                    label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                }
                changes.AddChild(WithRoomTip(label, () => new HoverTip(after.TitleLocString,
                    TransformationDetail(before, RewardCorrespondence.ReadCardAddress(CardOccurrences.Find(after)?.Address))), acquired: true));
            }
        }
        foreach (var change in stats.CardsEnchanted)
        {
            var card = cards.Read(change.Card);
            var enchantment = SaveUtil.EnchantmentOrDeprecated(change.Enchantment).Title.GetFormattedText();
            var changeRow = Row(5);
            AppendItemText(changeRow, $"{card.Title} · {enchantment}", 20, Blue);
            CardAction(card, changeRow, Comparison("Enchanted with {0}", enchantment));
        }
        foreach (var quest in stats.CompletedQuests.Select(SaveUtil.CardOrDeprecated))
            AddAction(OutcomeMark(true, 20, Gain), WithRoomTip(Text(quest.Title, 20, Gain),
                () => new HoverTip(quest.TitleLocString, Comparison("Quest completed"))));
        if (stats.IsAffectedByFurCoat && GameModels.StaticProperty<LocString>("Relics.FurCoat", "HistoryEntry") is { } coat)
            actions.AddChild(Text(coat.GetFormattedText(), 20, Muted));
        actions.Visible = actions.GetChildCount() > 0;
    }

    private static void EventChoices(VBoxContainer body, MapPointHistoryEntry point, PlayerMapPointHistoryEntry stats, JsonObject[] offers,
        Player player, List<JsonObject> menus, RoomSequenceStep[] steps, CheckpointInventory? paymentEntry, RewardFloors floors)
    {
        var eventKey = point.FirstRoomOfType(RoomType.Event)?.ModelId?.Entry;
        var pages = eventKey switch
        {
            "COLOSSAL_FLOWER" => ChoicePages.ChosenOnly,
            "SLIPPERY_BRIDGE" or "ENDLESS_CONVEYOR" => ChoicePages.Continuous,
            _ => ChoicePages.Separate
        };
        var groups = Column(3);
        body.AddChild(groups);
        var dishes = eventKey == "ENDLESS_CONVEYOR" ? RoomSequenceStep.DishPositions(steps, menus) : null;
        void ShowMenu(JsonObject menu, string? title = null) =>
            RecordedMenu(groups, menu, pages, title, dishes != null && dishes.TryGetValue(menu, out var position) ? position : null, paymentEntry);

        if (point.MapPointType == MapPointType.Ancient)
        {
            var represented = offers.Where(o => (string?)o["kind"] == "ancient").SelectMany(o => o["items"]!.AsArray())
                .Select(i => ((string?)i?["value"]?["option_id"])?.Split('.').Last()).ToList();
            var ancient = Column(2);
            foreach (var choice in stats.AncientChoices)
                if (!represented.Remove(choice.TextKey))
                    AddChoice(ancient, choice.Title.GetFormattedText(), choice.WasChosen);
            AddChoiceGroup(groups, ancient);
        }
        else if (point.FirstRoomOfType(RoomType.Event)?.ModelId is { } eventId)
            foreach (var choice in stats.EventChoices)
            {
                var optionTitle = new LocString(choice.Title.LocTable, choice.Title.LocEntryKey);
                SaveUtil.EventOrDeprecated(eventId).DynamicVars.AddTo(optionTitle);
                if (choice.Variables != null)
                    foreach (var (key, value) in choice.Variables) optionTitle.AddObj(key, value);
                var title = optionTitle.Exists() ? FormatEventTitle(optionTitle) : Words(choice.Title.LocEntryKey.Replace(".title", "", StringComparison.Ordinal));
                var match = menus.FindIndex(menu => ChosenTitleKey(menu) == choice.Title.LocEntryKey);
                if (match >= 0)
                {
                    foreach (var prior in menus.Take(match)) ShowMenu(prior);
                    ShowMenu(menus[match], title);
                    menus.RemoveRange(0, match + 1);
                    continue;
                }
                if (NavigationOption(choice.Title.LocEntryKey) ||
                    eventKey == "RELIC_TRADER" && offers.Any(IsRelicTrade) && choice.Title.LocEntryKey.StartsWith("RELIC_TRADER.pages.INITIAL.options.", StringComparison.Ordinal)) continue;
                var page = Column(2);
                var prefix = eventId.Entry + ".pages.INITIAL.options.";
                var keys = FixedInitialOptions(eventId.Entry);
                if (keys.Any(key => prefix + key + ".title" == choice.Title.LocEntryKey))
                {
                    foreach (var key in keys)
                    {
                        var option = new LocString("events", prefix + key + ".title");
                        SaveUtil.EventOrDeprecated(eventId).DynamicVars.AddTo(option);
                        var chosen = option.LocEntryKey == choice.Title.LocEntryKey;
                        AddChoice(page, chosen ? title : option.GetFormattedText(), chosen);
                    }
                }
                else AddChoice(page, title, true);
                AddChoiceGroup(groups, page, separate: pages == ChoicePages.Separate);
            }
        foreach (var menu in menus) ShowMenu(menu);
        groups.Visible = groups.GetChildCount() > 0;
        foreach (var offer in offers)
        {
            if (IsRelicTrade(offer)) DrawRelicTrade(body, offer, floors);
            else DrawOffer(body, offer, player, floors);
        }
    }

    private static bool IsRelicTrade(JsonObject offer) => (string?)offer["kind"] == "trade" && (string?)offer["source"] == "EVENT.RELIC_TRADER";

    private static void DrawRelicTrade(VBoxContainer body, JsonObject offer, RewardFloors floors)
    {
        static TextureRect TradeIcon(JsonNode saved)
        {
            var relic = RelicModel.FromSerializable(saved.Deserialize(JsonSerializationUtility.GetTypeInfo<SerializableRelic>())!);
            return RelicIcon(relic, RewardIconSize);
        }
        var items = offer["items"]!.AsArray();
        for (int i = 0; i < items.Count; i++)
        {
            var item = items[i]!;
            var outcome = RunComparisonOffer.ForItem(offer, i);
            var row = Row(6);
            row.Name = $"RelicExchange{i}";
            row.AddChild(ChoiceMark(outcome.State == "unresolved" ? null : outcome.Taken));
            var original = TradeIcon(item["original"]!);
            var payment = outcome.Taken ? Trashed(original, original.AccessibilityName) : Marked(original, "offered", original.AccessibilityName);
            row.AddChild(payment);
            row.AddChild(Text("→", 20, Muted));
            var reward = TradeIcon(item["value"]!);
            var replacement = Marked(reward, outcome.State, reward.AccessibilityName);
            if (outcome.Taken)
            {
                payment.SetMeta(RoomDetailsBox.InventoryRelic, (string)item["original"]!["id"]!);
                replacement.SetMeta(RoomDetailsBox.InventoryRelic, (string)item["value"]!["id"]!);
            }
            BindItemTip(replacement, item, reward.AccessibilityName, outcome.Taken, floors: floors);
            row.AddChild(replacement);
            body.AddChild(row);
        }
    }

    // Histories without a recorded menu can reconstruct only fixed initial pages.
    // These keys follow GenerateInitialOptions, not the localization table's key order.
    private static string[] FixedInitialOptions(string id) => id switch
    {
        "TABLET_OF_TRUTH" => ["DECIPHER_1", "SMASH"],
        "AROMA_OF_CHAOS" => ["LET_GO", "MAINTAIN_CONTROL"],
        "BRAIN_LEECH" => ["SHARE_KNOWLEDGE", "RIP"],
        "BUGSLAYER" => ["EXTERMINATION", "SQUASH"],
        "CRYSTAL_SPHERE" => ["UNCOVER_FUTURE", "PAYMENT_PLAN"],
        "DOLL_ROOM" => ["RANDOM", "TAKE_SOME_TIME", "EXAMINE"],
        "FIELD_OF_MAN_SIZED_HOLES" => ["RESIST", "ENTER_YOUR_HOLE"],
        "REFLECTIONS" => ["TOUCH_A_MIRROR", "SHATTER"],
        "SHRINE_OF_THE_WARLORD" => ["TAKE_WEAPON", "TAKE_SHIELD", "TAKE_WINGS"],
        _ => []
    };

    private static Control Marked(Control content, string outcome, string hint, bool reward = false)
    {
        var frame = new PanelContainer { AccessibilityName = hint, SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin };
        frame.SetMeta("outcome", outcome);
        frame.MouseFilter = Control.MouseFilterEnum.Pass;
        var stroke = outcome switch
        {
            _ when RunComparisonOffer.Acquired(outcome) => Gain,
            "skipped" when reward => Loss,
            "trashed" => new Color("626d7a"),
            "failed" => Loss,
            _ => Colors.Transparent
        };
        var style = ItemStyle(stroke);
        style.SetBorderWidthAll(3);
        style.ContentMarginTop = style.ContentMarginBottom = 4;
        style.ContentMarginLeft = style.ContentMarginRight = 4;
        frame.AddThemeStyleboxOverride("panel", style);
        frame.AddChild(content);
        if (reward && outcome == "skipped")
            CornerMark(content, OutcomeMark(false, 24, Muted), "SkippedReward");
        return frame;
    }

    private static Control CardReward(CardModel card, Player player, string state, string hint)
    {
        return WithRoomTip(RewardFrame(card, player, state, hint), () =>
            new HoverTip(TipTitle([card.Title]), SourceLine(null) + "\n" + Comparison(state)), RunComparisonOffer.Acquired(state));
    }

    private static Control RewardFrame(CardModel card, Player player, string state, string hint)
    {
        var face = MiniCard(card, player);
        if (state == "skipped")
            CornerMark(face, OutcomeMark(false, 24, Muted), "SkippedReward");
        if (state is "skipped" or "rerolled")
            face = InsetCard(face);
        return Marked(face, state, hint);
    }

    private static Control RemovedCard(CardModel model, Player player)
    {
        var face = MiniCard(model, player);
        return WithRoomTip(InsetCard(Trashed(face, model.Title), 10), () =>
            new HoverTip(model.TitleLocString, Comparison("Removed from deck")));
    }

    private static Control InsetCard(Control face, float rotationDegrees = 0)
    {
        var slot = new Control { CustomMinimumSize = face.GetCombinedMinimumSize(), MouseFilter = Control.MouseFilterEnum.Ignore };
        slot.AddChild(face);
        face.Size = slot.CustomMinimumSize;
        face.PivotOffset = face.Size / 2;
        face.Scale = new(.9f, .9f);
        face.RotationDegrees = rotationDegrees;
        return slot;
    }

    private static Control Trashed(Control visual, string title)
    {
        var trash = TrashIcon("Discard / remove");
        CornerMark(visual, trash, "TrashMark");
        // Align the icon's right and bottom edges with the item's inner corner.
        trash.OffsetLeft = -18;
        trash.OffsetRight = 0;
        trash.OffsetTop = -18;
        trash.OffsetBottom = 0;
        return Marked(visual, "trashed", $"{title} · {Comparison("removed")}");
    }

    private static void CornerMark(Control content, Control mark, string name)
    {
        mark.Name = name;
        mark.MouseFilter = Control.MouseFilterEnum.Ignore;
        if (mark is Label label)
        {
            label.AddThemeConstantOverride("outline_size", 4);
            label.AddThemeColorOverride("font_outline_color", Ink);
        }
        content.AddChild(mark);
        mark.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomRight, Control.LayoutPresetMode.Minsize);
    }

    private static Control MiniCard(CardModel model, Player? player = null)
    {
        if (player != null) model.Owner = player;
        var face = GD.Load<PackedScene>("res://scenes/cards/card.tscn").Instantiate<NCard>();
        face.Model = model;
        foreach (var path in new[] { "%TitleLabel", "%EnergyLabel", "%StarLabel" })
        {
            var label = face.GetNode<MegaLabel>(path);
            // Give the larger glyphs vertical room without widening the title ribbon or cost badges.
            label.OffsetTop -= 4;
            label.OffsetBottom += 4;
            label.MaxFontSize = Mathf.RoundToInt(label.MaxFontSize * 1.4f);
            // MegaLabel selects its localized font in _Ready.
            label.Ready += () =>
            {
                var font = label.GetThemeFont("font");
                var heavier = font is FontVariation variation
                    ? (FontVariation)variation.Duplicate() : new FontVariation { BaseFont = font };
                heavier.VariationEmbolden += .25f;
                label.AddThemeFontOverride("font", heavier);
                label.AddThemeConstantOverride("outline_size", label.GetThemeConstant("outline_size") + 6);
            };
        }
        var scale = CardFaceWidth / NCard.defaultSize.X;
        var size = NCard.defaultSize * scale;
        var holder = new Control { CustomMinimumSize = size, MouseFilter = Control.MouseFilterEnum.Ignore };
        face.Scale = Vector2.One * scale;
        face.Position = size / 2;
        face.MouseBehaviorRecursive = Control.MouseBehaviorRecursiveEnum.Disabled;
        face.Ready += () => face.UpdateVisuals(PileType.None, CardPreviewMode.Normal);
        holder.AddChild(face);
        return holder;
    }

    private sealed record ShopTips(JsonObject? Initial, long? Visit, List<TipName> Potions);

    private static Control OfferItem(JsonObject offer, int index, Player player, out OfferCard? card,
        ShopTips? shop = null, string? potionDetail = null, RewardFloors floors = default)
    {
        card = null;
        var item = offer["items"]![index]!;
        var value = item["value"];
        var type = (string)item["type"]!;
        var outcome = RunComparisonOffer.ForItem(offer, index);
        if (type == "gold")
        {
            var status = outcome.State == "skipped" ? "Unclaimed" : outcome.Caption;
            var caption = $"{value} {Comparison("Gold")} · {Comparison(status)}";
            var gold = Marked(Text(caption, 18, Muted), outcome.State, caption);
            BindGoldTip(gold, [offer]);
            return gold;
        }
        Control visual;
        string title;
        ModelId? relicId = null;
        if (type == "card" || type == "removal" && value != null)
        {
            var model = HistoryCards.Read(value!);
            title = model.Title;
            if (type == "card")
            {
                card = new(item, model, outcome.State, new(title, outcome.Taken));
                if (shop == null) return RewardFrame(model, player, outcome.State, $"{title} · {Comparison(outcome.Caption)}");
                visual = MiniCard(model, player);
            }
            else visual = RemovedCard(model, player);
        }
        else if (type == "relic" || type == "option" && value?["relic"] != null)
        {
            var relic = RelicModel.FromSerializable((type == "option" ? value!["relic"] : value).Deserialize(JsonSerializationUtility.GetTypeInfo<SerializableRelic>())!);
            var icon = RelicIcon(relic, RewardIconSize);
            title = icon.AccessibilityName;
            relicId = relic.Id;
            visual = icon;
        }
        else if (type == "potion")
        {
            var potion = SaveUtil.PotionOrDeprecated(ModelId.Deserialize((string)value!["id"]!));
            title = potion.Title.GetFormattedText();
            visual = Icon(potion.Image, title, RewardIconSize);
        }
        else
        {
            title = type == "option" ? EventOptionTitle((string)value!["option_id"]!) : Comparison("Removal");
            visual = type == "removal" ? RemovalIcon(CardFaceWidth) : Text(title, 18, Muted);
        }
        var reward = shop == null && (type is "relic" or "potion" || type == "option" && value?["relic"] != null);
        var marked = type == "removal" && value != null ? visual : Marked(visual, outcome.State, outcome.State == "stock" ? title : $"{title} · {Comparison(outcome.Caption)}",
            reward: reward);
        if (relicId != null && outcome.Taken) marked.SetMeta(RoomDetailsBox.InventoryRelic, relicId.ToString());
        var visit = shop?.Initial == offer ? shop.Visit : null;
        if (type == "potion" && visit != null) shop!.Potions.Add(new(title, outcome.Taken));
        else if (reward || type is "relic" or "potion")
            BindItemTip(marked, item, title, outcome.Taken, shop == null ? (string?)offer["address"] : null, potionDetail, visit, floors);
        if (card is { } restock && RunComparisonOffer.IsRestock(offer))
            WithRoomTip(marked, () => RestockTip(restock), restock.Name.Acquired);
        if (shop == null || item["initial_price"] == null) return marked;
        var column = Column(0);
        column.AddChild(marked);
        var cost = Text((outcome.Paid ?? (int)item["initial_price"]!).ToString(), 17, Gold);
        cost.HorizontalAlignment = HorizontalAlignment.Center;
        column.AddChild(cost);
        return column;
    }

    private static TextureRect UpgradeMark(bool upgrade, Color color)
    {
        var mark = Icon(Marks.Upgrade, Comparison(upgrade ? "Upgraded" : "Downgraded"), 20);
        mark.FlipV = !upgrade;
        mark.Modulate = color;
        mark.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        mark.MouseFilter = Control.MouseFilterEnum.Ignore;
        return mark;
    }

    private static TextureRect TrashIcon(string action)
    {
        var mark = Icon(Marks.Trash, Comparison(action), 18);
        mark.SelfModulate = Muted;
        return mark;
    }

    private static (string Kind, string Source, int Room)? DirectCardSource(JsonObject offer)
    {
        var kind = (string?)offer["kind"];
        if (kind is not ("grant" or "transform") || (string?)offer["state"] != "closed" ||
            offer["items"] is not JsonArray { Count: 1 } items || (string?)items[0]?["type"] != "card" ||
            (string?)offer["source"] is not { } source) return null;
        return (kind, source, (int)offer["at"]![2]!);
    }

    private static void DrawOffer(Container body, JsonObject offer, Player player, RewardFloors floors)
    {
        var items = offer["items"]!.AsArray();
        if (items.Count == 0 || IsCollectedGold(offer)) return;
        var groups = offer["bundles"] is JsonArray bundles
            ? bundles.Select(b => b!.AsArray().Select(i => (int)i!).ToArray())
            : [Enumerable.Range(0, items.Count).ToArray()];
        foreach (var group in groups)
        {
            var grid = new GridContainer
            {
                Columns = group.Any(i => (string?)items[i]?["type"] == "card")
                ? CardColumns(group.Length) : Math.Clamp(group.Length, 1, 4)
            };
            grid.SetMeta("offer_items", true);
            var cards = new OfferCard?[group.Length];
            for (var slot = 0; slot < group.Length; slot++)
                grid.AddChild(OfferItem(offer, group[slot], player, out cards[slot], floors: floors));
            BindRewardTips(grid, offer, cards, floors);
            if ((string?)offer["state"] == "rerolled") StrikeRerolledRows(grid);
            body.AddChild(grid);
        }
        if (!items.Any(i => (string?)i?["type"] == "card")) return;
        var actions = offer["actions"]!.AsArray().OfType<JsonObject>().OrderBy(a => (int)a["order"]!).ToArray();
        var alternative = (string?)actions.LastOrDefault()?["alternative"];
        var state = (string?)offer["state"];
        Control? mark = state == "rerolled" ? Icon(SvgIcon("<path d='M24 14a9 9 0 1 0-1 9m1-16v8h-8'/>"), Comparison("Rerolled"), 28) : alternative?.ToUpperInvariant() switch
        {
            "SACRIFICE" => PaelsWingMark(),
            "SKIP" => null,
            not null => Text(LocString.GetIfExists("card_reward_ui", $"OPTION_{alternative.ToUpperInvariant()}.name")?.GetFormattedText() ?? alternative, 17, Muted),
            _ when state == "unresolved" => Text(Comparison("Unresolved"), 17, Muted),
            _ => null
        };
        if (mark != null)
        {
            mark.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
            body.AddChild(mark);
        }
    }

    private static TextureRect PaelsWingMark()
    {
        var wing = SaveUtil.RelicOrDeprecated(new("RELIC", "PAELS_WING"));
        return Icon(wing.Icon, Comparison("Sacrificed to {0}", wing.Title.GetFormattedText()), 32);
    }

    private static void StrikeRerolledRows(GridContainer grid)
    {
        foreach (var row in grid.GetChildren().OfType<Control>().Chunk(grid.Columns))
        {
            var line = new Line2D { Width = 3, DefaultColor = new Color(.7f, .7f, .7f, .6f), Antialiased = true };
            grid.AddChild(line, false, Node.InternalMode.Back);
            grid.SortChildren += () =>
            {
                var first = row[0].GetRect();
                var last = row[^1].GetRect();
                var y = first.Position.Y + first.Size.Y * .4f;
                line.Points = [new(first.Position.X, y), new(last.End.X, y)];
            };
        }
    }

    private static TextureRect RemovalIcon(int width) =>
        Icon(GD.Load<Texture2D>("res://images/rooms/merchant_room/card_removal_00.png"), Comparison("Removal"), width);

    private static void Shop(VBoxContainer body, JsonObject[] offers, Player player)
    {
        var stock = offers.Where(RunComparisonOffer.IsStock).ToArray();
        var shelves = new ShopShelves();
        var courier = Row(3);
        var characterCards = new List<OfferCard>();
        var colorlessCards = new List<OfferCard>();
        var initial = stock.FirstOrDefault(o => (string?)o["kind"] == "shop" && o["parent"] == null);
        var address = RewardAddress.Parse((string?)initial?["address"], draw: false);
        var tips = new ShopTips(initial, address is { Purpose: "shop" } ? (long)address.Parts[1]! : null, []);
        foreach (var offer in stock)
        {
            var items = offer["items"]!.AsArray();
            for (var i = 0; i < items.Count; i++)
            {
                var item = items[i]!;
                var cell = OfferItem(offer, i, player, out var card, tips);
                if (RunComparisonOffer.IsRestock(offer)) { courier.AddChild(cell); continue; }
                var row = shelves.Add((string)item["type"]!, (int?)item["slot"], cell);
                if (card != null) (row == shelves.Colorless ? colorlessCards : characterCards).Add(card);
            }
        }
        BindShopRow(shelves.Grid, characterCards, shelves.FirstPair, shelves.SecondPair, shelves.Fifth);
        BindShopRow(shelves.Grid, colorlessCards, shelves.Colorless);
        if (tips.Visit is long number && tips.Potions.Count > 0)
            WithRoomTip(shelves.Potions, () => (new HoverTip(TipTitle(tips.Potions.Select(n => n.Title)),
                Comparison("Shop {0} · Potions", Number(number))), tips.Potions.ToArray()));
        body.AddChild(shelves.Grid);
        if (courier.GetChildCount() == 0) { courier.Free(); return; }
        var strip = new ScrollContainer
        {
            Name = "CourierStock",
            VerticalScrollMode = ScrollContainer.ScrollMode.Disabled,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Auto,
            CustomMinimumSize = new(490, 170)
        };
        strip.AddChild(courier);
        body.AddChild(strip);
    }
}
