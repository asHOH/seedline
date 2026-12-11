using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Enchantments;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Enchantments;
using MegaCrit.Sts2.Core.Models.Events;

namespace Seedline.Checks;

public static partial class Checks
{
    private static void CheckCardOrdering(Player player)
    {
        Assert(CardOrder.CaptureIdentity(ModelDb.Card<Zap>()).Category == 6 &&
            CardOrder.CapturePermanent(ModelDb.Card<Zap>()).Category == 6,
            "Zap ranks as Other Basic rather than Other Attack");

        Assert(CardOrder.CaptureIdentity(ModelDb.Card<SteadyCadence>()).Category == 9,
            "Steady Cadence ranks as a Conditional even without held melodies");

        Assert(CardOrder.Permanent.Compare(ModelDb.Card<Backflip>(), ModelDb.Card<DodgeAndRoll>()) > 0 &&
            CardOrder.Permanent.Compare(ModelDb.Card<DarkEmbrace>(), ModelDb.Card<Envenom>()) > 0 &&
            CardOrder.Permanent.Compare(ModelDb.Card<CalculatedGamble>(), ModelDb.Card<Rage>()) > 0,
            "immediate, power-mediated and discard-and-draw effects rank before alphabetical tie-breaks");

        foreach (var (card, tier) in new (CardModel, int)[]
        {
            (ModelDb.Card<WahKi>(), 0), (ModelDb.Card<Ennui>(), 1), (ModelDb.Card<MachineLearning>(), 1),
            (ModelDb.Card<Predator>(), 1), (ModelDb.Card<DarkEmbrace>(), 1), (ModelDb.Card<Glow>(), 2),
            (ModelDb.Card<CompileDriver>(), 2), (ModelDb.Card<CalculatedGamble>(), 2)
        })
            Assert(CardOrder.Draws(card) == tier, $"{card.Id.Entry}: draw classification uses tier {tier}");

        var absent = player.RunState.CreateCard<Royalties>(player);
        var delayed = player.RunState.CreateCard<MachineLearning>(player);
        var present = player.RunState.CreateCard<Ennui>(player);
        CardCmd.Enchant<Swift>(present, 1);
        Assert(CardOrder.Draws(present) == 2 && CardOrder.Permanent.Compare(absent, delayed) < 0 &&
            CardOrder.Permanent.Compare(delayed, present) < 0,
            "absent < only delayed < present outranks identity order for equal-cost Rare Powers");
        present.Enchantment!.Status = EnchantmentStatus.Disabled;
        Assert(CardOrder.Draws(present) == 1 && CardOrder.Permanent.Compare(present, delayed) < 0,
            "expired Swift leaves delayed draw in its original tier");

        var mad = (MadScience)player.RunState.CreateCard<MadScience>(player);
        mad.TinkerTimeType = CardType.Skill;
        foreach (var rider in Enum.GetValues<TinkerTime.RiderEffect>())
        {
            mad.TinkerTimeRider = rider;
            Assert(CardOrder.Draws(mad) == (rider == TinkerTime.RiderEffect.Wisdom ? 2 : 0) &&
                CardOrder.Draws(mad.CanonicalInstance) == 0 && CardOrder.Identity.Compare(mad, ModelDb.Card<MadScience>()) == 0,
                $"Mad Science {rider}: only Wisdom draws, while identity order remains unconfigured");
        }
        mad.TinkerTimeRider = TinkerTime.RiderEffect.Chaos;
        CardCmd.Enchant<Swift>(mad, 1);
        Assert(CardOrder.Draws(mad) == 2, "active Swift promotes non-Wisdom Mad Science to immediate draw");
        mad.Enchantment!.Status = EnchantmentStatus.Disabled;
        Assert(CardOrder.Draws(mad) == 0, "expired Swift leaves non-Wisdom Mad Science without draw");
        var zeroDraw = player.RunState.CreateCard<Glow>(player);
        zeroDraw.DynamicVars.Cards.BaseValue = 0;
        Assert(CardOrder.Draws(zeroDraw) == 2, "zero-amount immediate draw still ranks as present");

        var strikes = player.Deck.Cards.Where(c => c.Id.Entry == "STRIKE_IRONCLAD").Take(2).ToArray();
        Assert(CardOrder.Equivalence(strikes[0]) == CardOrder.Equivalence(strikes[1]) &&
            CardOrder.Permanent.Compare(strikes[0], strikes[1]) != 0 && CardOrder.Identity.Compare(strikes[0], strikes[1]) == 0,
            "equivalence and identity ordering ignore the occurrence tie-break used for permanent processing");

        var first = player.RunState.CreateCard<Bash>(player);
        var second = player.RunState.CreateCard<Bash>(player);
        var frozen = CardOrder.CapturePermanent(first);
        var unchanged = CardOrder.CapturePermanent(second);
        CardCmd.Upgrade(first);
        Assert(CardOrder.Equivalence(first) != CardOrder.Equivalence(second) && CardOrder.Permanent.Compare(first, second) > 0 &&
            CardOrder.Identity.Compare(first, second) == 0 && frozen.CompareTo(unchanged) == 0,
            "identity order uses base properties while captured permanent order survives later upgrades");
        CardCmd.Upgrade(second);
        CardCmd.Enchant<Swift>(first, 1);
        Assert(CardOrder.Equivalence(first) != CardOrder.Equivalence(second) && CardOrder.Identity.Compare(first, second) == 0,
            "permanent equivalence includes enchantment identity while identity order excludes it");
        CardCmd.Enchant<Swift>(second, 2);
        Assert(CardOrder.Equivalence(first) != CardOrder.Equivalence(second),
            "different enchantment amounts split permanent equivalence classes");

        var dowsing = player.RunState.CreateCard<Dowsing>(player);
        var freshDowsing = player.RunState.CreateCard<Dowsing>(player);
        dowsing.RoomsEntered = 3;
        Assert(CardOrder.Equivalence(dowsing) != CardOrder.Equivalence(freshDowsing) &&
            CardOrder.Permanent.Compare(dowsing, freshDowsing) == 0,
            "Dowsing progress splits routing equivalence without changing processing rank");

        CardModel[] batch = [second, strikes[1], freshDowsing, first, strikes[0], dowsing];
        Assert(batch.OrderBy(CardOrder.CapturePermanent).SequenceEqual(batch.OrderBy(c => c, CardOrder.Permanent)) &&
            batch.OrderBy(CardOrder.CaptureIdentity).SequenceEqual(batch.OrderBy(c => c, CardOrder.Identity)),
            "captured sort keys preserve permanent address ties and stable identity ties across differing card states");
    }
}
