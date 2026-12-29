using System.Runtime.CompilerServices;
using MaiChartManager.Models;

namespace MaiChartManager.Services;

public sealed class UnsupportedPresentMonitorService : IPresentMonitorService
{
    private static readonly PresentMonitorSnapshotDto Snapshot = new(
        Available: false,
        OsBuild: null,
        Running: false,
        Starting: false,
        State: PresentMonitorState.Stopped,
        SinmaiRunning: false,
        SinmaiPid: null,
        SinmaiForeground: false,
        CurrentPresentMode: null,
        CurrentCategory: PresentModeCategory.Unknown,
        PresentRuntime: null,
        AllowsTearing: null,
        CurrentFps: null,
        AvgFrameTimeMs: null,
        AvgDisplayLatencyMs: null,
        P95DisplayLatencyMs: null,
        LatencyHistory: [],
        ForegroundTotalSeconds: 0,
        ForegroundDirectRatio: 0,
        ForegroundModeStats: [],
        Window: null,
        RecentEvents: [],
        LastError: null
    );

    public PresentMonitorSnapshotDto GetSnapshot() => Snapshot;

    public Task<PresentMonitorStartResultDto> StartAsync(CancellationToken ct = default) =>
        Task.FromResult(new PresentMonitorStartResultDto(
            Started: false,
            AlreadyRunning: false,
            Cancelled: false,
            Error: "Performance monitor is only available on Windows"
        ));

    public Task StopAsync() => Task.CompletedTask;

    public void ClearEvents() { }

    public async IAsyncEnumerable<PresentMonitorSnapshotDto> SubscribeAsync(
        [EnumeratorCancellation] CancellationToken ct)
    {
        yield return Snapshot;
        await Task.CompletedTask;
    }
}
