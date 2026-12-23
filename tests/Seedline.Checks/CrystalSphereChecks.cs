using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Potions;
using MegaCrit.Sts2.Core.Events.Custom.CrystalSphereEvent;
using MegaCrit.Sts2.Core.Events.Custom.CrystalSphereEvent.CrystalSphereItems;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Models.Modifiers;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Events.Custom.CrystalSphere;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.TestSupport;
using MegaCrit.Sts2.Core.Unlocks;

namespace Seedline.Checks;

public static partial class Checks
{
    private static async Task CheckCrystalSphere()
    {
        RunManager.Instance.CleanUp();
        var run = StartGoldRun();
        var player = run.Players[0];
        CrystalSphereMinigame Generated(ulong seed = 42) => new(player, new Rng(seed), 6);
        CrystalSphereMinigame Fixture(params (CrystalSphereItem Item, int X, int Y)[] placements)
        {
            var game = Generated();
            var items = (List<CrystalSphereItem>)game.Items;
            items.Clear();
            for (var x = 0; x < 11; x++)
                for (var y = 0; y < 11; y++)
                    game.cells[x, y] = new CrystalSphereCell(x, y);
            foreach (var (item, x, y) in placements)
            {
                AccessTools.Property(typeof(CrystalSphereItem), nameof(CrystalSphereItem.Position)).SetValue(item, new Vector2I(x, y));
                items.Add(item);
                item.Revealed += AccessTools.Method(typeof(CrystalSphereMinigame), "OnItemRevealed").CreateDelegate<Action<CrystalSphereItem>>(game);
                for (var dx = 0; dx < item.Size.X; dx++)
                    for (var dy = 0; dy < item.Size.Y; dy++)
                        game.cells[x + dx, y + dy].SetItem(item);
            }
            return game;
        }
        static string Contents(CrystalSphereMinigame game, int x, int y) =>
            game.cells[x, y].Item is { } item ? Array.IndexOf(game.Items.ToArray(), item).ToString() : "empty";
        static bool Coherent(CrystalSphereMinigame game) => game.cells.Cast<CrystalSphereCell>().All(cell =>
            cell.Item == null || cell.X >= cell.Item.Position.X && cell.Y >= cell.Item.Position.Y &&
            cell.X < cell.Item.Position.X + cell.Item.Size.X && cell.Y < cell.Item.Position.Y + cell.Item.Size.Y);
        static void Clear(CrystalSphereMinigame game, params Vector2I[] cells)
        {
            foreach (var cell in cells) game.cells[cell.X, cell.Y].IsHidden = false;
        }
        static CardRarity Rarity(CrystalSphereItem item) => item.ToSerializable().cardRarity;
        CrystalSphereCardReward Card(CardRarity rarity) => new(rarity, player);

        var original = Generated();
        for (var x = 0; x < 11; x++)
            for (var y = 0; y < 11; y++)
            {
                var game = Generated();
                var cells = game.cells.Cast<CrystalSphereCell>().ToArray();
                var mask = cells.Select(c => c.IsHidden).ToArray();
                var rng = game.Rng.ToSerializable();
                CrystalSphereSymmetry.For(game).BeforeClick(game.cells[x, y]);
                if (Contents(game, x, y) != Contents(original, Math.Min(x, 10 - x), Math.Min(y, 10 - y)) ||
                    !Coherent(game) || !rng.Equals(game.Rng.ToSerializable()) || game.DivinationCount != 6 ||
                    !cells.SequenceEqual(game.cells.Cast<CrystalSphereCell>()) || !mask.SequenceEqual(cells.Select(c => c.IsHidden)))
                    throw new InvalidOperationException($"Crystal Sphere first-click mismatch at ({x},{y}).");
            }
        Assert(true, "Crystal Sphere: all 121 first-click centers use left/up initial-board contents without RNG, fog, cell-object or divination changes");

        var tie = Generated();
        var positions = tie.Items.Select(i => i.Position).ToArray();
        CrystalSphereSymmetry.For(tie).BeforeClick(tie.cells[5, 5]);
        Assert(positions.SequenceEqual(tie.Items.Select(i => i.Position)), "Crystal Sphere: center ties keep the current orientation");
        var horizontal = Generated();
        CrystalSphereSymmetry.For(horizontal).BeforeClick(horizontal.cells[7, 5]);
        Assert(horizontal.Items.Zip(positions).All(p => p.First.Position.Y == p.Second.Y), "Crystal Sphere: axis ties prefer horizontal over both");

        foreach (var tool in new[] { CrystalSphereMinigame.CrystalSphereToolType.Small, CrystalSphereMinigame.CrystalSphereToolType.Big })
        {
            var a = Generated();
            var b = Generated();
            a.SetTool(tool);
            b.SetTool(tool);
            await a.CellClicked(a.cells[7, 7]);
            await b.CellClicked(b.cells[3, 3]);
            await a.CellClicked(a.cells[8, 8]);
            await b.CellClicked(b.cells[2, 2]);
            Assert(a.DivinationCount == 4 && b.DivinationCount == 4 &&
                a.cells.Cast<CrystalSphereCell>().All(c => c.IsHidden == b.cells[10 - c.X, 10 - c.Y].IsHidden &&
                    Contents(a, c.X, c.Y) == Contents(b, 10 - c.X, 10 - c.Y)) && Coherent(a) && Coherent(b),
                $"Crystal Sphere: patched {tool} clicks preserve corresponding first/second histories and reveal sizes");
        }

        var retained = Fixture((new CrystalSphereGold(false), 2, 2));
        CrystalSphereSymmetry.For(retained).BeforeClick(retained.cells[7, 7]);
        CrystalSphereSymmetry.For(retained).BeforeClick(retained.cells[6, 6]);
        Assert(retained.Items[0].Position == new Vector2I(8, 8), "Crystal Sphere: later choices use cumulative initial-board orientation rather than flipping the current board again");

        var symmetric = Fixture((new CrystalSphereGold(false), 3, 7));
        var symmetricOther = Fixture((new CrystalSphereGold(false), 3, 7));
        foreach (var game in new[] { symmetric, symmetricOther })
        {
            game.SetTool(CrystalSphereMinigame.CrystalSphereToolType.Small);
            await game.CellClicked(game.cells[4, 4]);
            await game.CellClicked(game.cells[6, 6]);
        }
        await symmetric.CellClicked(symmetric.cells[3, 7]);
        await symmetricOther.CellClicked(symmetricOther.cells[7, 3]);
        var reversedLeft = Fixture((new CrystalSphereGold(false), 3, 7));
        var reversedRight = Fixture((new CrystalSphereGold(false), 3, 7));
        foreach (var game in new[] { reversedLeft, reversedRight })
        {
            game.SetTool(CrystalSphereMinigame.CrystalSphereToolType.Small);
            await game.CellClicked(game.cells[6, 6]);
            await game.CellClicked(game.cells[4, 4]);
        }
        await reversedLeft.CellClicked(reversedLeft.cells[3, 7]);
        await reversedRight.CellClicked(reversedRight.cells[7, 3]);
        Assert(Revealed(symmetric).Single() == symmetric.Items[0] && Revealed(symmetricOther).Single() == symmetricOther.Items[0] &&
            Revealed(reversedLeft).Single() == reversedLeft.Items[0] && Revealed(reversedRight).Single() == reversedRight.Items[0],
            "Crystal Sphere: symmetric revealed blanks align third clicks regardless of earlier reflection order");

        var tieNone = Fixture((new CrystalSphereGold(false), 3, 7));
        tieNone.SetTool(CrystalSphereMinigame.CrystalSphereToolType.Small);
        await tieNone.CellClicked(tieNone.cells[8, 2]);
        await tieNone.CellClicked(tieNone.cells[2, 2]);
        await tieNone.CellClicked(tieNone.cells[5, 8]);
        var tieHorizontal = Fixture((new CrystalSphereGold(false), 3, 7));
        tieHorizontal.SetTool(CrystalSphereMinigame.CrystalSphereToolType.Small);
        await tieHorizontal.CellClicked(tieHorizontal.cells[2, 8]);
        await tieHorizontal.CellClicked(tieHorizontal.cells[8, 2]);
        await tieHorizontal.CellClicked(tieHorizontal.cells[5, 5]);
        Assert(tieNone.Items[0].Position == new Vector2I(3, 7) && tieHorizontal.Items[0].Position == new Vector2I(7, 7),
            "Crystal Sphere: restored-symmetry ties prefer none over horizontal and horizontal over vertical");
        var broken = Fixture((new CrystalSphereGold(false), 4, 4), (new CrystalSphereGold(false), 3, 7));
        Clear(broken, new(4, 4), new(6, 6));
        Assert(!CrystalSphereSymmetry.PreservesInformation(broken, 3), "Crystal Sphere: asymmetric visible contents block reflection despite a symmetric cleared mask");
        CrystalSphereSymmetry.For(broken).BeforeClick(broken.cells[7, 3]);
        Assert(broken.Items[1].Position == new Vector2I(3, 7), "Crystal Sphere: broken symmetry does not force third-click agreement");

        var rare = new CrystalSphereCardReward(CardRarity.Rare, player);
        var centerClue = Fixture((rare, 4, 4));
        Clear(centerClue, new Vector2I(5, 5));
        Assert(!CrystalSphereSymmetry.PreservesInformation(centerClue, 2), "Crystal Sphere: upright reflection cannot replace an existing bottom-half clue with a rarity banner");

        var cards = Fixture((new CrystalSphereCardReward(CardRarity.Common, player), 2, 4),
            (new CrystalSphereCardReward(CardRarity.Rare, player), 7, 4));
        Clear(cards, new(2, 5), new(8, 5));
        Assert(CrystalSphereSymmetry.PreservesInformation(cards, 1), "Crystal Sphere: hidden card rarity does not break symmetry of matching lower-half clues");
        Clear(cards, new(2, 4), new(8, 4));
        Assert(!CrystalSphereSymmetry.PreservesInformation(cards, 1), "Crystal Sphere: visible card rarity does break symmetry");
        var goldKinds = Fixture((new CrystalSphereGold(false), 2, 5), (new CrystalSphereGold(true), 7, 5));
        Clear(goldKinds, new(2, 5), new(8, 5));
        Assert(!CrystalSphereSymmetry.PreservesInformation(goldKinds, 1), "Crystal Sphere: different gold artwork is not treated as the same item kind");
        var offsetMismatch = Fixture((new CrystalSphereGold(true), 3, 5), (new CrystalSphereGold(true), 5, 5));
        Clear(offsetMismatch, new(4, 5), new(6, 5));
        var offsetMatch = Fixture((new CrystalSphereGold(true), 3, 5), (new CrystalSphereGold(true), 6, 5));
        Clear(offsetMatch, new(4, 5), new(6, 5));
        Assert(!CrystalSphereSymmetry.PreservesInformation(offsetMismatch, 1) && CrystalSphereSymmetry.PreservesInformation(offsetMatch, 1),
            "Crystal Sphere: identical multi-cell items must preserve upright cell offsets");
        var swappedRevealed = Fixture((new CrystalSphereGold(false), 4, 2), (new CrystalSphereGold(false), 6, 2), (new CrystalSphereGold(false), 2, 7));
        await swappedRevealed.CellClicked(swappedRevealed.cells[5, 2]);
        swappedRevealed.SetTool(CrystalSphereMinigame.CrystalSphereToolType.Small);
        await swappedRevealed.CellClicked(swappedRevealed.cells[8, 7]);
        Assert(Revealed(swappedRevealed).Count == 3 && Revealed(swappedRevealed).Distinct().Count() == 3 && Coherent(swappedRevealed),
            "Crystal Sphere: swapping already-revealed duplicate items preserves revealed rewards and board coherence");
        var asymmetricMask = Fixture();
        Clear(asymmetricMask, new Vector2I(2, 2));
        Assert(!CrystalSphereSymmetry.PreservesInformation(asymmetricMask, 1) && !CrystalSphereSymmetry.PreservesInformation(asymmetricMask, 2) &&
            !CrystalSphereSymmetry.PreservesInformation(asymmetricMask, 3), "Crystal Sphere: cleared cells themselves constrain every reflection");

        var curse = new CrystalSphereCurse();
        var grant = Fixture((curse, 2, 2), (new CrystalSpherePotion(PotionRarity.Common), 4, 2));
        var deckBefore = player.Deck.Cards.Count(c => c is Doubt);
        await grant.CellClicked(grant.cells[7, 7]);
        Assert(player.Deck.Cards.Count(c => c is Doubt) == deckBefore + 1 && Revealed(grant).SequenceEqual([grant.Items[1], curse]),
            "Crystal Sphere: reflected complete items retain vanilla reveal order and grant Doubt once");
        grant.SetTool(CrystalSphereMinigame.CrystalSphereToolType.Small);
        await grant.CellClicked(grant.cells[7, 7]);
        Assert(player.Deck.Cards.Count(c => c is Doubt) == deckBefore + 1 && Revealed(grant).Count == 2,
            "Crystal Sphere: clicking an already-cleared item consumes one divination without granting it again");

        // GOLDCHECK's discovery order is Uncommon, Common, Rare, regardless of board or click order.
        CrystalSphereMinigame ThreeCards() => Fixture((Card(CardRarity.Common), 2, 2),
            (Card(CardRarity.Uncommon), 2, 4), (Card(CardRarity.Rare), 4, 2));
        CardRarity[] expected = [CardRarity.Uncommon, CardRarity.Common, CardRarity.Rare];
        var blanks = Generated(0);
        blanks.SetTool(CrystalSphereMinigame.CrystalSphereToolType.Small);
        var observations = new List<CrystalSphereObservations>();
        foreach (var (x, y) in new[] { (0, 3), (0, 4), (0, 7), (2, 8), (6, 9), (9, 6) })
        {
            await blanks.CellClicked(blanks.cells[x, y]);
            observations.Add(CrystalSphereSymmetry.For(blanks).Observations);
        }
        Assert(observations.SequenceEqual([new(7), new(3), new(1), new(1, 0), new(1, 0, 1), new(1, 0, 1)]),
            "Crystal Sphere: three blank clues can each eliminate one orientation, then only the first two banners change observations");
        var corner = Fixture((new CrystalSphereGold(false), 2, 2));
        var wholeClick = CrystalSphereSymmetry.For(corner);
        wholeClick.BeforeClick(corner.cells[3, 3]);
        Assert(wholeClick.Observations == new CrystalSphereObservations(1) && corner.cells[2, 2].IsHidden,
            "Crystal Sphere: a big divination observes the corner gold even before vanilla clears the first cell");

        CrystalSphereMinigame MatchingFrames() => Fixture((Card(CardRarity.Common), 2, 4),
            (Card(CardRarity.Rare), 7, 4), (Card(CardRarity.Uncommon), 3, 8));
        var frames = MatchingFrames();
        frames.SetTool(CrystalSphereMinigame.CrystalSphereToolType.Small);
        await frames.CellClicked(frames.cells[2, 5]);
        var clue = CrystalSphereSymmetry.For(frames).Observations;
        await frames.CellClicked(frames.cells[7, 4]);
        var retry = MatchingFrames();
        retry.SetTool(CrystalSphereMinigame.CrystalSphereToolType.Small);
        var retried = new CrystalSphereSymmetry(retry, clue);
        retried.BeforeClick(retry.cells[7, 4]);
        Assert(clue == new CrystalSphereObservations(3) && CrystalSphereSymmetry.For(frames).Observations == new CrystalSphereObservations(1, 2)
            && retried.Observations == new CrystalSphereObservations(2, 0) && retry.cells[2, 5].IsHidden,
            "Crystal Sphere: a matching lower half permits reflection only after the asymmetric fog resets");
        var pinned = MatchingFrames();
        var restored = new CrystalSphereSymmetry(pinned, retried.Observations);
        restored.BeforeClick(pinned.cells[2, 4]);
        Assert(pinned.cells[7, 4].Item == pinned.Items[0] && Rarity(pinned.Items[0]) == expected[0] &&
            Rarity(pinned.Items[1]) == expected[1] && restored.Observations == new CrystalSphereObservations(2, 0, 2),
            "Crystal Sphere: a retained banner excludes the original orientation even when the retry click prefers it");
        var assigned = MatchingFrames();
        _ = new CrystalSphereSymmetry(assigned, restored.Observations);
        Assert(assigned.Items.Select(Rarity).SequenceEqual(expected),
            "Crystal Sphere: restoring both discoveries determines all three rarities before the next click");

        foreach (var first in Enumerable.Range(0, 3))
            foreach (var second in Enumerable.Range(0, 3).Where(i => i != first))
            {
                var game = ThreeCards();
                var order = new[] { first, second, 3 - first - second }.Select(i => game.Items[i]).ToArray();
                game.SetTool(CrystalSphereMinigame.CrystalSphereToolType.Small);
                foreach (var card in order)
                    await game.CellClicked(game.cells[card.Position.X, card.Position.Y]);
                Assert(order.Select(Rarity).SequenceEqual(expected) && Revealed(game).Count == 0,
                    $"Crystal Sphere: banner order {first}, {second} gives the seeded rarities without recovering cards");
            }

        var partial = ThreeCards();
        var random = RunCheckpoints.Require(run).Random;
        RandomAddress Triple(CardRarity rarity) => RandomAddress.For("card triple", player.Character.CardPool.Id.Entry, rarity.ToString());
        var rngBefore = partial.Rng.ToSerializable();
        partial.SetTool(CrystalSphereMinigame.CrystalSphereToolType.Small);
        await partial.CellClicked(partial.cells[4, 3]); // Lower half of the last card.
        await partial.CellClicked(partial.cells[2, 2]);
        await partial.CellClicked(partial.cells[3, 2]); // Other half of the same banner.
        Assert(Rarity(partial.Items[0]) == expected[0] && Revealed(partial).Count == 0,
            "Crystal Sphere: a lower-half clue consumes nothing and a partial banner fixes the first rarity");
        partial.SetTool(CrystalSphereMinigame.CrystalSphereToolType.Big);
        await partial.CellClicked(partial.cells[4, 2]);
        await partial.CellClicked(partial.cells[2, 3]);
        await partial.CellClicked(partial.cells[2, 5]);
        Assert(Revealed(partial).Select(Rarity).SequenceEqual([expected[1], expected[0], expected[2]]) &&
            rngBefore.Equals(partial.Rng.ToSerializable()) && expected.All(r => random.Position(Triple(r)) == 0),
            "Crystal Sphere: finishing the second card first preserves both banners and consumes no event rolls or offers");
        foreach (var item in Revealed(partial))
        {
            var reward = (CardReward)item.ToReward(player, partial.Rng)!;
            reward.Populate();
            Assert(reward.Cards.Count() == 3 && reward.Cards.All(c => c.Rarity == Rarity(item)) && random.Position(Triple(Rarity(item))) == 1,
                $"Crystal Sphere: recovered {Rarity(item)} banner generates one matching fixed-rarity triple");
        }

        // Vanilla clears the left banner first. Only the right card will be complete.
        foreach (var centerY in new[] { 3, 2 })
        {
            var simultaneous = Fixture((Card(CardRarity.Uncommon), 1, centerY), (Card(CardRarity.Rare), 3, 3), (Card(CardRarity.Common), 7, 5));
            if (centerY == 2)
            {
                simultaneous.SetTool(CrystalSphereMinigame.CrystalSphereToolType.Small);
                await simultaneous.CellClicked(simultaneous.cells[3, 4]);
                await simultaneous.CellClicked(simultaneous.cells[4, 4]);
                simultaneous.SetTool(CrystalSphereMinigame.CrystalSphereToolType.Big);
            }
            await simultaneous.CellClicked(simultaneous.cells[3, centerY]);
            Assert(Revealed(simultaneous).Single() == simultaneous.Items[1] && Rarity(simultaneous.Items[1]) == expected[0] &&
                Rarity(simultaneous.Items[0]) == expected[1],
                $"Crystal Sphere: big divination at (3,{centerY}) prioritizes the completed card, including previously cleared cells");
        }

        var horizontalTie = Fixture((Card(CardRarity.Rare), 4, 2), (Card(CardRarity.Common), 2, 3), (Card(CardRarity.Uncommon), 7, 5));
        await horizontalTie.CellClicked(horizontalTie.cells[7, 2]);
        var verticalTie = Fixture((Card(CardRarity.Rare), 3, 4), (Card(CardRarity.Common), 3, 2), (Card(CardRarity.Uncommon), 7, 5));
        await verticalTie.CellClicked(verticalTie.cells[2, 6]);
        foreach (var game in new[] { horizontalTie, verticalTie })
            Assert(Revealed(game).Count == 0 && Rarity(game.Items[1]) == expected[0] && Rarity(game.Items[0]) == expected[1],
                "Crystal Sphere: partial banners tie by original column then row, independent of reflection and item order");

        var uiGame = Generated(43); // Common card at (2, 2), reflected to (7, 7).
        var testMode = TestMode.IsOn;
        NCrystalSphereScreen? screen = null;
        try
        {
            TestMode.IsOn = false;
            screen = SceneHelper.Instantiate<NCrystalSphereScreen>("events/custom/crystal_sphere/crystal_sphere_screen");
            AccessTools.Field(typeof(NCrystalSphereScreen), "_entity").SetValue(screen, uiGame);
            NGame.Instance!.AddChild(screen);
            await ExportFrame();
            var nodes = screen.GetNode<Control>("%Items").GetChildren().OfType<NCrystalSphereItem>().ToArray();
            var banner = nodes[4].GetNode<TextureRect>("%CardBanner");
            var originalMaterial = banner.Material;
            var origin = nodes[0].Position - uiGame.Items[0].Position * 57;
            var clicked = screen.GetNode<Control>("%Cells").GetChildren().OfType<NCrystalSphereCell>()
                .Single(c => c.Entity.X == 7 && c.Entity.Y == 7);
            uiGame.SetTool(CrystalSphereMinigame.CrystalSphereToolType.Small);
            await (Task)AccessTools.Method(typeof(NCrystalSphereScreen), "OnCellClicked").Invoke(screen, [clicked])!;
            Assert(nodes.Length == uiGame.Items.Count && uiGame.DivinationCount == 5 && !clicked.Entity.IsHidden &&
                nodes.Zip(uiGame.Items).All(p => p.First.Position == origin + p.Second.Position * 57 &&
                p.First.Scale == Vector2.One && p.First.Rotation == 0), "Crystal Sphere: bound Godot item controls follow the layout without flipping or rotating artwork");
            Assert(Rarity(clicked.Entity.Item!) == expected[0] && banner.Material != originalMaterial &&
                banner.Material == Card(expected[0]).BannerMaterial,
                "Crystal Sphere: the first visible banner shows its assigned rarity after reflection");
        }
        finally
        {
            screen?.Free();
            TestMode.IsOn = testMode;
        }

        RunManager.Instance.CleanUp();
        var otherRun = StartGoldRun(seed: "SPHERE44");
        var otherGame = new CrystalSphereMinigame(otherRun.Players[0], new Rng(43), 3);
        await otherGame.CellClicked(otherGame.cells[2, 2]);
        Assert(Rarity(Revealed(otherGame).Single(i => i is CrystalSphereCardReward)) == CardRarity.Rare,
            "Crystal Sphere: changing the run seed changes discovery order on the same board");

        foreach (var bypass in new[] { "Daily", "Blitz", "Multiplayer", "Unsupported modifier" })
        {
            RunManager.Instance.CleanUp();
            var bypassRun = bypass == "Unsupported modifier"
                ? RunState.CreateForNewRun([Player.CreateForNewRun<Ironclad>(UnlockState.all, 1)],
                    ActModel.GetDefaultList().Select(a => a.ToMutable()).ToList(), [ModelDb.Modifier<DeprecatedModifier>().ToMutable()],
                    GameMode.Standard, true, 7, "SPHEREBYPASS")
                : StartGoldRun(ascension: bypass == "Blitz" ? 0 : 7,
                    mode: bypass == "Daily" ? GameMode.Daily : bypass == "Blitz" ? GameMode.Blitz : GameMode.Standard);
            if (bypass == "Unsupported modifier") RunManager.Instance.SetUpNewSingleplayer(bypassRun, true);
            if (bypass == "Multiplayer") RunScope.Multiplayer(bypassRun);
            var game = new CrystalSphereMinigame(bypassRun.Players[0], new Rng(43), 6);
            game.SetTool(CrystalSphereMinigame.CrystalSphereToolType.Small);
            positions = game.Items.Select(i => i.Position).ToArray();
            await game.CellClicked(game.cells[7, 7]);
            await game.CellClicked(game.cells[2, 2]);
            Assert(positions.SequenceEqual(game.Items.Select(i => i.Position)) && game.DivinationCount == 4 &&
                !game.cells[7, 7].IsHidden && Rarity(game.cells[2, 2].Item!) == CardRarity.Common,
                $"Crystal Sphere: {bypass} retains vanilla layout, rarity and click handling");
        }
        RunManager.Instance.CleanUp();
        await CheckCrystalSphereReload();
    }

