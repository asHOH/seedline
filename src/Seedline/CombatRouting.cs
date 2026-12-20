using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.TestSupport;

namespace Seedline;

internal static class CombatRouting
{
    internal static bool IsChoicePatch(Type type) => type == typeof(GeneratedChoice) || type == typeof(HandChoice) ||
        type == typeof(UpgradeChoice) || type == typeof(PileChoice);
    private static readonly AsyncLocal<AbstractModel?> source = new();
    private static readonly ConditionalWeakTable<MonsterModel, object> theftFinished = new();

    internal static bool Protected(CardModel card) => card.Id.Entry is "GENETIC_ALGORITHM" or "THE_SCYTHE" or "SHOW_OFF" ||
        card.Enchantment?.Id.Entry == "GOOPY" || card.CombatState is CombatState combat && combat.Enemies.Any(c =>
            c.IsAlive && c.Monster is { Id.Entry: "THIEVING_HOPPER" } hopper && !theftFinished.TryGetValue(hopper, out _));

    private static bool Equivalent(CardModel a, CardModel b, Func<CardModel, FrozenCardOrder> rank,
        Func<CardModel, CardModel, bool> pendingEquivalent) =>
        rank(a).CompareTo(rank(b)) == 0 &&
        (!Protected(a) && !Protected(b) || ReferenceEquals(a.DeckVersion, b.DeckVersion)) &&
        pendingEquivalent(a, b);

    internal static bool Equivalent(CardModel a, CardModel b) => Equivalent(a, b,
        new CardOrder.CombatRankBatch().RoutingRank, CombatReferences.PendingEquivalent);

    internal sealed class Choice
    {
        private readonly CardModel[][] groups;
        internal Choice(IEnumerable<CardModel> eligible)
        {
            var classes = new List<List<CardModel>>();
            var byIdentity = new Dictionary<ModelId, List<List<CardModel>>>();
            var ranks = new Dictionary<CardModel, FrozenCardOrder>();
            var batch = new CardOrder.CombatRankBatch();
            CombatReferences.PendingSnapshot? pending = null;
            FrozenCardOrder Rank(CardModel card)
            {
                if (!ranks.TryGetValue(card, out var rank))
                    ranks.Add(card, rank = batch.RoutingRank(card));
                return rank;
            }
            bool PendingEquivalent(CardModel a, CardModel b) =>
                (pending ??= new(a.CombatState as CombatState)).Equivalent(a, b);
            foreach (var card in eligible)
            {
                if (!byIdentity.TryGetValue(card.Id, out var sameIdentity))
                    byIdentity.Add(card.Id, sameIdentity = []);
                var group = sameIdentity.FirstOrDefault(g => Equivalent(g[0], card, Rank, PendingEquivalent));
                if (group == null)
                {
                    group = [card];
                    sameIdentity.Add(group);
                    classes.Add(group);
                }
                else group.Add(card);
            }
            groups = classes.Select(g => g.ToArray()).ToArray();
        }

        internal void Commit(IReadOnlyCollection<CardModel> clicked, string operation)
        {
            if (clicked.Count == 0) return;
            var selected = clicked.ToHashSet();
            if (selected.Count != clicked.Count || !selected.IsSubsetOf(groups.SelectMany(g => g)))
                throw new ArgumentException("Routing selections must be distinct eligible cards.");
            var combat = (CombatState)clicked.First().CombatState!;
            var scope = CombatStateScope.Require(combat);
            CardRouting.Commit(groups, selected, scope.Selection, scope.Seed,
                id => scope.For("combat routing", operation, id), operation != "transformation",
                c => CombatCards.Info(c).Key, c => CombatCards.Info(c).Address, Reassociate);

            void Reassociate(IReadOnlyList<CardModel> physical, IReadOnlyList<CardModel> logical)
            {
                CombatReferences.Rebind(combat, physical, logical);
                CardOrder.Reassociate(physical, logical);
                CardOccurrences.Reassociate(physical, logical);
                CombatCards.Reassociate(physical, logical);
            }
        }
    }

    internal static string Operation(AbstractModel model, CardType? selectedType = null) => model.GetType().Name switch
    {
        "DecisionsDecisions" => "play",
        "TheHermit" => selectedType == CardType.Curse ? "exhaust" : "discard",
        "Acrobatics" or "DaggerThrow" or "GamblersBrew" or "GamblingChip" or "HiddenDaggers" or
            "Prepared" or "Survivor" or "ToolsOfTheTradePower" => "discard",
        "Ashwater" or "Brand" or "BurningPact" or "Cleanse" or "Purity" or "Scavenge" or
            "ToastyMittens" or "TrueGrit" or "TyrannyPower" => "exhaust",
        "Dredge" or "DropletOfPrecognition" or "ForegoneConclusionPower" or "Graveblast" or
            "Hologram" or "KiChant" or "LiquidMemories" or "LockedIn" or "NeowsFury" or
            "SecretTechnique" or "SecretWeapon" or "SeekerStrike" or "StratagemPower" or "Tutor" or "Wish" => "retrieval",
        "Armaments" => "upgrade",
        "Begone" or "Charge" or "EntropyPower" or "Florescence" or "Guards" or "Seance" => "transformation",
        _ => "choice:" + model.Id.Entry
    };

