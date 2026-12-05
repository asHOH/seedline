using System.Diagnostics;
using System.Text.Json;
using Godot;
using MegaCrit.Sts2.Core.ControllerInput;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Screens.RunHistoryScreen;
using MegaCrit.Sts2.Core.Saves;
using Seedline;

[ModInitializer(nameof(Initialize))]
public static class Probe
{
    private static string root = "";
    private static readonly List<string> checks = [];
    private static SceneTree Tree => (SceneTree)Engine.GetMainLoop();
    public static void Initialize()
    {
        root = System.Environment.GetEnvironmentVariable("COMPAT_ROOT")!;
        if (!Path.GetFullPath(OS.GetUserDataDir()).StartsWith(Path.GetFullPath(root) + Path.DirectorySeparatorChar))
            throw new Exception("Profile not isolated");
        _ = Run();
    }
    private static async Task Delay(double seconds) => await Tree.ToSignal(Tree.CreateTimer(seconds, true, false, true), SceneTreeTimer.SignalName.Timeout);
    private static IEnumerable<Node> Descendants(Node n)
    {
        foreach (var child in n.GetChildren()) { yield return child; foreach (var nested in Descendants(child)) yield return nested; }
    }
    private static void Check(bool condition, string label)
    {
        if (!condition) throw new Exception(label);
        checks.Add(label);
    }
    private static async Task Screenshot(string name)
    {
        await Delay(.6);
        await Tree.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        Check(Tree.Root.GetTexture().GetImage().SavePng(Path.Combine(root, name + ".png")) == Error.Ok, name + " screenshot");
    }
    private static void Move(Vector2 point) => Tree.Root.PushInput(new InputEventMouseMotion { Position = point, GlobalPosition = point }, true);
    private static async Task Hover(Control control, string name)
    {
        Move(new(20, 20)); await Delay(.2);
        Move(control.GetGlobalRect().GetCenter()); await Delay(.8);
        await Screenshot(name);
        if (control is NClickableControl clickable) Check(clickable.Get("IsFocused").AsBool(), name + " receives pointer hover at " + control.GetGlobalRect());
    }
    private static async Task Run()
    {
        try
        {
            await NGame.Instance!.GameStartupComplete;
            await Delay(1);
            Check(DisplayServer.GetName() != "headless", "rendered game");
            var files = Directory.GetFiles(root, "*.run", SearchOption.AllDirectories);
            var before = files.ToDictionary(f => f, File.ReadAllText);
            Check(files.Length == 2, "two actual saved histories");
            var history = NGame.Instance.MainMenu!.SubmenuStack.PushSubmenuType<NRunHistory>();
            await Delay(2);
            var button = history.GetNode<Button>("CompareSeedlineRuns");
            Check(button.IsVisibleInTree() && button.GetGlobalRect().Intersects(Tree.Root.GetVisibleRect()), "history entry button visible");
            await Screenshot("history-entry");
            button.EmitSignal(BaseButton.SignalName.Pressed);
            await Delay(2);
            var screen = history.GetNode<Control>("SeedlineComparison");
            var picks = Descendants(screen).OfType<OptionButton>().ToArray();
            picks.Single(c => c.Name == "LeftRun").Select(1);
            picks.Single(c => c.Name == "RightRun").Select(0);
            picks[0].EmitSignal(OptionButton.SignalName.ItemSelected, 1); await Delay(.5);
            var all = Descendants(screen).ToArray();
            File.WriteAllText(Path.Combine(root, "layout.json"), JsonSerializer.Serialize(all.OfType<Control>().Select(c => new { name = c.Name.ToString(), type = c.GetType().Name, rect = c.GetGlobalRect().ToString(), visible = c.IsVisibleInTree() })));
            Check(all.OfType<NMapPointHistoryEntry>().Count() > 20, "routes populated");
            await Screenshot("overview");
            await Hover(all.OfType<NMapPointHistoryEntry>().First(c => c.Name.ToString() == "Map0_0_6"), "map-hover");
            Move(new(20, 20));
            var scroll = all.OfType<ScrollContainer>().Single(c => c.Name == "ComparisonScroll");
            var relic = all.OfType<NClickableControl>().First(c => c.Name.ToString().StartsWith("Relic0_") && !c.Name.ToString().Contains("BURNING_BLOOD"));
            scroll.EnsureControlVisible(relic); scroll.ScrollVertical += 200; await Delay(.5);
            await Hover(relic, "relic-hover");
            relic.ForceClick(); await Delay(.5);
            Check(NGame.Instance.GetInspectRelicScreen().IsVisibleInTree(), "relic click opens native inspector");
            NGame.Instance.GetInspectRelicScreen().Close(); await Delay(.5);
            Move(new(20, 20));
            var card = all.OfType<NDeckHistoryEntry>().First(c => c.Name.ToString().StartsWith("Card0_") && c.Name.ToString().EndsWith("RAMPAGE"));
            scroll.EnsureControlVisible(card); scroll.ScrollVertical += 200; await Delay(.5);
            await Hover(card, "card-hover");
            card.ForceClick(); await Delay(.5);
            Check(NGame.Instance.GetInspectCardScreen().IsVisibleInTree(), "card click opens native inspector");
            NGame.Instance.GetInspectCardScreen().Close(); await Delay(.5);
            Move(new(20, 20));
            var left = all.OfType<OptionButton>().Single(c => c.Name == "LeftRun");
            var right = all.OfType<OptionButton>().Single(c => c.Name == "RightRun");
            right.Select(left.Selected); right.EmitSignal(OptionButton.SignalName.ItemSelected, left.Selected); await Delay(.5);
            Check(Descendants(screen).OfType<Label>().Any(c => c.Text == "Choose two different runs."), "same-run selection rejected");
            all.OfType<Button>().Single(c => c.Name == "CloseComparison").EmitSignal(BaseButton.SignalName.Pressed);
            await Delay(.5);
            Check(!GodotObject.IsInstanceValid(screen), "Back closes comparison");
            button.EmitSignal(BaseButton.SignalName.Pressed); await Delay(.5);
            Tree.Root.PushInput(new InputEventAction { Action = MegaInput.pauseAndBack, Pressed = true }, true);
            await Delay(.5);
            Tree.Root.PushInput(new InputEventAction { Action = MegaInput.pauseAndBack, Pressed = false }, true);
            Check(history.GetNodeOrNull<Control>("SeedlineComparison") == null && history.IsVisibleInTree(), "Back hotkey closes only comparison");
            Check(before.All(p => File.ReadAllText(p.Key) == p.Value), "comparison does not modify histories");
            Write("passed"); Tree.Quit();
        }
        catch (Exception e) { Write("failed", e.ToString()); Tree.Quit(1); }
    }
    private static void Write(string status, string? error = null) => File.WriteAllText(Path.Combine(root, "result.json"), JsonSerializer.Serialize(new { status, error, checks }, new JsonSerializerOptions { WriteIndented = true }));
}
