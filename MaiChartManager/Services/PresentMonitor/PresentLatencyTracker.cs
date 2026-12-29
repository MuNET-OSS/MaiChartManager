using MaiChartManager.Models;

namespace MaiChartManager.Services.PresentMonitor;

/// <summary>
/// 显示延迟（MsUntilDisplayed）实时滑窗与 1 秒分桶历史聚合器。
/// 独立为无平台依赖类，便于 Linux 下单元测试覆盖。
/// </summary>
internal sealed class PresentLatencyTracker
{
    public const int MaxHistoryPoints = 60;
    public const long WindowMs = 1000;
    public const long BucketMs = 1000;
    public const long StaleTimeoutMs = 2000;
    public const double MaxValidLatencyMs = 1000.0;

    private readonly Queue<(long TickMs, double LatencyMs)> _realtimeWindow = new();
    private readonly Queue<DisplayLatencyPointDto> _history = new(MaxHistoryPoints);
    private readonly List<double> _bucketValues = new(128);

    private long _lastSampleTickMs;
    private long _bucketStartTickMs;
    private long _bucketTimestampMs;
    private int _bucketDirectCount;
    private int _bucketComposedCount;
    private int _bucketUnknownCount;

    public void RecordSample(
        long tickMs,
        long unixTimestampMs,
        double? msUntilDisplayed,
        PresentModeCategory category)
    {
        if (_bucketStartTickMs > 0 && tickMs - _bucketStartTickMs >= BucketMs)
        {
            FlushCurrentBucket();
        }

        if (msUntilDisplayed is not { } value || !double.IsFinite(value) || value <= 0 || value > MaxValidLatencyMs)
            return;

        _realtimeWindow.Enqueue((tickMs, value));
        EvictStaleRealtimeSamples(tickMs);
        _lastSampleTickMs = tickMs;

        if (_bucketStartTickMs == 0)
        {
            _bucketStartTickMs = tickMs;
            _bucketTimestampMs = unixTimestampMs;
        }

        _bucketValues.Add(value);
        switch (category)
        {
            case PresentModeCategory.HardwareDirect:
                _bucketDirectCount++;
                break;
            case PresentModeCategory.DwmComposed:
                _bucketComposedCount++;
                break;
            default:
                _bucketUnknownCount++;
                break;
        }
    }

    public (double? AvgMs, double? P95Ms) GetRealtimeStats(long nowTickMs)
    {
        EvictStaleRealtimeSamples(nowTickMs);
        if (_lastSampleTickMs == 0 || nowTickMs - _lastSampleTickMs > StaleTimeoutMs || _realtimeWindow.Count == 0)
            return (null, null);

        var values = new List<double>(_realtimeWindow.Count);
        foreach (var item in _realtimeWindow)
            values.Add(item.LatencyMs);

        return ComputeAvgAndP95(values);
    }

    public DisplayLatencyPointDto[] GetHistorySnapshot(long nowTickMs)
    {
        if (_bucketStartTickMs > 0 && nowTickMs - _bucketStartTickMs >= BucketMs)
        {
            FlushCurrentBucket();
        }

        return [.. _history];
    }

    public void ResetRealtime()
    {
        FlushCurrentBucket();
        _realtimeWindow.Clear();
        _lastSampleTickMs = 0;
    }

    public void ClearAll()
    {
        _realtimeWindow.Clear();
        _history.Clear();
        _bucketValues.Clear();
        _lastSampleTickMs = 0;
        _bucketStartTickMs = 0;
        _bucketTimestampMs = 0;
        _bucketDirectCount = 0;
        _bucketComposedCount = 0;
        _bucketUnknownCount = 0;
    }

    private void EvictStaleRealtimeSamples(long nowTickMs)
    {
        while (_realtimeWindow.Count > 0 && nowTickMs - _realtimeWindow.Peek().TickMs > WindowMs)
            _realtimeWindow.Dequeue();
    }

    private void FlushCurrentBucket()
    {
        if (_bucketValues.Count > 0)
        {
            var (avg, p95) = ComputeAvgAndP95(_bucketValues);
            // 平手偏向 DwmComposed，避免短暂混帧掩盖合成回退问题
            var dominantCategory = _bucketDirectCount == 0 && _bucketComposedCount == 0
                ? PresentModeCategory.Unknown
                : _bucketComposedCount >= _bucketDirectCount
                    ? PresentModeCategory.DwmComposed
                    : PresentModeCategory.HardwareDirect;

            if (_history.Count >= MaxHistoryPoints)
                _history.Dequeue();

            _history.Enqueue(new DisplayLatencyPointDto(
                TimestampMs: _bucketTimestampMs,
                AvgMs: avg,
                P95Ms: p95,
                Category: dominantCategory));
        }

        _bucketValues.Clear();
        _bucketStartTickMs = 0;
        _bucketTimestampMs = 0;
        _bucketDirectCount = 0;
        _bucketComposedCount = 0;
        _bucketUnknownCount = 0;
    }

    private static (double AvgMs, double P95Ms) ComputeAvgAndP95(List<double> values)
    {
        double sum = 0;
        foreach (var v in values)
            sum += v;
        var avg = Math.Round(sum / values.Count, 2);

        values.Sort();
        var idx = Math.Clamp((int)Math.Ceiling(0.95 * values.Count) - 1, 0, values.Count - 1);
        var p95 = Math.Round(values[idx], 2);

        return (avg, p95);
    }
}
