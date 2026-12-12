using System.Text.Json.Nodes;
using Godot;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using static Seedline.NoticeText;

namespace Seedline;

internal sealed partial class RunComparisonScreen
{
    private sealed record OfferLink(PanelContainer Frame, Godot.Button Button, string Caption, string Hint);
    private sealed record Inspection(Visit Visit, int Scroll, int? HpScroll, JsonObject? Selected);
    private readonly Stack<Inspection[]> jumps = new();
    private readonly JsonObject?[] highlightedOffers = new JsonObject?[2];

    private VBoxContainer LinkOffer(VBoxContainer body, JsonObject offer, Visit origin, Dictionary<JsonObject, OfferLink> links)
    {
        if (rewardMatches?.CardOffer(offer)?.Other is not { } match) return body;
        var side = 1 - origin.Side;
        var run = runs[side == 0 ? left.Selected : right.Selected];
        var acts = run.History.MapPointHistory;
        if ((uint)match.Act >= acts.Count || (uint)match.Point >= acts[match.Act].Count) return body;
        var target = new Visit(run, side, match.Act, match.Point);
        int floor = acts.Take(match.Act).Sum(a => a.Count) + match.Point + 1;

        var frame = new PanelContainer { Name = "LinkedOffer" };
        frame.AddThemeStyleboxOverride("panel", ItemStyle());
        body.AddChild(frame);
        var row = Row(6);
        frame.AddChild(row);
        var cards = Column(5);
        row.AddChild(cards);
        var caption = Comparison("Floor {0}", floor);
        var link = Button(caption, "JumpToOffer");
        var hint = Comparison("Show matching offer on floor {0}", floor);
        link.AccessibilityName = link.TooltipText = hint;
        link.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        link.CustomMinimumSize = new(92, 38);
        link.AddThemeFontSizeOverride("font_size", 17);
        link.AddThemeColorOverride("font_color", side == 0 ? Gold : Blue);
        var normal = Panel(Ink, side == 0 ? LeftOutline : RightOutline);
        normal.ContentMarginTop = normal.ContentMarginBottom = normal.ContentMarginLeft = normal.ContentMarginRight = 4;
        link.AddThemeStyleboxOverride("normal", normal);
        link.Pressed += () =>
        {
            if (highlightedOffers[origin.Side] == offer) ReturnFromOffer();
            else JumpToOffer(origin, offer, target, match.Record);
        };
        row.AddChild(link);
        links.Add(offer, new(frame, link, caption, hint));
        return cards;
    }

    private void HighlightOffer(int side, JsonObject? offer)
    {
        var links = pins[side]?.Links;
        if (highlightedOffers[side] is { } old && links?.GetValueOrDefault(old) is { } previous)
        {
            previous.Frame.AddThemeStyleboxOverride("panel", ItemStyle());
            previous.Button.Text = previous.Caption;
            previous.Button.AccessibilityName = previous.Button.TooltipText = previous.Hint;
        }
        highlightedOffers[side] = offer;
        if (offer == null || links?.GetValueOrDefault(offer) is not { } link) return;
        var style = ItemStyle(side == 0 ? Gold : Blue);
        style.BgColor = new Color(Ink, .75f);
        link.Frame.AddThemeStyleboxOverride("panel", style);
        link.Button.Text = link.Button.AccessibilityName = link.Button.TooltipText = Comparison("Back");
    }

    private void ClearJumps()
    {
        scrollRequest++;
        jumps.Clear();
        HighlightOffer(0, null);
        HighlightOffer(1, null);
    }

    private void JumpToOffer(Visit origin, JsonObject offer, Visit target, JsonObject counterpart)
    {
        // A null HP offset means the history was closed. Keep no references to replaced panels.
        var visible = pinnedBox == null ? previews.AsEnumerable() : pins.OfType<Pin>();
        jumps.Push(visible.Select(p => new Inspection(p.Visit, p.Scroll.ScrollVertical,
            p.HpHistory is { Visible: true } hp ? hp.ScrollHorizontal : null, highlightedOffers[p.Visit.Side])).ToArray());
        ClearRoomDetails();
        NHoverTipSet.Clear();
        SetPin(origin.Side, origin);
        SetPin(target.Side, target);
        HighlightOffer(origin.Side, offer);
        HighlightOffer(target.Side, counterpart);
        ScrollAfterLayout(null);
    }

    private bool ReturnFromOffer()
    {
        if (!jumps.TryPop(out var previous)) return false;
        for (int side = 0; side < 2; side++)
        {
            var view = previous.FirstOrDefault(v => v.Visit.Side == side);
            SetPin(side, view?.Visit);
            if (pins[side] is { HpHistory: { } hp } pin && hp.Visible != view?.HpScroll.HasValue)
                pin.Panel.FindChild("HpHistoryToggle", true, false).EmitSignal(BaseButton.SignalName.Pressed);
            HighlightOffer(side, view?.Selected);
        }
        ScrollAfterLayout(previous);
        return true;
    }

    private int scrollRequest;
    private async void ScrollAfterLayout(Inspection[]? restore)
    {
        // A new room's scroll range isn't known until the container has sorted its children.
        int request = ++scrollRequest;
        await root.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        if (request != scrollRequest || !GodotObject.IsInstanceValid(root) || !root.IsInsideTree()) return;
        foreach (var pin in pins.OfType<Pin>())
        {
            var side = pin.Visit.Side;
            if (restore?.FirstOrDefault(v => v.Visit == pin.Visit) is { } prior)
            {
                if (prior.HpScroll is { } x && pin.HpHistory is { } hp) hp.ScrollHorizontal = x;
                pin.Scroll.ScrollVertical = prior.Scroll;
            }
            else if (highlightedOffers[side] is { } offer && pin.Links.TryGetValue(offer, out var link))
                pin.Scroll.EnsureControlVisible(link.Frame);
        }
    }
}
