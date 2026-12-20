using MaiChartManager.Controllers.Charts.Services;

namespace MaiChartManager.Tests.Controllers.Charts;

public class PracticeChartTests
{
    private const string Header = """
        VERSION	0.00.00	1.05.00
        FES_MODE	0
        BPM_DEF	120	120	240	120
        MET_DEF	4	4
        RESOLUTION	384
        CLK_DEF	0
        COMPATIBLE_CODE	MA2
        """;

    private static PracticeChart Parse(string body) => PracticeChart.Parse(Header + "\n" + body);

    [Fact]
    public void TimelineAndWriterAgreeOnHalfOpenSliceWithLeadAndVariableTempo()
    {
        var source = Parse("""
            BPM	0	0	120
            BPM	0	192	240
            MET	0	192	8	3
            BPM	1	0	160
            MET	1	0	12	11
            CLK	1	0
            NMTAP	0	0	0
            NMTAP	0	192	1
            NMTAP	1	96	2
            NMTAP	1	192	3
            T_NUM_ALL	987
            """);
        Assert.Equal(1.875, source.SecondsAt(480), 9);
        var (text, count) = source.Slice(192, 576, source.LeadTicks(192, 0.25));
        var part = PracticeChart.Parse(text);
        Assert.Equal(2, count);
        Assert.Equal([96L, 384L], part.Notes.Select(n => n.Tick));
        Assert.Equal(new PracticeChart.Tempo(0, 240), part.Tempos[0]);
        Assert.Equal(new PracticeChart.Meter(0, 3, 8), part.Meters[0]);
        Assert.Equal(new PracticeChart.Meter(288, 11, 12), part.Meters[1]);
        Assert.Equal(source.SecondsAt(480) - source.SecondsAt(192) + 0.25, part.SecondsAt(384), 9);
        Assert.Contains("CLK_DEF\t96", text);
        Assert.Equal(96L, source.CountInTicks(192));
        Assert.Equal("T_NUM_ALL\t2", Assert.Single(text.Split('\n').Select(x => x.TrimEnd('\r')).Where(x => x.StartsWith("T_NUM_ALL\t"))));
        Assert.Equal(4, source.Notes.Count);
    }

    [Fact]
    public void RejectsCutsThroughHoldAndSlideWaitOrConnectedTail()
    {
        var source = Parse("""
            BPM	0	0	120
            NMHLD	0	0	5	96
            NMSTR	0	96	0
            NMSI_	0	96	0	24	72	3
            CNSCR	0	192	3	0	48	4
            NMTAP	0	240	4
            """);
        var slide = Assert.Single(source.Notes, n => n.SlideStartTick.HasValue);
        Assert.Equal(120L, slide.SlideStartTick);
        Assert.Equal(240L, slide.EndTick);
        foreach (var tick in new[] { 48, 100, 160, 192, 200 })
        {
            Assert.Throws<InvalidDataException>(() => source.Slice(0, tick, 0));
            Assert.Throws<InvalidDataException>(() => source.Slice(tick, source.EndTick, 0));
        }
        var (text, count) = source.Slice(96, 240, 48);
        Assert.Equal(2, count);
        Assert.Contains("CNSCR\t0\t144\t3\t0\t48\t4", text);
        Assert.DoesNotContain("NMTAP", text);
    }
}
