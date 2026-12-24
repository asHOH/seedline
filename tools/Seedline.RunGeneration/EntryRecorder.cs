using System.Text.Json;
using Godot;
using MegaCrit.Sts2.Core.Saves;
using Seedline;

// Copy the committed primary before the next save replaces it. Validate and export after play.
internal sealed class EntryRecorder : IDisposable
{
    private readonly SaveManager saves = SaveManager.Instance;
    private readonly List<byte[]> writes = [];
    private Exception? failure;

    internal EntryRecorder() => saves.Saved += Capture;
    public void Dispose() => saves.Saved -= Capture;

    private void Capture()
    {
        try
        {
            var path = ProjectSettings.GlobalizePath(saves.GetProfileScopedPath("saves/current_run.save"));
            writes.Add(File.ReadAllBytes(path));
        }
        catch (Exception error)
        {
            // SaveRun catches subscriber exceptions. Report them from the probe instead.
            failure ??= error;
        }
    }

    internal void Export(string root)
    {
        if (failure != null) throw new IOException("Could not copy a committed checkpoint", failure);
        var history = saves.LoadRunHistory(saves.GetAllRunHistoryNames().Single()).SaveData
            ?? throw new InvalidDataException("Missing run history");
        var records = RunHistoryLabels.ComparisonRecords(history)
            ?? throw new InvalidDataException("Missing comparison records");
        var visits = history.MapPointHistory.SelectMany((act, a) => act.Select((_, i) => (Act: a, Index: i))).ToArray();
        var schema = saves.GetLatestSchemaVersion<SerializableRun>();
        var checkpoints = new List<(int Floor, string Kind, byte[] Bytes)>();
        var entries = 0;
        foreach (var bytes in writes)
        {
            using var document = JsonDocument.Parse(bytes);
            var save = RunCheckpoints.Decode(document.RootElement, schema, allowUnmarked: false);
            var state = RunCheckpoints.Require(save);
            if (state.RunId.ToString() != (string?)records["run_id"] || save.StartTime != history.StartTime || state.Seed != history.Seed)
                throw new InvalidDataException("Checkpoint belongs to a different run");
            if (RunCheckpoints.Location(save) is not { Kind: "entry" or "victory" } location || save.VisitedMapCoords.Count == 0) continue;
            var (floor, kind) = location;
            if (kind == "entry") entries++;
            if (floor != entries || floor > visits.Length || save.NumReloads != 0)
                throw new InvalidDataException($"Unexpected {kind} on floor {floor} at reload {save.NumReloads}");
            var visit = visits[floor - 1];
            var coord = save.VisitedMapCoords[^1];
            if (save.CurrentActIndex != visit.Act ||
                RunComparisonData.RecordedCoordinate(records, visit.Act, visit.Index) != (coord.col, coord.row))
                throw new InvalidDataException($"Destination differs from history on floor {floor}");
            checkpoints.Add((floor, kind, bytes));
        }
        if (entries == 0 || entries != visits.Length)
            throw new InvalidDataException($"Recorded {entries} entries for {visits.Length} visits");
        var expected = CheckpointInventories.ReadHistory(records).Where(r => r.Kind is "entry" or "victory");
        if (!expected.Select(r => (r.Floor, r.Kind)).SequenceEqual(checkpoints.Select(c => (c.Floor, c.Kind))))
            throw new InvalidDataException("Entry or victory sequence differs from run history");

        var directory = Directory.CreateDirectory(Path.Combine(root, "checkpoints"));
        foreach (var (floor, kind, bytes) in checkpoints)
        {
            using var file = File.Open(Path.Combine(directory.FullName, $"{floor:D3}.{kind}.json"), FileMode.CreateNew);
            file.Write(bytes);
        }
    }
}
