namespace MaiChartManager.Services.ChartSplitting;

public sealed record ChartSplitProgress(string Stage, int Part, int Parts, int Completed, int Total, string? Message, string? Outcome);

// Only a random operation token on its original route and caller scope can retrieve a snapshot.
// No paths, titles, request bodies or exceptions are stored here.
internal sealed record SplitCaller(string AssetDir, int SongId, int Level, string Address, string Principal);
internal sealed class ChartSplitWork(SplitCaller caller, int parts)
{
    internal SplitCaller Caller { get; } = caller;
    private ChartSplitProgress current = new("validating", 0, parts, 0, 0, null, null);
    internal ChartSplitProgress Read() => Volatile.Read(ref current);
    internal DateTimeOffset? FinishedAt { get; private set; } // accessed under store lock
    internal void Step(string stage, int part = 0, int completed = 0, int total = 0)
        => Volatile.Write(ref current, new(stage, part, parts, completed, total, null, null));
    internal void Finish(string outcome, string? message, DateTimeOffset now)
    {
        FinishedAt = now;
        string stage = outcome is "installed" or "exported" ? "done" : outcome;
        Volatile.Write(ref current, new(stage, 0, parts, 0, 0, message, outcome));
    }
}
internal sealed class ChartSplitProgressStore(TimeProvider clock, int capacity = 256)
{
    private readonly Dictionary<Guid, ChartSplitWork> entries = [];
    private readonly object gate = new();
    private void Prune()
    {
        var cutoff = clock.GetUtcNow() - TimeSpan.FromMinutes(10);
        foreach (var key in entries.Where(p => p.Value.FinishedAt is { } end && end <= cutoff).Select(p => p.Key).ToArray()) entries.Remove(key);
    }
    internal static bool ValidToken(string? raw, out Guid id)
    {
        // UUIDv4 from crypto.randomUUID(), not an enumerable sequence or an arbitrary user-provided path.
        return Guid.TryParseExact(raw, "D", out id) && raw!.Length == 36 && raw[14] == '4' && "89abAB".Contains(raw[19]);
    }
    internal ChartSplitWork? TryStart(Guid id, SplitCaller caller, int parts, out bool duplicate)
    {
        lock (gate)
        {
            Prune(); duplicate = entries.ContainsKey(id); if (duplicate || entries.Count >= capacity) return null;
            var work = new ChartSplitWork(caller, parts); entries.Add(id, work); return work;
        }
    }
    internal ChartSplitProgress? Read(Guid id, SplitCaller caller)
    {
        lock (gate) { Prune(); return entries.TryGetValue(id, out var work) && work.Caller == caller ? work.Read() : null; }
    }
    internal void Finish(ChartSplitWork? work, string outcome, string? message = null)
    { if (work != null) lock (gate) work.Finish(outcome, message, clock.GetUtcNow()); }
}
