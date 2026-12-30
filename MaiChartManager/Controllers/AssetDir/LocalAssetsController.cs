using MaiChartManager.Utils;
using Microsoft.AspNetCore.Mvc;
using MusicXml = MaiChartManager.Models.MusicXml;

namespace MaiChartManager.Controllers.AssetDir;

[ApiController]
[Route("MaiChartManagerServlet/[action]Api")]
public class LocalAssetsController(StaticSettings settings, ILogger<StaticSettings> logger) : ControllerBase
{
    [HttpGet]
    [Route("{fileName}")]
    public ActionResult GetLocalAsset(string fileName)
    {
        var fileNameSanitized = Path.GetFileName(fileName);
        string? foundPath;

        if (StaticSettings.IsStandaloneMode)
        {
            foundPath = FindImageInAssetDir(StaticSettings.StandaloneOptPath, fileNameSanitized);
        }
        else
        {
            foundPath = FindImageInDir(StaticSettings.ImageAssetsDir, fileNameSanitized);
            if (foundPath is null)
            {
                // 兜底从高优先级到低优先级扫描各资源目录中的标题图与 LocalAssets
                foreach (var assetDir in StaticSettings.AssetsDirs.OrderByDescending(it => it, StringComparer.OrdinalIgnoreCase))
                {
                    foundPath = FindImageInAssetDir(StaticSettings.GetAssetDirPath(assetDir), fileNameSanitized);
                    if (foundPath is not null) break;
                }
            }
        }

        if (foundPath is not null)
        {
            return PhysicalFile(foundPath, GetImageContentType(foundPath));
        }

        return NotFound();
    }

    private static string? FindImageInAssetDir(string assetDirPath, string fileNameSanitized)
    {
        if (string.IsNullOrEmpty(assetDirPath)) return null;

        var titleDir = PathUtils.ResolveIgnoreCase(assetDirPath, "Common", "Sprites", "Tab", "Title");
        var path = FindImageInDir(titleDir, fileNameSanitized);
        if (path is not null) return path;

        var localAssetsDir = PathUtils.ResolveIgnoreCase(assetDirPath, "LocalAssets");
        return FindImageInDir(localAssetsDir, fileNameSanitized);
    }

    private static string? FindImageInDir(string dir, string fileNameSanitized)
    {
        if (!Directory.Exists(dir)) return null;

        foreach (var extension in MusicXml.jacketExtensions)
        {
            var exact = Path.Combine(dir, $"{fileNameSanitized}.{extension}");
            if (System.IO.File.Exists(exact))
            {
                return exact;
            }
        }

        // 兼容 Linux 大小写敏感文件系统下文件名或扩展名大小写不一致的情况
        foreach (var file in Directory.EnumerateFiles(dir))
        {
            if (!string.Equals(Path.GetFileNameWithoutExtension(file), fileNameSanitized, StringComparison.OrdinalIgnoreCase))
                continue;
            var ext = Path.GetExtension(file).TrimStart('.').ToLowerInvariant();
            if (MusicXml.jacketExtensions.Contains(ext))
                return file;
        }

        return null;
    }

    private static string GetImageContentType(string path) =>
        Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" => "image/jpeg",
            ".png" => "image/png",
            _ => "application/octet-stream",
        };
}