    private static List<CrystalSphereItem> Revealed(CrystalSphereMinigame game) =>
        (List<CrystalSphereItem>)AccessTools.Field(typeof(CrystalSphereMinigame), "_revealed").GetValue(game)!;

    private static CrystalSphereMinigame? paymentBoard;
    private static bool CapturePaymentBoard(CrystalSphereMinigame __instance, ref Task __result)
    {
        paymentBoard = __instance;
        __result = Task.CompletedTask;
        return false;
    }

    private static async Task<CrystalSphereMinigame> PayForSphere(RunState run, int option)
    {
        paymentBoard = null;
        var sphere = ModelDb.Event<CrystalSphere>().ToMutable();
        run.AppendToMapPointHistory(MapPointType.Unknown, RoomType.Event, sphere.Id);
        await sphere.BeginEvent(run.Players[0], null, false);
        await sphere.CurrentOptions[option].Chosen();
        return paymentBoard ?? throw new InvalidOperationException("No board generated");
    }

    private static NCrystalSphereScreen OpenSphere(CrystalSphereMinigame game)
    {
        var screen = SceneHelper.Instantiate<NCrystalSphereScreen>("events/custom/crystal_sphere/crystal_sphere_screen");
        AccessTools.Field(typeof(NCrystalSphereScreen), "_entity").SetValue(screen, game);
        NGame.Instance!.AddChild(screen);
        return screen;
    }

