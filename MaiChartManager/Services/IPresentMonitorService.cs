using MaiChartManager.Models;

namespace MaiChartManager.Services;

public interface IPresentMonitorService
{
    PresentMonitorSnapshotDto GetSnapshot();
    Task<PresentMonitorStartResultDto> StartAsync(CancellationToken ct = default);
    Task StopAsync();
    void ClearEvents();
    IAsyncEnumerable<PresentMonitorSnapshotDto> SubscribeAsync(CancellationToken ct);
}
