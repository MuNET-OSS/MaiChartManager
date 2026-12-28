using System.Diagnostics;
using System.Net;
using Microsoft.AspNetCore.Mvc;

namespace MaiChartManager.Controllers.Tools;

[ApiController]
[Route("MaiChartManagerServlet/[action]Api")]
public class AssetBundleViewerController(ILogger<AssetBundleViewerController> logger) : ControllerBase
{
    [HttpPost]
    public IActionResult LaunchAssetBundleViewer()
    {
        // 防止 export 模式下远程浏览器触发宿主机 GUI 进程
        if (HttpContext.Connection.RemoteIpAddress is not { } remoteIp || !IPAddress.IsLoopback(remoteIp))
            return StatusCode(StatusCodes.Status403Forbidden);

        var exePath = ResolveExecutablePath();
        if (exePath is null)
            return NotFound("AssetBundleViewer executable not found");

        try
        {
            // Windows 走 ShellExecute 以便在 MSIX/桌面正常唤起前台 GUI；Linux 必须禁用以避免走 xdg-open
            var process = Process.Start(new ProcessStartInfo
            {
                FileName = exePath,
                UseShellExecute = OperatingSystem.IsWindows(),
            });

            if (process is null)
                return StatusCode(StatusCodes.Status500InternalServerError, "Failed to launch AssetBundleViewer");

            // 仅释放托管句柄，不终止独立的查看器进程
            process.Dispose();
            return Ok();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "启动 AssetBundleViewer 失败：{Path}", exePath);
            return StatusCode(StatusCodes.Status500InternalServerError, ex.Message);
        }
    }

    private static string? ResolveExecutablePath()
    {
        if (OperatingSystem.IsWindows())
        {
            var winPath = Path.Combine(StaticSettings.exeDir, "AssetBundleViewer.exe");
            return System.IO.File.Exists(winPath) ? winPath : null;
        }

        // Linux 优先查找同目录二进制，回退到 Arch 包默认安装路径
        var localPath = Path.Combine(StaticSettings.exeDir, "asset-bundle-viewer");
        if (System.IO.File.Exists(localPath)) return localPath;

        const string usrBinPath = "/usr/bin/asset-bundle-viewer";
        return System.IO.File.Exists(usrBinPath) ? usrBinPath : null;
    }
}
