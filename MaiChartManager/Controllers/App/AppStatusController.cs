using MaiChartManager.Models;
using MaiChartManager.Utils;
using Microsoft.AspNetCore.Mvc;
#if WINDOWS
using MaiChartManager.Services.HardwareBridge;
#endif

namespace MaiChartManager.Controllers.App;

[ApiController]
[Route("MaiChartManagerServlet/[action]Api")]
public class AppStatusController(
    StaticSettings settings,
#if WINDOWS
    HardwareStatusCollector hardwareStatusCollector,
#endif
    ILogger<AppStatusController> logger) : ControllerBase
{
    [HttpGet]
    public IEnumerable<string> GetAppStartupErrors()
    {
        return StaticSettings.StartupErrorsList;
    }

    [HttpGet]
    public SystemStatusDto GetSystemStatus()
    {
        var (running, pid, pathMatches) = GetSinmaiProcessStatus();

#if WINDOWS
        PlayerHardwareStatusDto? player1 = null;
        PlayerHardwareStatusDto? player2 = null;
        try
        {
            (player1, player2) = hardwareStatusCollector.Collect();
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "采集硬件连接状态失败");
        }

        return new SystemStatusDto(
            SinmaiRunning: running,
            SinmaiPid: pid,
            SinmaiPathMatchesCurrent: pathMatches,
            GamePath: StaticSettings.GamePath,
            HardwareAvailable: true,
            Player1: player1,
            Player2: player2);
#else
        return new SystemStatusDto(
            SinmaiRunning: running,
            SinmaiPid: pid,
            SinmaiPathMatchesCurrent: pathMatches,
            GamePath: StaticSettings.GamePath,
            HardwareAvailable: false,
            Player1: null,
            Player2: null);
#endif
    }

    private static (bool Running, int? Pid, bool? PathMatches) GetSinmaiProcessStatus()
    {
        return SinmaiProcessLocator.GetStatus(StaticSettings.GamePath);
    }
}
