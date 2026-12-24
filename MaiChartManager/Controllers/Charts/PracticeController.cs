using System.Net;
using System.Text.Json;
using MaiChartManager.Controllers.Charts.Services;
using Microsoft.AspNetCore.Mvc;

namespace MaiChartManager.Controllers.Charts;

[ApiController]
[Route("MaiChartManagerServlet/[action]Api/{assetDir}/{id:int}/{level:int}")]
public sealed class PracticeController(
    StaticSettings settings,
    ILogger<PracticeController> logger) : ControllerBase
{
    public sealed record PracticeTimeline(
        int Resolution,
        long EndTick,
        IReadOnlyList<PracticeChart.Tempo> Tempos,
        IReadOnlyList<PracticeChart.Meter> Meters,
        IReadOnlyList<PracticeChart.NoteRange> Notes,
        string OptName,
        string BaseTitle,
        int AudioId,
        int GenreId,
        int AddVersionId);

    public sealed record PracticeProgress(
        string Stage,
        int Part,
        int Parts,
        string Message,
        string? OptName = null,
        int[]? Ids = null,
        string[]? Titles = null);

    [HttpGet]
    public ActionResult<PracticeTimeline> PracticeChart(
        string assetDir,
        int id,
        int level)
    {
        try
        {
            var (music, chart, cue) = PracticeSongs.Read(settings, assetDir, id, level);
            var category = PracticeSongs.GetDefaultCategory(settings);
            var optName = PracticeOpt.SuggestName(StaticSettings.GamePath);
            var timeline = new PracticeTimeline(
                chart.Resolution,
                chart.EndTick,
                chart.Tempos,
                chart.Meters,
                chart.Notes,
                optName,
                music.Name,
                cue,
                category.GenreId,
                category.VersionId);
            return timeline;
        }
        catch (InvalidDataException e)
        {
            return BadRequest(e.Message);
        }
        catch (FileNotFoundException)
        {
            return NotFound("谱面或音频不存在。");
        }
    }

    [HttpPost, RequestSizeLimit(65536)]
    public async Task CreatePractice(
        string assetDir,
        int id,
        int level,
        PracticeSongs.Request request,
        CancellationToken token)
    {
        var remote = HttpContext.Connection.RemoteIpAddress;
        var origin = Request.Headers.Origin.ToString();
        var host = Request.Host.Host;
        var localOrigin = origin == "https://mcm.invalid"
            || origin.Equals($"{Request.Scheme}://{Request.Host}", StringComparison.OrdinalIgnoreCase);
        var localHost = host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || host is "127.0.0.1" or "[::1]";
        var loopback = remote != null
            && IPAddress.IsLoopback(remote.IsIPv4MappedToIPv6
                ? remote.MapToIPv4()
                : remote);
        var localAction = Request.Headers["X-MCM-Local-Action"] == "practice";

        if (!localHost || !loopback || !localAction || !localOrigin)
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

        Response.ContentType = "application/x-ndjson; charset=utf-8";
        Response.Headers.CacheControl = "no-store";

        async Task Send(PracticeProgress item)
        {
            var json = JsonSerializer.Serialize(item, JsonSerializerOptions.Web);
            await Response.WriteAsync(json + "\n", token);
            await Response.Body.FlushAsync(token);
        }

        try
        {
            var result = await PracticeSongs.Generate(
                settings,
                assetDir,
                id,
                level,
                request,
                progress => Send(new(
                    progress.Stage,
                    progress.Part,
                    progress.Parts,
                    progress.Message)),
                token);

            await Send(new(
                "done",
                result.Ids.Length,
                result.Ids.Length,
                "练习曲已加入曲库。",
                result.OptName,
                result.Ids,
                result.Titles));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (StaticSettings.AssetDirPublishedException e)
        {
            logger.LogWarning(
                e,
                "Opt {OptName} published without a confirmed library refresh",
                e.OptName);
            if (!token.IsCancellationRequested)
                await Send(new("published", 0, 0, e.Message, e.OptName));
        }
        catch (Exception e)
        {
            var message = e switch
            {
                UnauthorizedAccessException => "游戏目录或源曲不可访问。",
                InvalidDataException => e.Message,
                IOException => e.Message,
                _ => "生成失败。请检查目标曲库后再尝试。"
            };
            logger.LogWarning(e, "Practice generation failed");
            if (!token.IsCancellationRequested)
                await Send(new("error", 0, 0, message));
        }
    }
}
