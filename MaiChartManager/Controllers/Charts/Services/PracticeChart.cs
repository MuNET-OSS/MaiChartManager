using System.Globalization;
using System.Text;

namespace MaiChartManager.Controllers.Charts.Services;

public sealed record Ma2TempoPoint(long Tick, double Bpm);
public sealed record Ma2MeterPoint(long Tick, int Numerator, int Denominator);
public sealed record Ma2Note(long Tick, long EndTick, int Lane, string Kind,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] long? SlideStartTick = null);

/// <summary>Strict native MA2 slicer. Coordinates are whole-note ticks, not milliseconds or MET bars.
/// Intervals are half-open for note heads. Slide waits and the entire CN chain belong to the head.</summary>
public sealed class PracticeChart
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static readonly HashSet<string> Shapes = new("SI_ SV_ SCL SCR SUL SUR SXL SXR SLL SLR SSL SSR SF_".Split());
    private static readonly string[] V103 = "TAP BRK XTP HLD XHO STR BST XST TTP THO SLD".Split();
    private static readonly string[] V105 = "TAP BRK XTP BXX HLD XHO BHO BXH STR BST XST XBS TTP THO SLD BSL".Split();
    private static readonly string[] Modern = "NMTAP BRTAP EXTAP BXTAP NMHLD EXHLD BRHLD BXHLD NMSTR BRSTR EXSTR BXSTR NMTTP NMTHO NMSLD BRSLD".Split();
    private static readonly string[] Headers = "VERSION FES_MODE BPM_DEF MET_DEF RESOLUTION CLK_DEF COMPATIBLE_CODE GENERATED_BY".Split();
    private sealed record Row(long Tick, long End, int Lane, string[] Fields, string Stat, long? SlideStartTick = null);
    private readonly List<Row> rows = [];
    private readonly List<long> clocks = [];
    private readonly Dictionary<string, string[]> header = [];
    public int Resolution { get; private set; }
    public long EndTick { get; private set; }
    public IReadOnlyList<Ma2TempoPoint> Tempos { get; private set; } = [];
    public IReadOnlyList<Ma2MeterPoint> Meters { get; private set; } = [];
    public IReadOnlyList<Ma2Note> Notes { get; private set; } = [];
    private double[] seconds = [];
    private bool modern;
    private PracticeChart() { }
    private static InvalidDataException Bad(string s) => new($"MA2: {s}");
    private static void Require(bool ok, string msg) { if (!ok) throw Bad(msg); }
    private static int Num(string s, int min = 0, int max = int.MaxValue) =>
        int.TryParse(s, NumberStyles.None, Inv, out var i) && i >= min && i <= max ? i : throw Bad($"Invalid integer: {s}");
    private static double Bpm(string s) => double.TryParse(s, NumberStyles.AllowDecimalPoint, Inv, out var b) && b is >= 0.001 and <= 100000 ? b : throw Bad($"Invalid BPM: {s}");
    private static string F(double b) => b.ToString("0.###############", Inv);
    private static void Count(string[] f, int n) => Require(f.Length == n, $"Invalid field count for {f[0]}");
    private static Ma2MeterPoint Meter(long t, string den, string num)
    {
        int d = Num(den, 1, 64); // MA2 also uses denominators such as 12.
        return new(t, Num(num, 1, 64), d);
    }
    public static PracticeChart Parse(string text)
    {
        var c = new PracticeChart();
        List<string[]> body = [];
        foreach (var line in text.TrimStart('\uFEFF').Split('\n'))
        {
            var f = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (f.Length == 0) continue;
            if (Headers.Contains(f[0])) Require(c.header.TryAdd(f[0], f), $"Duplicate {f[0]}");
            else body.Add(f);
        }
        string[] H(string k, int n) { if (!c.header.TryGetValue(k, out var f)) throw Bad($"Missing {k}"); Count(f, n); return f; }
        var ver = H("VERSION", 3); Require(ver[1] == "0.00.00" && ver[2] is "1.03.00" or "1.04.00" or "1.05.00", "Unsupported VERSION");
        c.modern = ver[2] != "1.03.00";
        Require(H("COMPATIBLE_CODE", 2)[1] == "MA2", "Invalid compatibility code");
        if (c.header.ContainsKey("FES_MODE")) Require(H("FES_MODE", 2)[1] == "0", "FES charts are not supported");
        c.Resolution = Num(H("RESOLUTION", 2)[1], 4, 65536); Require(c.Resolution % 4 == 0, "Resolution must contain integral beats");
        Num(H("CLK_DEF", 2)[1]); // Zero suppresses implicit count-in; explicit CLK rows remain authoritative.
        var bd = H("BPM_DEF", 5); foreach (var s in bd.Skip(1)) Bpm(s);
        var md = H("MET_DEF", 3); var defaultMeter = Meter(0, md[1], md[2]);
        var tempos = new SortedDictionary<long, Ma2TempoPoint>(); var meters = new SortedDictionary<long, Ma2MeterPoint>();
        var statKeys = c.StatsKeys().ToHashSet(StringComparer.Ordinal);
        foreach (var f in body)
        {
            var k = f[0];
            if (statKeys.Contains(k)) { Count(f, 2); Require(long.TryParse(f[1], NumberStyles.None, Inv, out _), $"Invalid statistic {k}"); continue; }
            Require(f.Length >= 3, $"Unsupported or malformed command: {k}");
            var t = (long)Num(f[1]) * c.Resolution + Num(f[2], 0, c.Resolution - 1);
            if (k == "BPM") { Count(f, 4); Require(tempos.TryAdd(t, new(t, Bpm(f[3]))), "Duplicate BPM tick"); }
            else if (k == "MET") { Count(f, 5); Require(meters.TryAdd(t, Meter(t, f[3], f[4])), "Duplicate MET tick"); }
            else if (k == "CLK") { Count(f, 3); c.clocks.Add(t); }
            else c.rows.Add(c.ReadNote(t, f));
        }
        tempos.TryAdd(0, new(0, Bpm(bd[1]))); meters.TryAdd(0, defaultMeter);
        c.Tempos = tempos.Values.ToArray(); c.Meters = meters.Values.ToArray(); c.seconds = new double[c.Tempos.Count];
        for (int i = 1; i < c.Tempos.Count; i++) c.seconds[i] = c.seconds[i - 1] + (c.Tempos[i].Tick - c.Tempos[i - 1].Tick) * c.SecondsPerTick(i - 1);
        Require(c.rows.Count > 0, "Empty chart"); c.BuildNoteRanges();
        c.EndTick = Math.Max(c.Notes.Max(x => Math.Max(x.Tick + 1, x.EndTick)), new[] { tempos.Keys.Last(), meters.Keys.Last(), c.clocks.DefaultIfEmpty().Max() }.Max() + 1);
        return c;
    }
    private Row ReadNote(long t, string[] f)
    {
        string k = f[0], stat;
        bool slide = Shapes.Contains(modern && k.Length == 5 ? k[2..] : k);
        if (slide)
        {
            var prefix = modern && k.Length == 5 ? k[..2] : "";
            Require(modern ? prefix is "NM" or "BR" or "CN" : k.Length == 3, $"Unsupported slide {k}");
            Count(f, 7); int wait = Num(f[4]), len = Num(f[5], 1); Num(f[6], 0, 7);
            Require(prefix != "CN" || wait == 0, "Connected slide has a wait");
            return new(t, t + wait + len, Num(f[3], 0, 7), f, prefix == "CN" ? "CN" : prefix == "BR" ? "BSL" : "SLD", t + wait);
        }
        if (modern) { int ix = Array.IndexOf(Modern, k); Require(ix >= 0 && ix < 14, $"Unsupported command {k}"); stat = V105[ix]; }
        else { Require(V103.Contains(k) && k != "SLD", $"Unsupported command {k}"); stat = k; }
        long end = t; bool hold = IsHold(stat), touch = stat is "THO" or "TTP";
        Count(f, 4 + (hold ? 1 : 0) + (touch ? 3 : 0)); int lane = Num(f[3], 0, 7);
        if (hold) end += Num(f[4], 1);
        if (touch) { int i = hold ? 5 : 4; Require(f[i] is "A" or "B" or "C" or "D" or "E" && (f[i] != "C" || lane == 0) && f[i + 1] is "0" or "1" && f[i + 2] is "M1" or "L1", $"Unsupported touch parameters for {k}"); }
        return new(t, end, lane, f, stat);
    }
    private static bool IsHold(string s) => s is "HLD" or "XHO" or "BHO" or "BXH" or "THO";
    private void BuildNoteRanges()
    {
        List<Ma2Note> notes = [];
        var tails = new Dictionary<(long, int), List<int>>();
        foreach (var r in rows.OrderBy(x => x.Tick))
        {
            bool slide = r.Stat is "SLD" or "BSL" or "CN"; int i = notes.Count;
            if (r.Stat == "CN")
            {
                Require(tails.Remove((r.Tick, r.Lane), out var prev) && prev.Count == 1, "Missing or ambiguous connected slide parent");
                i = prev![0]; notes[i] = notes[i] with { EndTick = r.End };
            }
            else notes.Add(new(r.Tick, r.End, r.Lane, r.Fields[0], r.SlideStartTick));
            if (slide) { var key = (r.End, Num(r.Fields[6])); if (!tails.TryGetValue(key, out var ids)) tails[key] = ids = []; ids.Add(i); }
        }
        Notes = notes.AsReadOnly();
    }
    private int TempoIndex(long tick)
    {
        int lo = 0, hi = Tempos.Count; while (lo + 1 < hi) { int m = lo + (hi - lo) / 2; if (Tempos[m].Tick <= tick) lo = m; else hi = m; }
        return lo;
    }
    public double BpmAt(long tick) => Tempos[TempoIndex(tick)].Bpm;

    private double SecondsPerTick(int i) => 240d / Resolution / Tempos[i].Bpm;
    public double SecondsAt(long tick) { Require(tick >= 0, "Negative tick"); int i = TempoIndex(tick); return seconds[i] + (tick - Tempos[i].Tick) * SecondsPerTick(i); }
    public long LeadTicks(long startTick, double seconds)
    {
        Require(startTick >= 0 && double.IsFinite(seconds) && seconds >= 0, "Invalid lead");
        var n = Math.Round(seconds / SecondsPerTick(TempoIndex(startTick)), MidpointRounding.AwayFromZero); Require(n <= int.MaxValue, "Lead too large"); return (long)n;
    }
    public string Slice(long startTick, long endTick, long leadTicks)
    {
        Require(startTick >= 0 && endTick > startTick && endTick <= EndTick && leadTicks is >= 0 and <= int.MaxValue, "Invalid segment bounds");
        foreach (var n in Notes) foreach (long boundary in new[] { startTick, endTick })
            Require(!(n.Tick < boundary && boundary < n.EndTick), $"Cut {boundary} crosses {n.Kind} (ticks {n.Tick}–{n.EndTick})");
        var part = rows.Where(n => n.Tick >= startTick && n.Tick < endTick).OrderBy(n => n.Tick).ToArray(); Require(part.Length > 0, "Segment has no notes");
        long Shift(long t) => t - startTick + leadTicks;
        string At(long t) { Require(t / Resolution <= int.MaxValue, "Output position too large"); return FormattableString.Invariant($"{t / Resolution}\t{t % Resolution}"); }
        var initialBpm = Tempos[TempoIndex(startTick)].Bpm; var initialMeter = Meters.Last(x => x.Tick <= startTick);
        var tempos = new[] { new Ma2TempoPoint(0, initialBpm) }.Concat(Tempos.Where(x => x.Tick > startTick && x.Tick < endTick).Select(x => x with { Tick = Shift(x.Tick) })).ToArray();
        var meters = new[] { initialMeter with { Tick = 0 } }.Concat(Meters.Where(x => x.Tick > startTick && x.Tick < endTick).Select(x => x with { Tick = Shift(x.Tick) }));
        var b = new StringBuilder(); void Line(params object[] f) => b.AppendLine(string.Join("\t", f.Select(v => Convert.ToString(v, Inv))));
        foreach (var k in Headers.Where(header.ContainsKey))
        {
            if (k == "BPM_DEF") Line(k, F(initialBpm), F(tempos.GroupBy(x => x.Bpm).OrderByDescending(g => g.Count()).First().Key), F(tempos.Max(x => x.Bpm)), F(tempos.Min(x => x.Bpm)));
            else if (k == "MET_DEF") Line(k, initialMeter.Denominator, initialMeter.Numerator);
            else b.AppendLine(string.Join('\t', header[k]));
        }
        b.AppendLine(); foreach (var t in tempos) Line("BPM", At(t.Tick), F(t.Bpm));
        foreach (var m in meters) Line("MET", At(m.Tick), m.Denominator, m.Numerator);
        foreach (long clk in clocks.Where(t => t >= startTick && t < endTick).Order()) Line("CLK", At(Shift(clk)));
        foreach (var r in part) Line(r.Fields[0], At(Shift(r.Tick)), string.Join('\t', r.Fields.Skip(3)));
        b.AppendLine(); foreach (var (k, v) in Statistics(part)) Line(k, v); return b.ToString();
    }
    private IEnumerable<string> StatsKeys() => (modern ? V105 : V103).Select(s => "T_REC_" + s).Concat("T_REC_ALL T_NUM_TAP T_NUM_BRK T_NUM_HLD T_NUM_SLD T_NUM_ALL T_JUDGE_TAP T_JUDGE_HLD T_JUDGE_SLD T_JUDGE_ALL TTM_EACHPAIRS TTM_SCR_TAP TTM_SCR_BRK TTM_SCR_HLD TTM_SCR_SLD TTM_SCR_ALL TTM_SCR_S TTM_SCR_SS TTM_RAT_ACV".Split());
    private Dictionary<string, long> Statistics(Row[] part)
    {
        var stats = StatsKeys().ToDictionary(k => k, _ => 0L); long? prev = null;
        foreach (var r in part.Where(r => r.Stat != "CN"))
        {
            string s = r.Stat; stats["T_REC_" + s]++; stats["T_REC_ALL"]++;
            bool hold = IsHold(s), slide = s is "SLD" or "BSL";
            var score = s is "BRK" or "BXX" or "BST" or "XBS" or "BHO" or "BXH" or "BSL" ? "BRK" : hold ? "HLD" : slide ? "SLD" : "TAP";
            stats["T_NUM_" + score]++; stats["T_NUM_ALL"]++;
            if (!slide && s is not ("TTP" or "THO")) { if (prev == r.Tick) stats["TTM_EACHPAIRS"]++; prev = r.Tick; }
            if (!hold) stats[slide ? "T_JUDGE_SLD" : "T_JUDGE_TAP"]++;
            else
            {
                for (int ix = TempoIndex(r.Tick); ix < Tempos.Count && Tempos[ix].Tick < r.End; ix++)
                {
                    long span = Math.Min(r.End, ix + 1 < Tempos.Count ? Tempos[ix + 1].Tick : r.End) - Math.Max(r.Tick, Tempos[ix].Tick);
                    var exp = Math.Clamp((int)Math.Floor(Math.Log2(Tempos[ix].Bpm / 240)), -5, 2);
                    stats["T_JUDGE_HLD"] += (long)Math.Ceiling(span / (Resolution / 4d * Math.Pow(2, exp)));
                }
            }
        }
        stats["T_JUDGE_ALL"] = stats["T_JUDGE_TAP"] + stats["T_JUDGE_HLD"] + stats["T_JUDGE_SLD"];
        foreach (var (k, v) in new[] { ("TAP", 500), ("BRK", 2600), ("HLD", 1000), ("SLD", 1500) }) stats["TTM_SCR_ALL"] += stats["TTM_SCR_" + k] = stats["T_NUM_" + k] * v;
        long max = stats["TTM_SCR_ALL"], ss = max - 100 * stats["T_NUM_BRK"]; stats["TTM_SCR_SS"] = ss; stats["TTM_SCR_S"] = (ss * 97 + 4999) / 5000 * 50; stats["TTM_RAT_ACV"] = max * 10000 / ss;
        return stats;
    }
}