    private static bool RouteChoices(Player player) => !CombatCards.UseVanilla(player) &&
        RunManager.Instance.CardSelectorStack.GetSelector(player)?.GetType().Name != "VakuuCardSelector";

    private static async Task<CardModel?> CompleteOne(Task<CardModel?> task, Choice? choice)
    {
        var clicked = await task;
        if (clicked != null) choice?.Commit([clicked], "upgrade");
        return clicked;
    }

    [HarmonyPatch(typeof(CardSelectCmd), nameof(CardSelectCmd.FromChooseACardScreen))]
    private static class GeneratedChoice
    {
        // Keep rewritten callers observable by mods that patch this entry point later.
        private static void Postfix(IReadOnlyList<CardModel> cards, ref Task<CardModel?> __result) =>
            __result = PotionEffects.ObserveChoice(__result, cards);
    }

    [HarmonyPatch(typeof(CardSelectCmd), nameof(CardSelectCmd.FromHand))]
    private static class HandChoice
    {
        private sealed class Selection(AbstractModel source)
        {
            internal Choice? Presented;

            internal async Task<IEnumerable<CardModel>> Finish(Task<IEnumerable<CardModel>> task)
            {
                var clicked = (await task).ToArray();
                if (clicked.Length > 0)
                    (Presented ?? throw new InvalidOperationException("Missing hand selection."))
                        .Commit(clicked, Operation(source, clicked[0].Type));
                return clicked;
            }
        }

        private static readonly AsyncLocal<Selection?> pending = new();

        private static void Prefix(Player player, AbstractModel? source, out (Selection? Previous, Selection? Current) __state)
        {
            __state = (pending.Value, source != null && RouteChoices(player) ? new Selection(source) : null);
            pending.Value = __state.Current;
        }

        private static void Postfix((Selection? Previous, Selection? Current) __state, ref Task<IEnumerable<CardModel>> __result)
        {
            pending.Value = __state.Previous;
            if (__state.Current is { } current)
                __result = current.Finish(__result);
        }

        // Turn setup can add cards while FromHand awaits SignalPlayerChoiceBegun.
        [HarmonyPatch]
        private static class Presentation
        {
            private static MethodBase TargetMethod() => RewardPatches.AsyncMethod(typeof(CardSelectCmd), nameof(CardSelectCmd.FromHand));

            private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
                RewardPatches.Replace(instructions, m => m.DeclaringType == typeof(Enumerable) && m.Name == nameof(Enumerable.ToList) &&
                    m.ReturnType == typeof(List<CardModel>), AccessTools.Method(typeof(Presentation), nameof(Capture)));

            private static List<CardModel> Capture(IEnumerable<CardModel> eligible)
            {
                var cards = eligible.ToList();
                if (pending.Value is { } current)
                    current.Presented = new Choice(cards);
                return cards;
            }
        }
    }

    [HarmonyPatch(typeof(CardSelectCmd), nameof(CardSelectCmd.FromHandForUpgrade))]
    private static class UpgradeChoice
    {
        private static void Prefix(Player player, out Choice? __state) =>
            __state = RouteChoices(player) ? new(player.PlayerCombatState!.Hand.Cards.Where(c => c.IsUpgradable)) : null;
        private static void Postfix(Choice? __state, ref Task<CardModel?> __result) => __result = CompleteOne(__result, __state);
    }

    // The grid and scripted selectors can present different orders for the same draw pile.
    internal sealed class PileSelection(string operation, CardModel[] pileOrder)
    {
        private Choice? presented;
        internal void Present(IEnumerable<CardModel> shown) => presented = new(shown);
        internal Task<IEnumerable<CardModel>> SelectGrid(NCombatPileCardSelectScreen screen)
        {
            Present(screen.GetNode<NCardGrid>("%CardGrid").SortedCards);
            return screen.CardsSelected();
        }
        internal async Task<IEnumerable<CardModel>> Finish(Task<IEnumerable<CardModel>> task)
        {
            var clicked = (await task).ToArray();
            if (clicked.Length > 0)
                (presented ?? new Choice(pileOrder)).Commit(clicked, operation);
            return clicked;
        }
    }

