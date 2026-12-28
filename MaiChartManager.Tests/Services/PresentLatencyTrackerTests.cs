using MaiChartManager.Models;
using MaiChartManager.Services.PresentMonitor;

namespace MaiChartManager.Tests.Services;

public class PresentLatencyTrackerTests
{
    [Fact]
    public void InvalidSamples_AreIgnoredAndDoNotCreateBuckets()
    {
        var tracker = new PresentLatencyTracker();

        tracker.RecordSample(1000, 1_700_000_001_000, null, PresentModeCategory.HardwareDirect);
        tracker.RecordSample(1100, 1_700_000_001_100, 0, PresentModeCategory.HardwareDirect);
        tracker.RecordSample(1200, 1_700_000_001_200, -5, PresentModeCategory.HardwareDirect);
        tracker.RecordSample(1300, 1_700_000_001_300, double.NaN, PresentModeCategory.HardwareDirect);
        tracker.RecordSample(1400, 1_700_000_001_400, double.PositiveInfinity, PresentModeCategory.HardwareDirect);
        tracker.RecordSample(1500, 1_700_000_001_500, PresentLatencyTracker.MaxValidLatencyMs + 0.1, PresentModeCategory.HardwareDirect);

        var (avg, p95) = tracker.GetRealtimeStats(1600);
        Assert.Null(avg);
        Assert.Null(p95);
        Assert.Empty(tracker.GetHistorySnapshot(3000));
    }

    [Fact]
    public void RealtimeStats_ComputesWindowAvgP95AndClearsWhenStale()
    {
        var tracker = new PresentLatencyTracker();

        // 旧样本应在 1s 滑动窗口内被驱逐
        tracker.RecordSample(1000, 1_700_000_001_000, 100.0, PresentModeCategory.DwmComposed);
        for (var i = 1; i <= 20; i++)
        {
            tracker.RecordSample(2000 + i * 10, 1_700_000_002_000 + i * 10, i, PresentModeCategory.HardwareDirect);
        }

        var (avg, p95) = tracker.GetRealtimeStats(2250);
        Assert.Equal(10.5, avg);
        Assert.Equal(19.0, p95);

        // 超过 StaleTimeoutMs (2000ms) 后应清空为 null
        var (staleAvg, staleP95) = tracker.GetRealtimeStats(2200 + PresentLatencyTracker.StaleTimeoutMs + 1);
        Assert.Null(staleAvg);
        Assert.Null(staleP95);
    }

    [Fact]
    public void BucketFlush_FlushesAcrossSecondsAndPrefersDwmComposedOnTie()
    {
        var tracker = new PresentLatencyTracker();

        // 第 1 个桶：HardwareDirect 与 DwmComposed 各 2 帧（平手偏向 DwmComposed）
        tracker.RecordSample(1000, 1_700_000_001_000, 10, PresentModeCategory.HardwareDirect);
        tracker.RecordSample(1100, 1_700_000_001_100, 20, PresentModeCategory.HardwareDirect);
        tracker.RecordSample(1200, 1_700_000_001_200, 30, PresentModeCategory.DwmComposed);
        tracker.RecordSample(1300, 1_700_000_001_300, 40, PresentModeCategory.DwmComposed);

        Assert.Empty(tracker.GetHistorySnapshot(1500));

        // 跨秒后自动归档第 1 个桶
        tracker.RecordSample(2000, 1_700_000_002_000, 8, PresentModeCategory.HardwareDirect);
        tracker.RecordSample(2100, 1_700_000_002_100, 12, PresentModeCategory.HardwareDirect);
        tracker.RecordSample(2200, 1_700_000_002_200, 30, PresentModeCategory.DwmComposed);

        // 通过 GetHistorySnapshot 推进时间归档第 2 个桶
        var history = tracker.GetHistorySnapshot(3100);
        Assert.Equal(2, history.Length);

        Assert.Equal(1_700_000_001_000, history[0].TimestampMs);
        Assert.Equal(25.0, history[0].AvgMs);
        Assert.Equal(40.0, history[0].P95Ms);
        Assert.Equal(PresentModeCategory.DwmComposed, history[0].Category);

        Assert.Equal(1_700_000_002_000, history[1].TimestampMs);
        Assert.Equal(16.67, history[1].AvgMs);
        Assert.Equal(30.0, history[1].P95Ms);
        Assert.Equal(PresentModeCategory.HardwareDirect, history[1].Category);
    }

    [Fact]
    public void History_KeepsOnlyLatest60Buckets()
    {
        var tracker = new PresentLatencyTracker();

        for (var sec = 0; sec < 75; sec++)
        {
            var tick = 1000L + sec * 1000L;
            var unix = 1_700_000_000_000L + sec * 1000L;
            tracker.RecordSample(tick, unix, 5 + sec * 0.1, PresentModeCategory.HardwareDirect);
        }

        var history = tracker.GetHistorySnapshot(76_000L);
        Assert.Equal(PresentLatencyTracker.MaxHistoryPoints, history.Length);
        Assert.Equal(1_700_000_015_000L, history[0].TimestampMs);
        Assert.Equal(1_700_000_074_000L, history[^1].TimestampMs);
    }

    [Fact]
    public void ResetRealtime_PreservesHistoryWhileClearAllRemovesEverything()
    {
        var tracker = new PresentLatencyTracker();

        tracker.RecordSample(1000, 1_700_000_001_000, 12.5, PresentModeCategory.HardwareDirect);
        tracker.RecordSample(1200, 1_700_000_001_200, 17.5, PresentModeCategory.HardwareDirect);

        tracker.ResetRealtime();

        var (avg, p95) = tracker.GetRealtimeStats(1300);
        Assert.Null(avg);
        Assert.Null(p95);

        var historyAfterReset = tracker.GetHistorySnapshot(1300);
        Assert.Single(historyAfterReset);
        Assert.Equal(15.0, historyAfterReset[0].AvgMs);

        tracker.ClearAll();

        Assert.Empty(tracker.GetHistorySnapshot(1300));
        var (avgAfterClear, p95AfterClear) = tracker.GetRealtimeStats(1300);
        Assert.Null(avgAfterClear);
        Assert.Null(p95AfterClear);
    }
}
