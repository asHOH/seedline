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
    private static readonly AsyncLocal<string?> pileOperation = new();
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

    internal static string HandOperation(AbstractModel model, CardType? selectedType = null) => model.GetType().Name switch
    {
        "DecisionsDecisions" => "play",
        "TheHermit" => selectedType == CardType.Curse ? "exhaust" : "discard",
        "Acrobatics" or "DaggerThrow" or "GamblersBrew" or "GamblingChip" or "HiddenDaggers" or
            "Prepared" or "Survivor" or "ToolsOfTheTradePower" => "discard",
        "Ashwater" or "Brand" or "BurningPact" or "Purity" or "Scavenge" or
            "ToastyMittens" or "TrueGrit" or "TyrannyPower" => "exhaust",
        "Armaments" => "upgrade",
        "Begone" or "EntropyPower" or "Florescence" or "Guards" => "transformation",
        _ => "choice:" + model.Id.Entry
    };

    private static bool RouteChoices(Player player) => !CombatCards.UseVanilla(player) &&
        RunManager.Instance.CardSelectorStack.GetSelector(player)?.GetType().Name != "VakuuCardSelector";

    // Turn hooks can change a pile before a selector opens or while it's open.
    // Keep eligibility live until confirmation, before the source moves any cards.
    private static IEnumerable<CardModel> Eligible(CardPile pile, Func<CardModel, bool>? filter) =>
        filter == null ? pile.Cards : pile.Cards.Where(filter);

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
        private static void Prefix(Player player, Func<CardModel, bool>? filter, AbstractModel? source, out IEnumerable<CardModel>? __state) =>
            __state = source != null && RouteChoices(player) ? Eligible(player.PlayerCombatState!.Hand, filter) : null;
        private static void Postfix(AbstractModel? source, IEnumerable<CardModel>? __state, ref Task<IEnumerable<CardModel>> __result)
        {
            if (__state != null && source != null)
                __result = Finish(__result, __state, source);
        }

        private static async Task<IEnumerable<CardModel>> Finish(Task<IEnumerable<CardModel>> task, IEnumerable<CardModel> eligible, AbstractModel source)
        {
            var clicked = (await task).ToArray();
            if (clicked.Length > 0)
                new Choice(eligible).Commit(clicked, HandOperation(source, clicked[0].Type));
            return clicked;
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
    internal sealed class PileSelection(string operation, IEnumerable<CardModel> eligible)
    {
        private IReadOnlyList<CardModel>? presented;
        internal void Present(IReadOnlyList<CardModel> shown) => presented = shown;
        internal Task<IEnumerable<CardModel>> SelectGrid(NCombatPileCardSelectScreen screen)
        {
            Present(screen.GetNode<NCardGrid>("%CardGrid").SortedCards);
            return screen.CardsSelected();
        }
        internal async Task<IEnumerable<CardModel>> Finish(Task<IEnumerable<CardModel>> task)
        {
            var clicked = (await task).ToArray();
            if (clicked.Length > 0)
            {
                // The grid refreshes SortedCards in place, but can auto-confirm a shrinking pile before refreshing.
                var shown = presented?.Intersect(eligible) ?? eligible;
                new Choice(shown).Commit(clicked, operation);
            }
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
            var current = RouteChoices(player) ? new PileSelection(pileOperation.Value
                ?? throw new InvalidOperationException("Missing combat pile choice source."), Eligible(pile, filter)) : null;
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
    internal static class SourceContext
    {
        internal static readonly IReadOnlyDictionary<MethodBase, string> Operations;

        static SourceContext()
        {
            var operations = new Dictionary<MethodBase, string>();
            void Register(string? operation, string method, params string[] models)
            {
                foreach (var model in models)
                    if (GameModels.Method(model, method) is { } target)
                        operations.Add(target, operation ?? "choice:" + ModelDb.GetId(target.DeclaringType!).Entry);
            }
            Register("retrieval", "OnPlay", "Cards.Dredge", "Cards.Graveblast", "Cards.Hologram", "Cards.KiChant",
                "Cards.LockedIn", "Cards.NeowsFury", "Cards.SecretTechnique", "Cards.SecretWeapon", "Cards.SeekerStrike", "Cards.Tutor", "Cards.Wish");
            Register("retrieval", "OnUse", "Potions.DropletOfPrecognition", "Potions.LiquidMemories");
            Register("retrieval", "BeforeHandDraw", "Powers.ForegoneConclusionPower");
            Register("retrieval", "AfterShuffle", "Powers.StratagemPower");
            Register("exhaust", "OnPlay", "Cards.Cleanse");
            Register("transformation", "OnPlay", "Cards.Charge", "Cards.Seance");
            Register(null, "OnPlay", "Cards.CosmicIndifference", "Cards.Headbutt", "Cards.WahKi");
            Operations = operations;
        }

        private static IEnumerable<MethodBase> TargetMethods() => Operations.Keys;
        private static void Prefix(MethodBase __originalMethod, out string? __state)
        {
            __state = pileOperation.Value;
            pileOperation.Value = Operations[__originalMethod];
        }
        private static void Finalizer(string? __state) => pileOperation.Value = __state;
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
            // The action already validated the clicked card. Only other playable copies can route to it.
            var eligible = card.Owner.PlayerCombatState!.Hand.Cards
                .Where(c => c.Id == card.Id && (ReferenceEquals(c, card) || c.CanPlay(out _, out _))).ToArray();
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
