using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.ControllerInput;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Ftue;
using MegaCrit.Sts2.Core.Nodes.Multiplayer;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;
using MegaCrit.Sts2.Core.Nodes.Screens.CustomRun;
using MegaCrit.Sts2.Core.Nodes.Screens.Dread;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Unlocks;
using MegaCrit.Sts2.addons.mega_text;

namespace Seedline;

internal static class RunContent
{
    internal static bool Covers(StartRunLobby lobby) => lobby.NetService.Type == NetGameType.Singleplayer && !SeededRunOptOut.IsMarked(lobby) &&
        lobby.GameMode is GameMode.Standard or GameMode.Dread && lobby.Modifiers.All(m => RunScope.Supports(m.Id));

    internal static void Grant(RunState run)
    {
        foreach (var player in run.Players)
        {
            var unlocks = UnlockState.all.ToSerializable();
            unlocks.WongoPoints = player.UnlockState.WongoPoints;
            AccessTools.Field(typeof(Player), "<UnlockState>k__BackingField").SetValue(player, UnlockState.FromSerializable(unlocks));
        }
        AccessTools.Property(typeof(RunState), nameof(RunState.UnlockState)).SetValue(run, UnlockState.all);
    }

    internal static string Missing(UnlockState unlocks)
    {
        var groups = new List<string>();
        void Add(string name, IEnumerable<string> items, int limit = int.MaxValue)
        {
            var names = items.Distinct().ToArray();
            if (names.Length > 0)
                groups.Add(NoticeText.Get("Group", name, string.Join(NoticeText.Get("ListSeparator"), names.Take(limit)),
                    names.Length > limit ? NoticeText.Get("More", names.Length - limit) : ""));
        }
        IEnumerable<CardModel> Cards(UnlockState state) => state.CardPools.SelectMany(p =>
            p.GetUnlockedCards(state, CardMultiplayerConstraint.SingleplayerOnly));
        IEnumerable<AncientEventModel> Ancients(UnlockState state) => state.SharedAncients.Concat(
            ModelDb.ActsByIndex.SelectMany(a => a).SelectMany(a => a.GetUnlockedAncients(state)));
        var characters = ModelDb.AllCharacters.ToArray();
        var cards = Cards(UnlockState.all).Except(Cards(unlocks)).ToArray();
        var relics = UnlockState.all.Relics.Except(unlocks.Relics).ToArray();
        var potions = UnlockState.all.Potions.Except(unlocks.Potions).ToArray();
        foreach (var character in characters)
            Add(character.Title.GetFormattedText(),
                cards.Where(c => c.Pool == character.CardPool).Select(c => c.Title)
                    .Concat(relics.Where(r => r.Pool == character.RelicPool).Select(r => r.Title.GetFormattedText()))
                    .Concat(potions.Where(p => p.Pool == character.PotionPool).Select(p => p.Title.GetFormattedText())), 5);
        Add(NoticeText.Get("ColorlessCards"), cards.Where(c => characters.All(character => c.Pool != character.CardPool)).Select(c => c.Title), 5);
        Add(NoticeText.Get("SharedRelics"), relics.Where(r => characters.All(character => r.Pool != character.RelicPool)).Select(r => r.Title.GetFormattedText()), 5);
        Add(NoticeText.Get("SharedPotions"), potions.Where(p => characters.All(character => p.Pool != character.PotionPool)).Select(p => p.Title.GetFormattedText()), 5);
        Add(NoticeText.Get("Acts"), ModelDb.ActsByIndex.SelectMany(a => a).Where(a => !a.IsUnlocked(unlocks)).Select(a => a.Title.GetFormattedText()));
        Add(NoticeText.Get("Ancients"), Ancients(UnlockState.all).Except(Ancients(unlocks)).Select(a => a.Title.GetFormattedText()));
        var revealed = unlocks.ToSerializable().UnlockedEpochs.ToHashSet(StringComparer.Ordinal);
        Add(NoticeText.Get("Events"), new[] { ("EVENT1_EPOCH", "Event1Epoch"), ("EVENT2_EPOCH", "Event2Epoch"), ("EVENT3_EPOCH", "Event3Epoch") }
            .Where(e => !revealed.Contains(e.Item1))
            .SelectMany(e => GameModels.StaticProperty<IEnumerable<EventModel>>($"MegaCrit.Sts2.Core.Timeline.Epochs.{e.Item2}", "Events") ?? [])
            .Select(e => e.Title.GetFormattedText()));
        return string.Join("\n\n", groups);
    }

