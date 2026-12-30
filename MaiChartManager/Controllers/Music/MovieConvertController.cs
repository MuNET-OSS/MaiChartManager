using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MaiChartManager.Utils;
using Microsoft.AspNetCore.Mvc;

namespace MaiChartManager.Controllers.Music;

[ApiController]
[Route("MaiChartManagerServlet/[action]Api")]
public class MovieConvertController(ILogger<MovieConvertController> logger) : ControllerBase
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private record SseErrorPayload(string Message, string? Detail);

    [HttpGet("{id:int}")]
    [HttpHead("{id:int}")]
    public async Task<ActionResult> GetPreviewMovie(int id)
    { // 直接根据ID从全局字典中读取音频视频封面资源，而不是具体的读特定assetDir下的资源，这是正确的预期行为，适配的是通过OPT修复A000中资源的“bug”的场景。
        if (!StaticSettings.Config.EnablePreviewMovie) return NotFound(); // 如果配置项被关闭，则一律按没有PV处理

        var mp4Path = await GetMovieCachedMp4Path(id);
        if (mp4Path != null) return PhysicalFile(mp4Path, "video/mp4", enableRangeProcessing: true); 
        else return NotFound();
    }
    
    [NonAction]
    public async Task<string?> GetMovieCachedMp4Path(int id)
    {
        id %= 10000;
        if (!StaticSettings.MovieDataMap.TryGetValue(id, out var moviePath) || !System.IO.File.Exists(moviePath))
            return null;
        var ext = Path.GetExtension(moviePath);
        if (ext.Equals(".mp4", StringComparison.OrdinalIgnoreCase))
            return moviePath; // 已经是MP4，直接返回
        else if (ext.Equals(".dat", StringComparison.OrdinalIgnoreCase) || ext.Equals(".usm", StringComparison.OrdinalIgnoreCase))
        { // 需要进行转码
            var cachePath = GenerateMovieCachePath(moviePath);
            if (!System.IO.File.Exists(cachePath))
            {
                var stopwatch = Stopwatch.StartNew();
                // 使用MediaCache提供的原子写入方法，避免转换中断后留下文件名正确但内容不完整的视频。
                await MediaCache.WriteAsync(cachePath, tempPath => VideoConvert.ConvertUsmToMp4(moviePath, tempPath));
                logger.LogInformation("GetMovieCachedMp4Path：已将{src}转码为{dst}，耗时{elapsed}ms", moviePath, cachePath, stopwatch.ElapsedMilliseconds);
            }
            return cachePath;
        }
        else return null; // 不是MP4也不是dat/usm，那我也不知道该怎么办了，当没有吧
    }

    private static string GenerateMovieCachePath(string moviePath)
    {
        var fileInfo = new FileInfo(moviePath);
        var cacheKey = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            $"{fileInfo.FullName}\0{fileInfo.Length}\0{fileInfo.LastWriteTimeUtc.Ticks}")));
        return Path.Combine(StaticSettings.tempPath, $"Movie_{cacheKey}.mp4");
    }

    public enum SetMovieEventType
    {
        Progress,
        Success,
        Error
    }

    [HttpPut("{assetDir}/{id:int}")]
    [DisableRequestSizeLimit]
    public async Task SetMovie(int id, [FromForm] double padding, IFormFile file, string assetDir)
    {
        id %= 10000;

        if (Path.GetExtension(file.FileName).Equals(".dat", StringComparison.InvariantCultureIgnoreCase))
        {
            var targetPath = Path.Combine(StaticSettings.GetAssetDirPath(assetDir), "MovieData", $"{id:000000}.dat");
            Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
            await using var stream = System.IO.File.Open(targetPath, FileMode.Create);
            await file.CopyToAsync(stream);
            StaticSettings.UpdateMovieDataMap(id, targetPath);
            return;
        }

#if WINDOWS
        if (IapManager.License != IapManager.LicenseStatus.Active) return;
#endif
        Response.Headers.Append("Content-Type", "text/event-stream");
        
        var tmpDir = Directory.CreateTempSubdirectory();
        logger.LogInformation("Temp dir: {tmpDir}", tmpDir.FullName);

        try
        {
            // 保存上传的文件到临时目录
            var srcFilePath = Path.Combine(tmpDir.FullName, Path.GetFileName(file.FileName));
            await using (var srcFileStream = System.IO.File.OpenWrite(srcFilePath))
            {
                await file.CopyToAsync(srcFileStream);
            }

            // 目标路径
            var targetPath = Path.Combine(StaticSettings.GetAssetDirPath(assetDir), "MovieData", $"{id:000000}.{(StaticSettings.Config.MovieCodec == MovieCodec.ForceH264 ? "mp4" : "dat")}");

            // 使用工具类转换视频
            await VideoConvert.ConvertVideo(new VideoConvert.VideoConvertOptions
            {
                InputPath = srcFilePath,
                OutputPath = targetPath,
                NoScale = StaticSettings.Config.NoScale,
                UseH264 = StaticSettings.Config.MovieCodec == MovieCodec.ForceH264,
                UseYuv420p = StaticSettings.Config.Yuv420p,
                Padding = padding,
                ContentType = file.ContentType,
                OnProgress = async percent =>
                {
                    await Response.WriteAsync($"event: {SetMovieEventType.Progress}\ndata: {percent}\n\n");
                    await Response.Body.FlushAsync();
                }
            });

            StaticSettings.UpdateMovieDataMap(id, targetPath);
            await Response.WriteAsync($"event: {SetMovieEventType.Success}\ndata: {SetMovieEventType.Success}\n\n");
            await Response.Body.FlushAsync();
        }
        catch (Exception e)
        {
            logger.LogError(e, "Failed to convert video");
            SentrySdk.CaptureException(e);
            await WriteError(e);
            await Response.Body.FlushAsync();
        }
        finally
        {
            // 清理临时目录
            try
            {
                tmpDir.Delete(true);
            }
            catch
            {
                // 忽略清理错误
            }
        }
    }

    private async Task WriteError(Exception exception)
    {
        var detail = exception is VideoConversionException videoConversionException
            ? videoConversionException.Detail
            : exception.ToString();
        var payload = JsonSerializer.Serialize(new SseErrorPayload(exception.Message, detail), JsonOptions);
        await Response.WriteAsync($"event: {SetMovieEventType.Error}\ndata: {payload}\n\n");
    }
}