    private static async Task CheckCrystalSphereReload()
    {
        var manager = RunManager.Instance;
        var run = StartGoldRun(seed: "SPHERE44");
        run.CurrentActIndex = 1;
        run.Players[0].Gold = 200;
        run.AddVisitedMapCoord(new(3, 1));
        var saves = SaveManager.Instance;
        var probe = new Harmony("Seedline.Checks.SpherePayment");
        var testMode = TestMode.IsOn;
        try
        {
            // Let vanilla pay and generate the board, replacing only its wait for the overlay.
            probe.Patch(AccessTools.Method(typeof(CrystalSphereMinigame), nameof(CrystalSphereMinigame.PlayMinigame)),
                prefix: new HarmonyMethod(typeof(Checks), nameof(CapturePaymentBoard)));
            await saves.SaveRun(null, saveProgress: false);
            var initial = saves.LoadRunSave().SaveData!;
            var gold = await PayForSphere(run, 0);
            var rng = gold.Rng.ToSerializable();
            gold.SetTool(CrystalSphereMinigame.CrystalSphereToolType.Small);
            await gold.CellClicked(gold.cells[9, 6]);
            var first = new CrystalSphereObservations(8, 0);
            Assert(gold.DivinationCount == 2 && gold.Owner.Gold < 200 &&
                gold.cells[9, 6].Item!.ToSerializable().cardRarity == CardRarity.Rare &&
                RunCheckpoints.Require(saves.LoadRunSave().SaveData!).CrystalSphere == first,
                "Crystal Sphere: paying gold and revealing the reflected Rare banner persists its original card rank immediately");

            await Reload(1, first);
            var debt = await PayForSphere(run, 1);
            Assert(debt.Owner.Gold == 200 && debt.Owner.Deck.Cards.OfType<Debt>().Count() == 1 &&
                debt.DivinationCount == 6 && debt.cells[9, 6].IsHidden && rng.Equals(debt.Rng.ToSerializable()),
                "Crystal Sphere: changing payment restores gold, regenerates the same board and resets fog and divinations");
            NCrystalSphereScreen? screen = null;
            try
            {
                TestMode.IsOn = false;
                screen = OpenSphere(debt);
                await ExportFrame();
                var nodes = screen.GetNode<Control>("%Items").GetChildren().OfType<NCrystalSphereItem>().ToArray();
                var banner = nodes[5].GetNode<TextureRect>("%CardBanner");
                var rare = new CrystalSphereCardReward(CardRarity.Rare, debt.Owner);
                Assert(debt.cells[9, 6].Item == debt.Items[5] && banner.Material == rare.BannerMaterial &&
                    nodes[5].Position - nodes[0].Position == (debt.Items[5].Position - debt.Items[0].Position) * 57,
                    "Crystal Sphere: retry item positions and banner materials are restored before the first click");
                debt.SetTool(CrystalSphereMinigame.CrystalSphereToolType.Small);
                await debt.CellClicked(debt.cells[6, 9]);
            }
            finally
            {
                screen?.Free();
                TestMode.IsOn = testMode;
            }

            var second = new CrystalSphereObservations(8, 0, 1);
            var rarities = debt.Items.OfType<CrystalSphereCardReward>().Select(c => c.ToSerializable().cardRarity).ToArray();
            Assert(rarities[1] == CardRarity.Rare && rarities.Distinct().Count() == 3 && debt.cells[9, 6].IsHidden &&
                RunCheckpoints.Require(saves.LoadRunSave().SaveData!).CrystalSphere == second,
                "Crystal Sphere: discovering a different banner first after reload keeps the earlier Rare");
            await Reload(2, second);
            var again = await PayForSphere(run, 0);
            await again.CellClicked(again.cells[3, 9]);
            Assert(Revealed(again).OfType<CrystalSphereCardReward>().Single() == again.Items[4] &&
                again.Items.OfType<CrystalSphereCardReward>().Select(c => c.ToSerializable().cardRarity).SequenceEqual(rarities)
                && RunCheckpoints.Require(saves.LoadRunSave().SaveData!).CrystalSphere == second,
                "Crystal Sphere: the third banner is implied when recovered first on a later attempt");
            var reward = (CardReward)again.Items[4].ToReward(again.Owner, again.Rng)!;
            reward.Populate();
            var triple = RandomAddress.For("card triple", again.Owner.Character.CardPool.Id.Entry, rarities[0].ToString());
            Assert(RunCheckpoints.Require(run).Random.Position(triple) == 1 && reward.Cards.All(c => c.Rarity == rarities[0]),
                "Crystal Sphere: recovering the implied card consumes its matching reward supply");
            await Reload(3, second);
            var replay = await PayForSphere(run, 1);
            Assert(RunCheckpoints.Require(run).Random.Position(triple) == 0 && Revealed(replay).Count == 0,
                "Crystal Sphere: reloading after a reward keeps its rarity but rolls back the offer and recovered items");

            run.AddVisitedMapCoord(new(4, 2));
            await saves.SaveRun(null, saveProgress: false);
            Assert(RunCheckpoints.Require(saves.LoadRunSave().SaveData!).CrystalSphere == CrystalSphereObservations.Empty,
                "Crystal Sphere: the next entry drops the prior checkpoint's observations");

            async Task Reload(int reloads, CrystalSphereObservations observations)
            {
                var save = saves.LoadRunSave().SaveData!;
                manager.CleanUp();
                run = RunState.FromSerializable(save);
                // Test mode normally skips the reload-count rewrite.
                TestMode.IsOn = false;
                try { await manager.SetUpSavedSingleplayer(run, save); }
                finally { TestMode.IsOn = testMode; }
                LocalContext.NetId = manager.NetService.NetId;
                var rewritten = saves.LoadRunSave().SaveData!;
                Assert(rewritten.NumReloads == reloads && RunCheckpoints.Require(rewritten).CrystalSphere == observations &&
                    RunCheckpoints.Require(run).CrystalSphere == CrystalSphereObservations.Empty &&
                    run.TotalFloor == initial.FloorReached && run.Players[0].Gold == 200 && !run.Players[0].Deck.Cards.OfType<Debt>().Any() &&
                    RandomJson(RunCheckpoints.Require(run).Random) == RandomJson(RunCheckpoints.Require(initial).Random),
                    $"Crystal Sphere: reload {reloads} preserves observations while rolling back payment, deck, history and RNG");
            }
        }
        finally
        {
            paymentBoard = null;
            probe.UnpatchAll(probe.Id);
            manager.CleanUp();
            TestMode.IsOn = testMode;
        }
    }
}
