using System.Diagnostics;
using System.Text.Json;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Unlocks;
using Seedline;
using SpireAdvisor;
using SpireAdvisor.Game;
using SpireHost.Driver;

[ModInitializer(nameof(Initialize))]
public static class Probe
{
    private sealed record Request(string seed, int ascension, string[] acts, string[] picks, int stopFloor,
        int start, int count, string neow, string firstPotion);
    private static readonly string Root = System.Environment.GetEnvironmentVariable("GENERATION_ROOT")
        ?? throw new InvalidOperationException("Missing isolated profile");
    private static readonly List<object> choices = [];
    private static readonly HashSet<string> pending = [];
    private static RunState run = null!;
    private static SceneTree Tree => (SceneTree)Engine.GetMainLoop();
    private static SignalAwaiter Delay(double seconds) =>
        Tree.ToSignal(Tree.CreateTimer(seconds, true, false, true), SceneTreeTimer.SignalName.Timeout);

    public static void Initialize() => _ = Start();

    private static async Task Start()
    {
        try
        {
            if (!Path.GetFullPath(OS.GetUserDataDir()).StartsWith(Root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Game profile not isolated");
            var request = JsonSerializer.Deserialize<Request>(File.ReadAllText(Path.Combine(Root, "request.json")))!;
            await NGame.Instance!.GameStartupComplete;
            SaveManager.Instance.SetFtuesEnabled(false);
            if (request.count > 0) await Search(request);
            else await Play(request);
            Tree.Quit();
        }
        catch (Exception e)
        {
            File.WriteAllText(Path.Combine(Root, "error.txt"), e.ToString());
            Tree.Quit(1);
        }
    }

    private static Player Ironclad() => Player.CreateForNewRun<Ironclad>(UnlockState.all, 1);

    // Match LobbyActSelectionPatch for fresh seeds and HistoryReplay for existing fixtures.
    private static List<ActModel> Acts(string seed, string[] recorded) => recorded.Length > 0
        ? recorded.Select((id, i) => ModelDb.ActsByIndex[i].Single(a => a.Id.ToString() == id)).ToList()
        : ActModel.GetRandomList(new Rng(StringHelper.GetDeterministicHashCode(seed), "act_selection"), UnlockState.all, true).ToList();

    private static async Task Search(Request request)
    {
        using var matches = new StreamWriter(Path.Combine(Root, "matches.txt"));
        for (var i = request.start; i < request.start + request.count; i++)
        {
            var seed = request.seed + i;
            var player = Ironclad();
            var candidate = RunState.CreateForNewRun([player], Acts(seed, []).Select(a => a.ToMutable()).ToList(),
                [], GameMode.Standard, false, request.ascension, seed);
            if (request.firstPotion != "")
            {
                // Preview the first ordinary drop and generic draw before any choices alter the supplies.
                var state = new CheckpointState(Guid.NewGuid(), seed, new RandomState(seed));
                if (state.Random.NextUnit(RandomAddress.For("potion drop")) >= player.PlayerOdds.PotionReward.CurrentValue ||
                    PotionRewards.Draw(player, "generic", PotionFactory.GetPotionOptions(player), preview: state)
                        .Model.Id.Entry != request.firstPotion) continue;
            }
            if (request.neow != "")
            {
                RunManager.Instance.SetUpNewSingleplayer(candidate, true);
                try
                {
                    LocalContext.NetId = RunManager.Instance.NetService.NetId;
                    var neow = ModelDb.Event<Neow>().ToMutable();
                    await neow.BeginEvent(player, null, false);
                    if (!neow.CurrentOptions.Any(o => o.Relic?.Id.Entry == request.neow)) continue;
                }
                finally { RunManager.Instance.CleanUp(); }
            }
            matches.WriteLine(seed);
        }
    }

    // A map decision is made on the previous floor. All targets use the destination's history floor.
    private static string? Target(Decision d, int index)
    {
        var action = d.Actions[index];
        var floor = run.TotalFloor;
        if (action.Verb == Verb.Travel && action.Source.Object is MapPoint point)
            return $"{floor + 1}/map/{point.coord.col},{point.coord.row}";
        if (d.Kind.ToString() == "Event" && action.Verb == Verb.ChooseOption && action.Source.EventOption is { } option)
            return $"{floor}/event/{option.Title.LocEntryKey}";
        if (d.Kind.ToString() == "Combat" && action.Verb == Verb.UsePotion)
            return $"{floor}/potion/{run.Players[0].PotionSlots[action.Source.Index]!.Id.Entry}";
        return null;
    }

    private static void Choose(Decision d, ref int index)
    {
        if (pending.Count == 0) return;
        for (var i = 0; i < d.Actions.Count; i++)
        {
            if (Target(d, i) is not { } selected || !pending.Remove(selected)) continue;
            choices.Add(new { suggested = Target(d, index) ?? d.Actions[index].Verb.ToString(), selected });
            index = i;
            return;
        }
    }

    private static async Task Play(Request request)
    {
        pending.UnionWith(request.picks);
        new Harmony("Seedline.RunGeneration").Patch(AccessTools.Method(typeof(Assist), nameof(Assist.Apply)),
            prefix: new HarmonyMethod(typeof(Probe), nameof(Choose)));
        for (var i = 0; Entry.Loop == null && i < 100; i++) await Delay(.1);
        var loop = Entry.Loop ?? throw new InvalidOperationException("Advisor did not start");
        var auto = (AutoPlay)AccessTools.Field(loop.GetType(), "_autoPlay").GetValue(loop)!;
        auto.Enabled = false;
        var player = Ironclad();
        HistoryReplay.MarkSeeded(player);
        run = await NGame.Instance!.StartNewSingleplayerRun(player, true, Acts(request.seed, request.acts), [],
            request.seed, GameMode.Standard, false, request.ascension);
        for (var i = 0; loop.AskReply == null && i < 600; i++) await Delay(.1);
        if (loop.AskReply?["ok"]?.GetValue<bool>() != true || Assist.Applied != 0)
            throw new InvalidOperationException("Expected a live Advisor reply before autoplay");
        SaveManager.Instance.PrefsSave.FastMode = MegaCrit.Sts2.Core.Settings.FastModeType.Instant;
        Engine.TimeScale = 4;
        auto.Enabled = true;
        var idle = Stopwatch.StartNew();
        var applied = Assist.Applied;
        while (!run.IsGameOver && !RunManager.Instance.HasRunEnded)
        {
            if (request.stopFloor > 0 && run.TotalFloor >= request.stopFloor)
            {
                auto.Enabled = false;
                RunManager.Instance.Abandon();
                break;
            }
            if (applied != Assist.Applied)
            {
                applied = Assist.Applied;
                idle.Restart();
            }
            if (idle.Elapsed.TotalSeconds > 60) throw new TimeoutException($"Stalled on floor {run.TotalFloor}");
            await Delay(.2);
        }
        await Delay(5);
        File.WriteAllText(Path.Combine(Root, "result.json"), JsonSerializer.Serialize(new
        {
            applied = Assist.Applied, failed = Assist.Failed, choices
        }));
    }
}
