using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Potions;
using MegaCrit.Sts2.Core.Events.Custom.CrystalSphereEvent;
using MegaCrit.Sts2.Core.Events.Custom.CrystalSphereEvent.CrystalSphereItems;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Modifiers;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Events.Custom.CrystalSphere;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Runs;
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
        static List<CrystalSphereItem> Revealed(CrystalSphereMinigame game) =>
            (List<CrystalSphereItem>)AccessTools.Field(typeof(CrystalSphereMinigame), "_revealed").GetValue(game)!;

        var original = Generated();
        for (var x = 0; x < 11; x++)
            for (var y = 0; y < 11; y++)
            {
                var game = Generated();
                var cells = game.cells.Cast<CrystalSphereCell>().ToArray();
                var mask = cells.Select(c => c.IsHidden).ToArray();
                var rng = game.Rng.ToSerializable();
                CrystalSphereSymmetry.BeforeClick(game, game.cells[x, y]);
                if (Contents(game, x, y) != Contents(original, Math.Min(x, 10 - x), Math.Min(y, 10 - y)) ||
                    !Coherent(game) || !rng.Equals(game.Rng.ToSerializable()) || game.DivinationCount != 6 ||
                    !cells.SequenceEqual(game.cells.Cast<CrystalSphereCell>()) || !mask.SequenceEqual(cells.Select(c => c.IsHidden)))
                    throw new InvalidOperationException($"Crystal Sphere first-click mismatch at ({x},{y}).");
            }
        Assert(true, "Crystal Sphere: all 121 first-click centers use left/up initial-board contents without RNG, fog, cell-object or divination changes");

        var tie = Generated();
        var positions = tie.Items.Select(i => i.Position).ToArray();
        CrystalSphereSymmetry.BeforeClick(tie, tie.cells[5, 5]);
        Assert(positions.SequenceEqual(tie.Items.Select(i => i.Position)), "Crystal Sphere: center ties keep the current orientation");
        var horizontal = Generated();
        CrystalSphereSymmetry.BeforeClick(horizontal, horizontal.cells[7, 5]);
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
        CrystalSphereSymmetry.BeforeClick(retained, retained.cells[7, 7]);
        CrystalSphereSymmetry.BeforeClick(retained, retained.cells[6, 6]);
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
        CrystalSphereSymmetry.BeforeClick(broken, broken.cells[7, 3]);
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

        var uiGame = Generated();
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
            var origin = nodes[0].Position - uiGame.Items[0].Position * 57;
            var clicked = screen.GetNode<Control>("%Cells").GetChildren().OfType<NCrystalSphereCell>()
                .Single(c => c.Entity.X == 7 && c.Entity.Y == 7);
            uiGame.SetTool(CrystalSphereMinigame.CrystalSphereToolType.Small);
            await (Task)AccessTools.Method(typeof(NCrystalSphereScreen), "OnCellClicked").Invoke(screen, [clicked])!;
            Assert(nodes.Length == uiGame.Items.Count && uiGame.DivinationCount == 5 && !clicked.Entity.IsHidden &&
                nodes.Zip(uiGame.Items).All(p => p.First.Position == origin + p.Second.Position * 57 &&
                p.First.Scale == Vector2.One && p.First.Rotation == 0), "Crystal Sphere: bound Godot item controls follow the layout without flipping or rotating artwork");
        }
        finally
        {
            screen?.Free();
            TestMode.IsOn = testMode;
        }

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
            var game = new CrystalSphereMinigame(bypassRun.Players[0], new Rng(42), 6);
            game.SetTool(CrystalSphereMinigame.CrystalSphereToolType.Small);
            positions = game.Items.Select(i => i.Position).ToArray();
            await game.CellClicked(game.cells[7, 7]);
            Assert(positions.SequenceEqual(game.Items.Select(i => i.Position)) && game.DivinationCount == 5 && !game.cells[7, 7].IsHidden,
                $"Crystal Sphere: {bypass} retains vanilla layout and click handling");
        }
        RunManager.Instance.CleanUp();
    }
}