    internal static NVerticalPopup Notice(string missing, Action<bool> proceed)
    {
        var popup = NGenericPopup.Create() ?? throw new InvalidOperationException("Seedline notice could not be created.");
        NModalContainer.Instance!.Add(popup);
        var panel = popup.GetNode<NVerticalPopup>("VerticalPopup");
        panel.SetText(NoticeText.Get("Title"), NoticeText.Get("Body"));
        var body = panel.GetNode<MegaRichTextLabel>("Description");
        body.AutoSizeEnabled = false;
        body.ScrollActive = false;
        body.Call("SetFontSize", 24);
        body.AnchorBottom = 0;
        body.OffsetTop = 126;
        body.OffsetBottom = body.OffsetTop + Math.Max(112, body.GetContentHeight());

        var toggle = new ComparisonButton
        {
            Name = "ToggleContent",
            Flat = true,
            FocusMode = Control.FocusModeEnum.All,
            MouseDefaultCursorShape = Control.CursorShape.PointingHand
        };
        panel.AddChild(toggle);
        toggle.AddThemeFontOverride("font", body.GetThemeFont("normal_font"));
        toggle.AddThemeFontSizeOverride("font_size", body.GetThemeFontSize("normal_font_size"));
        var gold = panel.GetNode<MegaLabel>("Header").GetThemeColor("font_color");
        toggle.AddThemeColorOverride("font_color", gold);
        foreach (var state in new[] { "focus", "hover", "pressed" })
            toggle.AddThemeStyleboxOverride(state, new StyleBoxEmpty());

        var list = (MegaRichTextLabel)body.Duplicate((int)Node.DuplicateFlags.Scripts);
        list.Name = "AdditionalContent";
        list.Text = missing;
        list.ScrollActive = true;
        list.FocusMode = Control.FocusModeEnum.All;
        panel.AddChild(list);
        list.GuiInput += input =>
        {
            // Page through the list with the D-pad. At either end, let focus leave normally.
            if (input.IsAction(MegaInput.select)) list.AcceptEvent();
            var direction = input.IsActionPressed(MegaInput.down) ? 1 : input.IsActionPressed(MegaInput.up) ? -1 : 0;
            if (direction == 0) return;
            var scroll = list.GetVScrollBar();
            var before = scroll.Value;
            scroll.Value += direction * scroll.Page * .8;
            if (scroll.Value != before) list.AcceptEvent();
        };

        var hideNotice = new LabeledTickbox
        {
            Name = "DontShowAgain",
            AccessibilityName = NoticeText.Get("DontShowAgain"),
            CaptionStyle = body
        };
        panel.AddChild(hideNotice);
        hideNotice.IsTicked = false;
        hideNotice.Size = hideNotice.GetCombinedMinimumSize();

        panel.YesButton.FocusMode = panel.NoButton.FocusMode = Control.FocusModeEnum.All;
        panel.YesButton.FocusNeighborTop = panel.NoButton.FocusNeighborTop = hideNotice.GetPath();
        hideNotice.FocusNeighborBottom = panel.YesButton.GetPath();
        list.FocusNeighborTop = toggle.GetPath();
        list.FocusNeighborBottom = hideNotice.GetPath();

        // The native panel is a TextureRect. Keep its width and center when the list opens.
        panel.Set("stretch_mode", (int)TextureRect.StretchModeEnum.Scale);
        var center = panel.GetRect().GetCenter();
        void SetExpanded(bool expanded)
        {
            toggle.AccessibilityName = NoticeText.Get(expanded ? "HideContent" : "ShowContent");
            toggle.Text = (expanded ? "▼  " : "▶  ") + toggle.AccessibilityName;
            toggle.Size = new(toggle.GetCombinedMinimumSize().X + 20, 48);
            toggle.Position = new((panel.Size.X - toggle.Size.X) / 2, body.OffsetBottom + 16);
            list.Visible = expanded;
            list.OffsetTop = toggle.GetRect().End.Y + 12;
            list.OffsetBottom = list.OffsetTop + (expanded ? Math.Min(180, list.GetContentHeight()) : 0);
            hideNotice.Position = new((panel.Size.X - hideNotice.Size.X) / 2, list.OffsetBottom + 12);
            panel.Size = new(panel.Size.X, hideNotice.GetRect().End.Y + 176);
            panel.Position = center - panel.Size / 2;
            toggle.FocusNeighborBottom = expanded ? list.GetPath() : hideNotice.GetPath();
            hideNotice.FocusNeighborTop = expanded ? list.GetPath() : toggle.GetPath();
        }
        SetExpanded(false);
        toggle.Pressed += () => SetExpanded(!list.Visible);
        panel.InitYesButton(NProceedButton.ProceedLoc, _ => proceed(hideNotice.IsTicked));
        panel.InitNoButton(new LocString("main_menu_ui", "GENERIC_POPUP.cancel"), _ => { });
        panel.YesButton.GrabFocus();
        return panel;
    }
}

