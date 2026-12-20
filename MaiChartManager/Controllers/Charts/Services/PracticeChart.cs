using MuConvert.mai;
using MuConvert.utils;
using Rationals;

namespace MaiChartManager.Controllers.Charts.Services;

/// <summary>Adapts MuConvert's rational chart coordinates to the practice editor's ticks.</summary>
public sealed class PracticeChart
{
    public sealed record Tempo(long Tick, double Bpm);
    public sealed record Meter(long Tick, int Numerator, int Denominator);
    public sealed record NoteRange(long Tick, long EndTick, int Lane, string Kind,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] long? SlideStartTick = null);

    private readonly MaiChart chart;
    private readonly int version;
    public int Resolution { get; }
    public long EndTick { get; }
    public IReadOnlyList<Tempo> Tempos { get; }
    public IReadOnlyList<Meter> Meters { get; }
    public IReadOnlyList<NoteRange> Notes { get; }

    private PracticeChart(MaiChart chart, int resolution, int version)
    {
        this.chart = chart;
        this.version = version;
        Resolution = resolution;
        if (Resolution <= 0 || chart.Notes.Count == 0 || chart.BpmList.Count == 0 || chart.BpmList[0].Time != 0 ||
            chart.BpmList.Any(b => b.Bpm <= 0))
            throw new InvalidDataException("谱面没有有效的节奏或音符。");
        Tempos = chart.BpmList.Select(b => new Tempo(Tick(b.Time), (double)b.Bpm)).ToArray();
        Meters = chart.MetList.Select(m => new Meter(Tick(m.Time), m.Numerator, m.Denominator)).ToArray();
        Notes = chart.Notes.SelectMany(Project).OrderBy(n => n.Tick).ToArray();
        EndTick = Math.Max(Notes.Max(n => Math.Max(n.Tick + 1, n.EndTick)),
            Tempos.Select(t => t.Tick).Concat(Meters.Select(m => m.Tick)).Concat((chart.ExplicitClocks ?? []).Select(Tick)).Max() + 1);
    }

    private IEnumerable<NoteRange> Project(Note note)
    {
        if (note is Slide slide)
        {
            if (slide.OwnHead is { } head)
                yield return new(Tick(head.Time), Tick(head.EndTime), head.Key - 1, head is Star ? "STR" : "TAP");
            yield return new(Tick(slide.Time), Tick(slide.EndTime), slide.Key - 1, "SI_", Tick(slide.Time + slide.WaitTime.Bar));
        }
        else
        {
            yield return new(Tick(note.Time), Tick(note.EndTime), Math.Max(0, note.Key - 1), note switch
            {
                Star => "STR", Hold => "HLD", TouchHold => "THO", Touch => "TTP", _ => "TAP"
            });
        }
    }

    internal static PracticeChart Parse(string source)
    {
        try
        {
            var parser = new MA2Parser { MergeSlideSegmentDurations = false };
            var (chart, alerts) = parser.Parse(source);
            CheckAlerts(alerts);
            // MuConvert 不公开输入分辨率，编辑器与输出沿用原谱的 tick 单位。
            using var lines = new StringReader(source);
            var resolution = 384;
            while (lines.ReadLine() is { } line)
            {
                if (line.StartsWith("BPM\t", StringComparison.Ordinal)) break;
                if (!line.StartsWith("RESOLUTION\t", StringComparison.Ordinal)) continue;
                resolution = int.Parse(line.Split('\t')[1]);
                break;
            }
            return new PracticeChart(chart, resolution, parser.MA2Version);
        }
        catch (Exception e) when (e is ConversionException or ArgumentException or FormatException or OverflowException or IndexOutOfRangeException)
        {
            throw new InvalidDataException("无法用 MuConvert 读取这张谱面。", e);
        }
    }

    private long Tick(Rational bar) => checked((long)Math.Round((decimal)(bar * Resolution), MidpointRounding.AwayFromZero));
    private Rational Bar(long tick) => new(tick, Resolution);
    public double SecondsAt(long tick) => (double)chart.ToSecond(Bar(tick));
    public double BpmAt(long tick) => (double)chart.BpmList.Find(Bar(tick)).Bpm;
    public long LeadTicks(long tick, double seconds) => checked((long)Math.Round(seconds * BpmAt(tick) * Resolution / 240, MidpointRounding.AwayFromZero));

    // 首段保留原曲开头；官方 Slice 会把显式 CLK 也转换成倒数次数。
    internal long CountInTicks(long start) => start == 0
        ? 0 : (long)Math.Max(0, chart.ClockCount) * (Resolution / 4);

    internal (string Ma2, int Notes) Slice(long start, long end, long leadTicks)
    {
        if (start < 0 || end > EndTick || start >= end || leadTicks < 0)
            throw new InvalidDataException("切点不在谱面范围内。");
        // 官方 Slice 会过滤跨界音符；练习曲分段应提示换切点，避免两段都漏掉它。
        if (Notes.Any(n => (n.Tick < start && n.EndTick > start) || (n.Tick < end && n.EndTick > end)))
            throw new InvalidDataException("切点穿过了持续音符，请避开 HOLD 和滑星。");
        var segment = (MaiChart)chart.Slice(Bar(start), Bar(end), Bar(leadTicks));
        if (segment.Notes.Count == 0) throw new InvalidDataException("该区间没有音符。");
        MA2Generator writer = version == 103 ? new MA2_103Generator() : new MA2Generator { MA2Version = version };
        writer.RSL = Resolution;
        var (text, alerts) = writer.Generate(segment);
        CheckAlerts(alerts);
        return (text, segment.Statistics.Total);
    }

    private static void CheckAlerts(IEnumerable<Alert> alerts)
    {
        if (alerts.FirstOrDefault(a => a.Level is Alert.LEVEL.Error or Alert.LEVEL.Warning) is { } alert)
            throw new InvalidDataException($"MuConvert：{alert}");
    }
}
