using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Potions;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Potions;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Runs;
using RandomForeseer.Api;
using static Seedline.Checks.ForeseerProviders;

namespace Seedline.Checks;

public static partial class Checks
{
    private static async Task CheckForeseerRareRestocks()
    {
        var run = StartGoldRun(mode: GameMode.Dread, seed: "RESTOCK4892");
        var player = run.Players[0];
        player.Gold = 1000;
        var shop = OpenForeseerShop(run);
        var slot = shop.PotionEntries[1];
        var attempts = Attempts;
        Assert(ForeseerTips(slot).Count == 0 && Attempts == attempts, "no restock without Courier");
        player.AddRelicInternal(ModelDb.Relic<TheCourier>().ToMutable());
        player.AddRelicInternal(ModelDb.Relic<MembershipCard>().ToMutable());
        player.Gold = slot.Cost - 1;
        Assert(ForeseerTips(slot).Count == 0 && Attempts == attempts, "an unaffordable slot skips prediction");
        player.Gold = 1000;
        var sozu = ModelDb.Relic<Sozu>().ToMutable();
        player.AddRelicInternal(sozu);
        Assert(ForeseerTips(slot).Count == 0 && Attempts == attempts, "Sozu vetoes the purchase before prediction");
        player.RemoveRelicInternal(sozu);

        // Fixed independently from the Courier entry addresses. The third draw switches rarity supplies.
        (PotionModel Potion, int Price, int Ordinal, int Slot)[] expected =
        [
            (ModelDb.Potion<SoldiersStew>(), 104, 0, 1),
            (ModelDb.Potion<EntropicBrew>(), 99, 1, 2),
            (ModelDb.Potion<Ashwater>(), 76, 0, 0)
        ];
        Assert(shop.PotionEntries[0].Model is SoldiersStew, "the next restock duplicates another stocked potion");
        var before = ForeseerState(run);
        var constructor = AccessTools.Constructor(typeof(PotionRestockContext), [typeof(MerchantPotionEntry), typeof(IReadOnlyList<PotionModel>)]);
        PotionRestockContext Context(PotionModel[] options) => (PotionRestockContext)constructor.Invoke([slot, options]);
        var pool = PotionFactory.GetPotionOptions(player).Reverse().ToArray();
        Assert(InstalledRun(run)!.RestockPotion(Context(pool.Where(p => p.Rarity != PotionRarity.Rare).ToArray())).Kind == DecisionKind.Unsupported,
            "the embedded provider omits an unavailable rarity instead of requesting a vanilla draw");
        var sequence = InstalledRun(run)!;
        foreach (var (potion, price, _, _) in expected)
        {
            var result = sequence.RestockPotion(Context(pool));
            Assert(result.Kind == DecisionKind.Handled && ReferenceEquals(result.Value.Potion, potion) && result.Value.PriceBeforeModifiers == price,
                $"one provider advances to canonical {potion.Id.Entry} at {price} despite reversed candidates");
        }
        Assert(before.SequenceEqual(ForeseerState(run)), "private restocks leave live supplies and trace unchanged");

        foreach (var (potion, price, ordinal, index) in expected)
        {
            var discounted = (int)(price * 0.4m);
            before = ForeseerState(run);
            foreach (var entry in shop.PotionEntries)
            {
                var text = ForeseerOffer(entry, "once", first: false);
                Assert((Offers[^1].Id, Offers[^1].Price) == (potion.Id.Entry, price) &&
                    text.Contains($"[blue]{discounted}[/blue]", StringComparison.Ordinal),
                    "all three slots share the next Courier draw and apply both discounts once");
            }
            Assert(before.SequenceEqual(ForeseerState(run)), "hovering every slot leaves the next restock available");
            var purchase = shop.PotionEntries[index];
            if (potion is Ashwater)
            {
                // RF previews a full belt because the player can discard before buying.
                player = run.Players[0];
                var gold = player.Gold;
                var stocked = purchase.Model;
                Assert(!player.HasOpenPotionSlots && !await purchase.OnTryPurchaseUnsynchronized(shop, ignoreCost: false) &&
                    purchase.Model == stocked && player.Gold == gold && before.SequenceEqual(ForeseerState(run)),
                    "a full belt blocks the purchase without consuming the forecast");
                await PotionCmd.Discard(player.Potions.First());
                ForeseerOffer(purchase, "once", first: false);
                Assert((Offers[^1].Id, Offers[^1].Price) == (potion.Id.Entry, price), "freeing a slot preserves the forecast");
            }
            Assert(await purchase.OnTryPurchaseUnsynchronized(shop, ignoreCost: false) &&
                purchase.Model!.CanonicalInstance == potion && purchase.Cost == discounted &&
                RewardEntries.Find(purchase.Model)?.Address == RandomAddress.For("potion identity", "Courier", potion.Rarity.ToString()).At(ordinal).Key,
                $"purchasing slot {index} delivers {potion.Rarity} entry {ordinal} at the predicted final price");
            if (potion is SoldiersStew)
            {
                run = await ReloadForeseerRun(run);
                shop = OpenForeseerShop(run);
            }
        }
        RunManager.Instance.CleanUp();
    }
}
