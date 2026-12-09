using MaiChartManager.Controllers.Charts.Services;

namespace MaiChartManager.Tests.Controllers.Charts;

public class PracticeChartTests
{
    private const string Header = """
        VERSION 0.00.00 1.05.00
        FES_MODE 0
        BPM_DEF 120 120 240 120
        MET_DEF 4 4
        RESOLUTION 384
        CLK_DEF 384
        COMPATIBLE_CODE MA2
        """;
    private static PracticeChart Parse(string body) => PracticeChart.Parse(Header + "\n" + body);

    [Fact]
    public void ZeroImplicitClocksSurvivesAndOnlyInteriorExplicitClocksAreShifted()
    {
        var c = PracticeChart.Parse(Header.Replace("CLK_DEF 384", "CLK_DEF 0") +
            "\nCLK 0 0\nCLK 0 96\nCLK 0 192\nNMTAP 0 96 0\nNMTAP 0 192 1");
        var sliced = c.Slice(96, 192, 24);
        var lines = sliced.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        Assert.Contains("CLK_DEF\t0", lines);
        Assert.Equal(new[] { "CLK\t0\t24" }, lines.Where(l => l.StartsWith("CLK\t")).ToArray());
        Assert.Equal(24L, Assert.Single(PracticeChart.Parse(sliced).Notes).Tick);
    }

    [Fact]
    public void TempoIntegrationAndHalfOpenCutAreAlignedToAudioLead()
    {
        var c = Parse("""
            BPM 0 0 120
            BPM 0 192 240
            MET 0 192 8 3
            BPM 1 0 160
            MET 1 0 12 11
            CLK 1 0
            NMTAP 0 0 0
            NMTAP 0 192 1
            NMTAP 1 96 2
            NMTAP 1 192 3
            T_NUM_ALL 987
            """);
        Assert.Equal(1.875, c.SecondsAt(480), 9);
        long lead = c.LeadTicks(192, 0.25); Assert.Equal(96L, lead);
        var text = c.Slice(192, 576, lead); var part = PracticeChart.Parse(text);
        Assert.Equal(new Ma2TempoPoint(0, 240), part.Tempos[0]); Assert.Equal(new Ma2TempoPoint(288, 160), part.Tempos[1]);
        Assert.Equal(new Ma2MeterPoint(0, 3, 8), part.Meters[0]); Assert.Equal(new Ma2MeterPoint(288, 11, 12), part.Meters[1]);
        Assert.Equal(2, part.Notes.Count); Assert.Equal(96L, part.Notes[0].Tick); Assert.Equal(384L, part.Notes[1].Tick);
        Assert.Equal(c.SecondsAt(480) - c.SecondsAt(192) + 0.25, part.SecondsAt(384), 9);
        Assert.Contains("CLK\t0\t288", text); Assert.Contains("T_NUM_ALL\t2", text);
    }

    [Fact]
    public void RejectsEitherBoundaryInsideHoldOrEntireConnectedSlideIncludingWait()
    {
        var c = Parse("""
            NMHLD 0 0 5 96
            NMSTR 0 96 0
            NMSI_ 0 96 0 24 72 3
            CNSCR 0 192 3 0 48 4
            NMTAP 0 240 4
            """);
        var slide = c.Notes.Single(n => n.Kind == "NMSI_");
        Assert.Equal(120L, slide.SlideStartTick); // 96+24; the later CN does not replace the initial wait
        Assert.Equal(240L, slide.EndTick);
        Assert.All(c.Notes.Where(n => n != slide), n => Assert.Null(n.SlideStartTick));
        foreach (var t in new long[] { 48, 100, 160, 192, 200 })
        {
            Assert.Throws<InvalidDataException>(() => c.Slice(0, t, 0));
            Assert.Throws<InvalidDataException>(() => c.Slice(t, c.EndTick, 0));
        }
        var text = c.Slice(96, 240, 48); Assert.Contains("CNSCR\t0\t144\t3\t0\t48\t4", text);
        Assert.Contains("T_NUM_ALL\t2", text); Assert.Contains("T_NUM_SLD\t1", text); Assert.DoesNotContain("NMTAP", text);
        Assert.Equal(1, PracticeChart.Parse(c.Slice(0, 96, 0)).Notes.Count);
    }

    [Fact]
    public void RebuildsStatisticsFromNativeRecordsIncludingModifiersAndTempoDependentHoldJudges()
    {
        var c = Parse("""
            BPM 0 0 120
            BPM 0 48 240
            BRTAP 0 0 0
            BXHLD 0 0 1 144
            NMTTP 0 96 0 C 1 M1
            NMTHO 0 144 0 96 C 0 L1
            """);
        var text = c.Slice(0, c.EndTick, 0);
        foreach (string line in new[] { "T_REC_BXH\t1", "T_NUM_BRK\t2", "T_NUM_HLD\t1", "T_NUM_TAP\t1", "T_JUDGE_HLD\t3", "T_JUDGE_TAP\t2", "TTM_EACHPAIRS\t1", "TTM_SCR_SS\t6500", "TTM_SCR_ALL\t6700", "TTM_RAT_ACV\t10307" }) Assert.Contains(line + Environment.NewLine, text);
    }

    [Fact]
    public void Legacy103DoesNotUpgradeRowsOrAddModernStats()
    {
        var c = PracticeChart.Parse(Header.Replace("1.05.00", "1.03.00") + "\nSTR 0 0 1\nSI_ 0 0 1 96 24 3\nXHO 1 0 7 96");
        var text = c.Slice(0, 120, 0); Assert.Contains("T_REC_SLD\t1", text); Assert.DoesNotContain("T_REC_BSL", text);
        Assert.Equal(120L, PracticeChart.Parse(text).Notes[1].EndTick);
    }

    [Theory]
    [InlineData("SEF 0 96 1")]
    [InlineData("T_REC_UNKNOWN 0")]
    [InlineData("NMTAP 0 0 8")]
    [InlineData("NMTAP 0 384 1")]
    [InlineData("NMSI_ 0 0 0 -1 12 3")]
    [InlineData("NMSI_ 0 0 0 0 0 3")]
    [InlineData("NMHLD 0 0 0 1 trailing")]
    [InlineData("CNSI_ 0 0 0 0 48 2")]
    [InlineData("NMTTP 0 0 0 Q 3 XXL")]
    [InlineData("BPM 0 96 NaN")]
    [InlineData("BPM 0 0 100\nBPM 0 0 120")]
    public void RefusesUnsupportedOrMalformedInput(string row) => Assert.Throws<InvalidDataException>(() => Parse("NMTAP 1 0 0\n" + row));

    [Fact]
    public void RefusesEmptySegmentAndOutOfRangeArguments()
    {
        var c = Parse("NMTAP 1 0 7"); Assert.Throws<InvalidDataException>(() => c.Slice(0, 96, 0));
        Assert.Throws<InvalidDataException>(() => c.Slice(0, 386, 0)); Assert.Throws<InvalidDataException>(() => c.Slice(384, 384, 0));
        Assert.Throws<InvalidDataException>(() => c.Slice(384, 385, -1)); Assert.Throws<InvalidDataException>(() => c.LeadTicks(0, double.PositiveInfinity));
    }
}
