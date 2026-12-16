using System.Text.Json.Nodes;
using Godot;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using Seedline;
using static Seedline.NoticeText;

public static partial class Probe
{
    private static async Task CheckRewardOrdinals(Control screen, JsonObject[] pair)
    {
        async Task<Control> Room(int act, int point, string name, int side = 0)
        {
            var column = RunComparisonData.RouteColumns(pair[0], pair[1], act).Single(c => (side == 0 ? c.A : c.B) == point);
            var node = column.Shared ? $"SharedMap_{act}_{column.Index}" : $"MapHover{side}_{act}_{point}";
            await Hover(Descendants(screen).OfType<Control>().Single(c => c.Name == node), name + "-room");
            return NGame.Instance!.HoverTipsContainer!.GetNode<Control>($"RoomDetails/RoomPanel{side}");
        }

        static async Task Inspect(Control owner, string name, params string[] expected)
        {
            Move(owner.GetGlobalRect().GetCenter());
            await Screenshot(name, .3);
            var tip = Descendants(NGame.Instance!.HoverTipsContainer!).OfType<NHoverTipSet>()
                .Single(t => t.IsVisibleInTree() && !t.IsQueuedForDeletion());
            var panel = tip.GetNode("textHoverTipContainer").GetChild<Control>(0);
            var body = panel.GetNode<RichTextLabel>("%Description").GetParsedText();
            Check(expected.All(body.Contains), $"{name} shows {string.Join(", ", expected)} in {body}");
            Check(owner.GetViewportRect().Encloses(panel.GetGlobalRect()) && !panel.GetGlobalRect().Intersects(owner.GetGlobalRect()),
                $"{name} is on screen beside its owner");
        }

        static Control Reward(Control room, int index) =>
            room.FindChild("RoomRewards", true, false).GetChild<Control>(index);

        static Control Stock(Control room, int row, int index) =>
            room.FindChild("ShopShelves", true, false).GetChild(4).GetChild(row).GetChild(index).GetChild<Control>(0);

        await Inspect(Reward(await Room(0, 10, "relic-elite"), 0), "relic-elite", Comparison("Reward pool"),
            Comparison("{0} · Relic {1}", Comparison("Uncommon"), 2));
        await Inspect(Stock(await Room(0, 3, "relic-shop"), 0, 0), "relic-shop", Comparison("Shop pool"),
            Comparison("{0} · Relic {1}", Comparison("Rare"), 1));
        await Inspect(Stock(await Room(1, 3, "relic-exclusive"), 0, 2), "relic-exclusive", Comparison("Shop pool"),
            Comparison("{0} · Relic {1}", Comparison("Shop only"), 2));

        await Inspect(Reward(await Room(0, 1, "potion-first"), 0), "potion-first", Comparison("Reward pool"),
            Comparison("{0} · Potion {1}", Comparison("Common"), 1));
        await Inspect(Reward(await Room(0, 10, "potion-elite"), 1), "potion-elite", Comparison("Reward pool"),
            Comparison("{0} · Potion {1}", Comparison("Common"), 3));
        await Inspect(Stock(await Room(2, 2, "potion-shop"), 1, 1), "potion-shop", Comparison("Shop pool"),
            Comparison("{0} · Potion {1}", Comparison("Common"), 8));

        static Control Gain(Control room) => Descendants(room.FindChild("RoomVitals", true, false))
            .OfType<Control>().Single(c => c.AccessibilityName == Comparison("Gained"));

        await Inspect(Gain(await Room(0, 1, "gold-normal")), "gold-normal",
            Comparison("{0} · Reward {1} · {2} gold", Comparison("Normal fight"), 1, 10));
        await Inspect(Gain(await Room(0, 10, "gold-elite")), "gold-elite",
            Comparison("{0} · Reward {1} · {2} gold", Comparison("Elite"), 1, 38));
        await Inspect(Gain(await Room(1, 1, "gold-next-act")), "gold-next-act",
            Comparison("{0} · Reward {1} · {2} gold", Comparison("Normal fight"), 6, 20));
        var blocked = (await Room(0, 6, "gold-blocked", 1)).FindChild("RoomVitals", true, false);
        await Inspect(blocked.GetChild<Control>(1), "gold-blocked",
            Comparison("{0} · Reward {1} · {2} gold", Comparison("Normal fight"), 2, 10));

        await Inspect(Reward(await Room(0, 9, "chest-relic"), 0), "chest-relic", Comparison("Chest {0}", 1),
            Comparison("{0} · Relic {1}", Comparison("Uncommon"), 1));
        await Inspect(Gain(await Room(0, 9, "chest-gold")), "chest-gold",
            Comparison("{0} · {1} gold", Comparison("Chest {0}", 1), 46));
        await Inspect(Reward(await Room(1, 8, "chest-second"), 0), "chest-second", Comparison("Chest {0}", 2),
            Comparison("{0} · Relic {1}", Comparison("Common"), 1));
    }
}