[HarmonyPatch(typeof(StartRunLobby), "GetUnlockState")]
internal static class LobbyContentPatch
{
    private static void Postfix(StartRunLobby __instance, ref UnlockState __result)
    {
        if (RunContent.Covers(__instance))
            __result = UnlockState.all;
    }
}

[HarmonyPatch(typeof(StartRunLobby), "BeginRunLocally")]
internal static class LobbyActSelectionPatch
{
    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
        // GetRandomList's multiplayer flag skips local act discovery. Keep its normal seeded draw and unlock filtering.
        new CodeMatcher(instructions)
            .MatchStartForward(new CodeMatch(OpCodes.Call, AccessTools.Method(typeof(ActModel), nameof(ActModel.GetRandomList))))
            .ThrowIfInvalid("Expected the lobby act selection call.")
            .Insert(new CodeInstruction(OpCodes.Ldarg_0), CodeInstruction.Call(typeof(RunContent), nameof(RunContent.Covers)),
                new CodeInstruction(OpCodes.Or))
            .InstructionEnumeration();
}

[HarmonyPatch]
internal static class ContentNoticePatch
{
    private static readonly ConditionalWeakTable<StartRunLobby, object> accepted = new();
    private static IEnumerable<MethodBase> TargetMethods() =>
    [
        AccessTools.Method(typeof(NCharacterSelectScreen), "OnEmbarkPressed"),
        AccessTools.Method(typeof(NDreadScreen), "OnEmbarkPressed"),
        AccessTools.Method(typeof(NCustomRunScreen), "OnEmbarkPressed")
    ];

    internal static bool Prefix(Control __instance, StartRunLobby ____lobby, MethodBase __originalMethod)
    {
        if (!RunContent.Covers(____lobby))
            return true;
        if (NModalContainer.Instance!.OpenModal is { } modal && modal is not NAcceptTutorialsFtue)
            return false;
        if (accepted.TryGetValue(____lobby, out _))
            return true;
        var storage = ModStorage.For(ModEntry.Id);
        var preference = $"{UserDataPathProvider.GetProfileDir(SaveManager.Instance.CurrentProfileId)}/hide-content-notice.json";
        if (storage.ReadText(preference) == "true")
            return true;
        var missing = RunContent.Missing(UnlockState.FromSerializable(____lobby.LocalPlayer.unlockState));
        if (missing.Length == 0)
            return true;
        RunContent.Notice(missing, hideNotice =>
        {
            if (hideNotice)
                storage.WriteText(preference, "true");
            accepted.AddOrUpdate(____lobby, new object());
            // Let the popup close before the game's tutorial prompt or transition opens.
            Callable.From(() =>
            {
                if (GodotObject.IsInstanceValid(__instance) && __instance.IsInsideTree())
                    __originalMethod.Invoke(__instance, [null]);
            }).CallDeferred();
        });
        return false;
    }
}