    [HarmonyPatch]
    private static class PileChoice
    {
        private static readonly AsyncLocal<PileSelection?> pendingChoice = new();
        private static MethodBase TargetMethod() => typeof(CardSelectCmd).GetMethods().Single(m =>
            m.Name == nameof(CardSelectCmd.FromCombatPile) && m.GetParameters().Length == 5);
        private static void Prefix(CardPile pile, Player player, Func<CardModel, bool>? filter, out (PileSelection? Previous, PileSelection? Current) __state)
        {
            var current = RouteChoices(player) ? new PileSelection(Operation(source.Value
                ?? throw new InvalidOperationException("Missing combat pile choice source.")), pile.Cards.Where(c => filter?.Invoke(c) ?? true).ToArray()) : null;
            __state = (pendingChoice.Value, current);
            pendingChoice.Value = current;
        }
        private static void Postfix((PileSelection? Previous, PileSelection? Current) __state, ref Task<IEnumerable<CardModel>> __result)
        {
            pendingChoice.Value = __state.Previous;
            if (__state.Current is { } current)
                __result = current.Finish(__result);
        }

        [HarmonyPatch]
        private static class Presentation
        {
            private static MethodBase TargetMethod() => RewardPatches.AsyncMethod(typeof(CardSelectCmd), nameof(CardSelectCmd.FromCombatPile),
                PileChoice.TargetMethod().GetParameters().Select(p => p.ParameterType).ToArray());

            private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
            {
                var patched = RewardPatches.Replace(instructions, m => m.DeclaringType == typeof(ICardSelector) && m.Name == nameof(ICardSelector.GetSelectedCards),
                    AccessTools.Method(typeof(Presentation), nameof(Select)), 2);
                return RewardPatches.Replace(patched, m => m.Name == nameof(NCardGridSelectionScreen.CardsSelected),
                    AccessTools.Method(typeof(Presentation), nameof(SelectGrid)));
            }
            private static Task<IEnumerable<CardModel>> Select(ICardSelector selector, IEnumerable<CardModel> cards, int min, int max)
            {
                if (pendingChoice.Value is { } current)
                {
                    var shown = cards.ToArray();
                    current.Present(shown);
                    return selector.GetSelectedCards(shown, min, max);
                }
                return selector.GetSelectedCards(cards, min, max);
            }
            private static Task<IEnumerable<CardModel>> SelectGrid(NCombatPileCardSelectScreen screen) =>
                pendingChoice.Value?.SelectGrid(screen) ?? screen.CardsSelected();
        }
    }

    // Context follows asynchronous continuations; nested sources restore their caller's context.
    [HarmonyPatch]
    private static class SourceContext
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            string[] cards = ["Cards.Charge", "Cards.Cleanse", "Cards.CosmicIndifference", "Cards.Dredge",
                "Cards.Graveblast", "Cards.Headbutt", "Cards.Hologram", "Cards.KiChant", "Cards.LockedIn", "Cards.NeowsFury",
                "Cards.Seance", "Cards.SecretTechnique", "Cards.SecretWeapon", "Cards.SeekerStrike", "Cards.Tutor", "Cards.WahKi", "Cards.Wish"];
            return cards.Select(c => GameModels.Method(c, "OnPlay")).OfType<MethodBase>()
                .Concat(GameModels.Methods(
                    ("Potions.DropletOfPrecognition", "OnUse"),
                    ("Potions.LiquidMemories", "OnUse"),
                    ("Powers.ForegoneConclusionPower", "BeforeHandDraw"),
                    ("Powers.StratagemPower", "AfterShuffle")));
        }
        private static void Prefix(AbstractModel __instance, out AbstractModel? __state)
        {
            __state = source.Value;
            source.Value = __instance;
        }
        private static void Finalizer(AbstractModel? __state) => source.Value = __state;
    }

    [HarmonyPatch]
    private static class PlayerPlay
    {
        private static MethodBase TargetMethod() => RewardPatches.AsyncMethod(typeof(PlayCardAction), "ExecuteAction");
        [HarmonyBefore(RitsuBridge.PatchId)]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var count = 0;
            foreach (var instruction in instructions)
            {
                if (instruction.Calls(AccessTools.Method(typeof(CardModel), nameof(CardModel.SpendResources))))
                {
                    yield return new CodeInstruction(OpCodes.Dup).MoveLabelsFrom(instruction).MoveBlocksFrom(instruction);
                    yield return new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(PlayerPlay), nameof(Route)));
                    count++;
                }
                yield return instruction;
            }
            if (count != 1)
                throw new InvalidOperationException($"Expected one manual-play commitment, found {count}.");
        }
        private static void Route(CardModel card)
        {
            if (CombatCards.UseVanilla(card.Owner)) return;
            // The action has validated play/target; capture equivalence before spending changes costs.
            var eligible = card.Owner.PlayerCombatState!.Hand.Cards.Where(c => c.CanPlay(out _, out _)).ToArray();
            new Choice(eligible).Commit([card], "play");
        }
    }

    [ModelPatch("Monsters.ThievingHopper", "ThieveryMove")]
    private static class Theft
    {
        private static void Postfix(MonsterModel __instance, ref Task __result) => __result = Complete(__result, __instance);
        private static async Task Complete(Task task, MonsterModel hopper)
        {
            await task;
            theftFinished.GetValue(hopper, _ => new());
        }
    }
}
