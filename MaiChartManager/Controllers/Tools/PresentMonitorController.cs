using System.Text.Json;
using System.Text.Json.Serialization;
using MaiChartManager.Models;
using MaiChartManager.Services;
using Microsoft.AspNetCore.Mvc;

namespace MaiChartManager.Controllers.Tools;

[ApiController]
[Route("MaiChartManagerServlet/[action]Api")]
public class PresentMonitorController(IPresentMonitorService monitorService) : ControllerBase
{
    private static readonly JsonSerializerOptions SseJsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    [HttpGet]
    public PresentMonitorSnapshotDto GetPresentMonitorStatus()
    {
        return monitorService.GetSnapshot();
    }

    [HttpPost]
    public Task<PresentMonitorStartResultDto> StartPresentMonitor(CancellationToken ct)
    {
        return monitorService.StartAsync(ct);
    }

    [HttpPost]
    public async Task<IActionResult> StopPresentMonitor()
    {
        await monitorService.StopAsync();
        return Ok();
    }

    [HttpPost]
    public IActionResult ClearPresentMonitorEvents()
    {
        monitorService.ClearEvents();
        return Ok();
    }

    [HttpGet]
    public async Task PresentMonitorEvents(CancellationToken ct)
    {
        Response.Headers.ContentType = "text/event-stream";
        Response.Headers.CacheControl = "no-cache";
        Response.Headers.Connection = "keep-alive";

        try
        {
            await foreach (var snapshot in monitorService.SubscribeAsync(ct))
            {
                var json = JsonSerializer.Serialize(snapshot, SseJsonOptions);
                await Response.WriteAsync($"data: {json}\n\n", ct);
                await Response.Body.FlushAsync(ct);
            }
        }
        catch (OperationCanceledException)
        {
            // 客户端断开 SSE 连接
        }
    }
}
