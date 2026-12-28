using System.Diagnostics;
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
        var processes = OperatingSystem.IsLinux()
            ? SinmaiProcessLocator.GetProcesses()
            : Process.GetProcessesByName("Sinmai");
        try
        {
            if (processes.Length == 0)
                return (false, null, null);

            string? normalizedGamePath = null;
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (!string.IsNullOrWhiteSpace(StaticSettings.GamePath))
            {
                normalizedGamePath = OperatingSystem.IsLinux()
                    ? SinmaiProcessLocator.NormalizeDirectoryPath(StaticSettings.GamePath)
                    : Path.GetFullPath(StaticSettings.GamePath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }

            (bool Running, int? Pid, bool? PathMatches)? unknownCandidate = null;
            (bool Running, int? Pid, bool? PathMatches)? firstMismatch = null;

            foreach (var proc in processes)
            {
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

                if (normalizedGamePath != null)
                {
                    try
                    {
                        string? procDir;
                        if (OperatingSystem.IsLinux())
                        {
                            procDir = SinmaiProcessLocator.GetProcessDirectory(proc);
                        }
                        else
                        {
                            var exePath = proc.MainModule?.FileName;
                            procDir = string.IsNullOrWhiteSpace(exePath) ? null : Path.GetDirectoryName(exePath);
                        }
                        if (!string.IsNullOrWhiteSpace(procDir))
                        {
                            var normalizedProcDir = OperatingSystem.IsLinux()
                                ? SinmaiProcessLocator.NormalizeDirectoryPath(procDir)
                                : Path.GetFullPath(procDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                            pathMatches = string.Equals(normalizedProcDir, normalizedGamePath, comparison);
                        }
                    }
                    catch
                    {
                        // 权限不足或进程已退出时无法读取 MainModule
                        pathMatches = null;
                    }
                }

                if (pathMatches == true)
                    return (true, pid, true);

                if (pathMatches == null)
                    unknownCandidate ??= (true, pid, null);
                else
                    firstMismatch ??= (true, pid, false);
            }

            // 存在多个 Sinmai 实例时优先返回匹配当前目录的进程，其次无法读取路径的进程，避免误报目录不匹配
            return unknownCandidate ?? firstMismatch ?? (true, null, null);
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
