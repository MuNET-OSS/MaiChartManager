using MaiChartManager.Services.ChartSplitting;
using Microsoft.AspNetCore.Mvc;

namespace MaiChartManager.Controllers.Charts;

[ApiController]
[Route("MaiChartManagerServlet/[action]Api/{assetDir}/{songId:int}/{level:int}")]
public sealed class ChartSplitController(StaticSettings settings, ILogger<ChartSplitController> logger) : ControllerBase
{
    // The HCA codec is memory intensive. Reject concurrent jobs rather than queue unlimited requests.
    private static readonly SemaphoreSlim ExportSlot = new(1);
    private static readonly SemaphoreSlim TimelineSlots = new(2);
    private static readonly ChartSplitProgressStore Progress = new(TimeProvider.System);
    private SplitCaller Caller(string assetDir,int songId,int level) => new(assetDir,songId,level,
        HttpContext.Connection.RemoteIpAddress?.ToString() ?? "", HttpContext.User.Identity?.Name ?? "");

    [HttpGet, ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
    public IActionResult ChartSplitProgress(string assetDir,int songId,int level,[FromQuery] string? operationId)
    {
        if(!ChartSplitProgressStore.ValidToken(operationId,out var id))return NotFound();
        var status=Progress.Read(id,Caller(assetDir,songId,level));
        return status is null ? NotFound() : Ok(status);
    }

    [HttpGet]
    public IActionResult ChartSplitTimeline(string assetDir, int songId, int level)
    {
        if (!TimelineSlots.Wait(0)) return StatusCode(429, "时间轴正在加载，请稍后再试。");
        try
        {
            var (music, chart) = ChartSplitExportService.Resolve(settings, assetDir, songId, level);
            int? audioId;
            try { audioId = ChartSplitExportService.ResolveAudio(music).Id; }
            catch (FileNotFoundException) { audioId = null; } // Missing audio need not hide the chart timeline.
            return Ok(new { chart.Resolution, chart.EndTick, chart.Tempos, chart.Meters, chart.Notes, AudioId = audioId });
        }
        catch (Exception e) { return Failure(e); }
        finally { TimelineSlots.Release(); }
    }

    [HttpGet]
    public IActionResult ChartSplitRecommend(string assetDir,int songId,int level,[FromQuery] int parts=2,CancellationToken cancellationToken=default)
    {
        if(!TimelineSlots.Wait(0))return StatusCode(429,"正在检查曲库，请稍后再试。");
        try{var (music,_)=ChartSplitExportService.Resolve(settings,assetDir,songId,level);return Ok(ChartSplitExportService.Plan(settings,music,parts,null,cancellationToken));}
        catch(OperationCanceledException) when(cancellationToken.IsCancellationRequested){throw;}
        catch(Exception e){return Failure(e);}finally{TimelineSlots.Release();}
    }

    [HttpPost,RequestSizeLimit(65536)]
    public IActionResult ChartSplitPreflight(string assetDir,int songId,int level,[FromBody] ChartSplitRequest request,CancellationToken cancellationToken)
    {
        if(!TimelineSlots.Wait(0))return StatusCode(429,"正在检查曲库，请稍后再试。");
        try{var (music,chart)=ChartSplitExportService.Resolve(settings,assetDir,songId,level);ChartSplitExportService.ValidateCuts(chart,request); ChartSplitExportService.ResolveAudio(music);
            return Ok(ChartSplitExportService.Plan(settings,music,request.Cuts.Length+1,request,cancellationToken));}
        catch(OperationCanceledException) when(cancellationToken.IsCancellationRequested){throw;}
        catch(Exception e){return Failure(e);}finally{TimelineSlots.Release();}
    }

    [HttpPost,RequestSizeLimit(65536)]
    public async Task<IActionResult> ChartSplitInstall(string assetDir,int songId,int level,[FromBody] ChartSplitRequest request,CancellationToken cancellationToken,[FromQuery] string? operationId=null)
    {
        var ip=HttpContext.Connection.RemoteIpAddress;
        if(ip==null||!System.Net.IPAddress.IsLoopback(ip.IsIPv4MappedToIPv6?ip.MapToIPv4():ip))return StatusCode(403,"直接安装仅允许在本机操作。");
#if WINDOWS
        if(IapManager.License!=IapManager.LicenseStatus.Active)return StatusCode(403,"安装需要已激活的许可。");
#endif
        return await Run(assetDir,songId,level,request,operationId,true,cancellationToken);
    }

    [HttpPost, RequestSizeLimit(65536)]
    public async Task<IActionResult> ChartSplitExport(string assetDir, int songId, int level,
        [FromBody] ChartSplitRequest request, CancellationToken cancellationToken,[FromQuery] string? operationId=null)
    {
#if WINDOWS
        if (IapManager.License != IapManager.LicenseStatus.Active)
            return StatusCode(403, "谱面拆分导出需要已激活的许可。");
#endif
        return await Run(assetDir,songId,level,request,operationId,false,cancellationToken);
    }

    private async Task<IActionResult> Run(string assetDir,int songId,int level,ChartSplitRequest request,string? operationId,bool install,CancellationToken token)
    {
        Guid id=default;
        if(operationId!=null&&!ChartSplitProgressStore.ValidToken(operationId,out id))return BadRequest("无效的操作令牌。");
        if(!await ExportSlot.WaitAsync(0,token))return StatusCode(429,"另一个拆分操作正在进行。");
        ChartSplitWork? work=null;
        try {
            if(operationId!=null){
                // Register before semantic validation: a rejected cut list still has a queryable failed receipt.
                int parts=request.Cuts is { Length: >=1 and <=31 } cuts ? cuts.Length+1 : 0;
                work=Progress.TryStart(id,Caller(assetDir,songId,level),parts,out bool duplicate);
                if(work==null)return duplicate ? Conflict("该操作令牌已使用。") : StatusCode(429,"操作记录已满，请稍后再试。");
            }
            // CPU-heavy HCA conversion and the catalog scan are synchronous. One dedicated worker
            // (bounded by ExportSlot) lets ASP.NET handle status polls, without a detached job/retry.
            var result=await Task.Factory.StartNew<object>(()=>{
                token.ThrowIfCancellationRequested();
                var (music,chart)=ChartSplitExportService.Resolve(settings,assetDir,songId,level);
                return install ? ChartSplitExportService.Install(settings,music,chart,level,request,token,work) :
                    ChartSplitExportService.ExportTracked(settings,music,chart,level,request,token,null,work);
            },token,TaskCreationOptions.LongRunning,TaskScheduler.Default);
            // Install returned only after the atomic rename; exported means server ZIP is ready,
            // not that a browser has already received its bytes. FileStreamResult owns disposal.
            Progress.Finish(work,install?"installed":"exported");
            return install ? Ok((ChartSplitPlan)result) : File((FileStream)result,"application/zip",$"chart-split-{songId:D6}.zip");
        }catch(OperationCanceledException) when(token.IsCancellationRequested){Progress.Finish(work,"cancelled","操作已取消。");throw;}
        catch(Exception e){Progress.Finish(work,"failed",e switch {
            UnauthorizedAccessException => "没有读取或安装权限。", SplitConflict => "曲库或安装目标冲突。",
            FileNotFoundException or DirectoryNotFoundException => "缺少曲目资源。",InvalidDataException => "谱面或分段设置无效。",_ => "处理失败，请查看后端日志。"});return Failure(e);}
        finally{ExportSlot.Release();}
    }

    private IActionResult Failure(Exception e)
    {
        if (e is SplitConflict) return Conflict(e.Message);
        if (e is InvalidDataException) return BadRequest(e.Message);
        if (e is UnauthorizedAccessException) return StatusCode(403,"无法安全读取曲库或写入新 Opt；未覆盖已有文件。");
        if (e is FileNotFoundException or DirectoryNotFoundException) return NotFound("未找到曲目、谱面或对应资源。");
        // Some portable Windows hosts lack permission to register/write an EventLog source.
        // A broken logging provider must not replace the API's JSON/text error with a reset connection.
        try { logger.LogError(e,"Chart split failed"); }
        catch(Exception loggingError) when(loggingError is AggregateException or InvalidOperationException or UnauthorizedAccessException) {
            System.Diagnostics.Debug.WriteLine($"Chart split failed ({e.GetType().Name}); logging failed ({loggingError.GetType().Name}).");
        }
        return StatusCode(500, "拆分失败，请查看后端日志。");
    }
}
