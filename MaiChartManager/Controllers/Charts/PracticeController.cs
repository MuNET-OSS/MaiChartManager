using System.Net;
using System.Text.Json;
using MaiChartManager.Controllers.Charts.Services;
using Microsoft.AspNetCore.Mvc;

namespace MaiChartManager.Controllers.Charts;

[ApiController]
[Route("MaiChartManagerServlet/[action]Api/{assetDir}/{id:int}/{level:int}")]
public sealed class PracticeController(StaticSettings settings, ILogger<PracticeController> logger) : ControllerBase
{
    private static readonly SemaphoreSlim Generation = new(1, 1);

    [HttpGet]
    public IActionResult PracticeChart(string assetDir, int id, int level)
    {
        try
        {
            var (music, chart, cue) = PracticeSongs.Read(settings, assetDir, id, level);
            return Ok(new { chart.Resolution, chart.EndTick, chart.Tempos, chart.Meters, chart.Notes,
                OptName = PracticeOpt.SuggestName(StaticSettings.GamePath), BaseTitle = music.Name, AudioId = cue });
        }
        catch (InvalidDataException e) { return BadRequest(e.Message); }
        catch (FileNotFoundException) { return NotFound("谱面或音频不存在。"); }
    }

    [HttpPost, RequestSizeLimit(65536)]
    public async Task CreatePractice(string assetDir, int id, int level, PracticeSongs.Request request, CancellationToken token)
    {
        var remote = HttpContext.Connection.RemoteIpAddress;
        var origin = Request.Headers.Origin.ToString();
        if (remote == null || !IPAddress.IsLoopback(remote.IsIPv4MappedToIPv6 ? remote.MapToIPv4() : remote) ||
            Request.Headers["X-MCM-Local-Action"] != "practice" ||
            (origin != "https://mcm.invalid" && !origin.Equals($"{Request.Scheme}://{Request.Host}", StringComparison.OrdinalIgnoreCase)))
        {
            Response.StatusCode = 403;
            return;
        }
#if WINDOWS
        if (IapManager.License != IapManager.LicenseStatus.Active)
        {
            Response.StatusCode = 403;
            await Response.WriteAsync("生成练习曲需要有效许可。", token);
            return;
        }
#endif
        if (!await Generation.WaitAsync(0, token)) { Response.StatusCode = 429; return; }
        Response.ContentType = "application/x-ndjson; charset=utf-8";
        Response.Headers.CacheControl = "no-store";
        async Task Send(object item)
        {
            await Response.WriteAsync(JsonSerializer.Serialize(item, JsonSerializerOptions.Web) + "\n", token);
            await Response.Body.FlushAsync(token);
        }
        try
        {
            var result = await PracticeSongs.Generate(settings, assetDir, id, level, request, p => Send(p), token);
            await Send(new { stage = "done", part = result.Ids.Length, parts = result.Ids.Length, message = "练习曲已加入曲库。", result.OptName, result.Ids, result.Titles });
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception e)
        {
            var message = e switch
            {
                UnauthorizedAccessException => "游戏目录或源曲不可访问。",
                InvalidDataException => e.Message,
                IOException => e.Message,
                _ => "生成失败。请检查目标曲库后再尝试。"
            };
            try { logger.LogWarning("Practice generation failed: {Kind}", e.GetType().Name); } catch { }
            if (!token.IsCancellationRequested) await Send(new { stage = "error", part = 0, parts = 0, message });
        }
        finally { Generation.Release(); }
    }
}
