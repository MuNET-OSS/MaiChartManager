using System.Diagnostics;
using MaiChartManager.Models;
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
        var processes = Process.GetProcessesByName("Sinmai");
        try
        {
            if (processes.Length == 0)
                return (false, null, null);

            var proc = processes[0];
            int? pid = null;
            bool? pathMatches = null;

            try
            {
                pid = proc.Id;
            }
            catch
            {
                // 进程恰好退出
            }

            if (!string.IsNullOrWhiteSpace(StaticSettings.GamePath))
            {
                try
                {
                    var exePath = proc.MainModule?.FileName;
                    var procDir = string.IsNullOrWhiteSpace(exePath) ? null : Path.GetDirectoryName(exePath);
                    if (!string.IsNullOrWhiteSpace(procDir))
                    {
                        var normalizedProcDir = Path.GetFullPath(procDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                        var normalizedGamePath = Path.GetFullPath(StaticSettings.GamePath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
                        pathMatches = string.Equals(normalizedProcDir, normalizedGamePath, comparison);
                    }
                }
                catch
                {
                    // 权限不足或进程已退出时无法读取 MainModule
                    pathMatches = null;
                }
            }

            return (true, pid, pathMatches);
        }
        finally
        {
            foreach (var p in processes)
            {
                p.Dispose();
            }
        }
    }
}