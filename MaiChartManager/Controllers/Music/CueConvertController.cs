using MaiChartManager.Attributes;
using MaiChartManager.Utils;
using Microsoft.AspNetCore.Mvc;

namespace MaiChartManager.Controllers.Music;

[ApiController]
[Route("MaiChartManagerServlet/[action]Api")]
public class CueConvertController(StaticSettings settings, ILogger<CueConvertController> logger) : ControllerBase
{
    [NoCache]
    [HttpGet("{id:int}")]
    public async Task<ActionResult> GetMusicWav(int id)
    { // 直接根据ID从全局字典中读取音频视频封面资源，而不是具体的读特定assetDir下的资源，这是正确的预期行为，适配的是通过OPT修复A000中资源的“bug”的场景。
        var cachePath = await AudioConvert.GetCachedWavPath(id);
        if (cachePath is null)
        {
            return NotFound();
        }

        return PhysicalFile(cachePath, "audio/wav", enableRangeProcessing: true);
    }

    [HttpPut("{assetDir}/{id:int}")]
    [DisableRequestSizeLimit]
    public void SetAudio(int id, [FromForm] float padding, IFormFile file, IFormFile? awb, IFormFile? preview, string assetDir, [FromForm] bool ignoreGapless = false)
    {
        id %= 10000;
        var assetDirPath = StaticSettings.GetAssetDirPath(assetDir);
        var targetAcbPath = Path.Combine(assetDirPath, "SoundData", $"music{id:000000}.acb");
        var targetAwbPath = Path.Combine(assetDirPath, "SoundData", $"music{id:000000}.awb");
        Directory.CreateDirectory(Path.GetDirectoryName(targetAcbPath));

        if (Path.GetExtension(file.FileName).Equals(".acb", StringComparison.InvariantCultureIgnoreCase))
        {
            if (awb is null) throw new Exception(Locale.AcbRequiresAwb);
            using var write = System.IO.File.Open(targetAcbPath, FileMode.Create);
            file.CopyTo(write);
            using var writeAwb = System.IO.File.Open(targetAwbPath, FileMode.Create);
            awb.CopyTo(writeAwb);
        }
        else
        {
            Audio.ConvertToMai(file.FileName, targetAcbPath, padding, file.OpenReadStream(), preview?.FileName, preview?.OpenReadStream(), forceUseNAudio: ignoreGapless);
        }

        StaticSettings.AcbAwb[$"music{id:000000}.acb"] = targetAcbPath;
        StaticSettings.AcbAwb[$"music{id:000000}.awb"] = targetAwbPath;
    }

    public record SetAudioPreviewRequest(double StartTime, double EndTime);

    [HttpPost("{id:int}")]
    public async Task SetAudioPreview(int id, [FromBody] SetAudioPreviewRequest request)
    {
#if WINDOWS
        if (IapManager.License != IapManager.LicenseStatus.Active) return;
#endif
        id %= 10000;
        var cachePath = await AudioConvert.GetCachedWavPath(id);
        var targetAcbPath = StaticSettings.AcbAwb[$"music{id:000000}.acb"];
        if (cachePath is null) throw new Exception(Locale.AudioFileNotFound);

        var loopStart = TimeSpan.FromSeconds(request.StartTime);
        var loopEnd = TimeSpan.FromSeconds(request.EndTime);

        var acbBytes = await CriUtils.CreateAcbWithPreview(cachePath, await System.IO.File.ReadAllBytesAsync(StaticSettings.AcbAwb[$"music{id:000000}.awb"]), loopStart, loopEnd);
        await System.IO.File.WriteAllBytesAsync(targetAcbPath, acbBytes);
    }

    [HttpGet("{id:int}")]
    public CriUtils.AudioPreviewTime GetAudioPreviewTime(int id)
    {
        id %= 10000;
        try
        {
            return CriUtils.GetAudioPreviewTime(StaticSettings.AcbAwb[$"music{id:000000}.acb"]);
        }
        catch
        {
            return new CriUtils.AudioPreviewTime(-1, -1);
        }
    }
}