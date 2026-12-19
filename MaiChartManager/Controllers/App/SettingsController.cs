using System.Text.Json;
using Microsoft.AspNetCore.Mvc;

namespace MaiChartManager.Controllers.App;

public class SettingsDto
{
    public MovieCodec MovieCodec { get; set; }
    public bool Yuv420p { get; set; }
    public bool NoScale { get; set; }
    public bool IgnoreLevel { get; set; }
    public bool DisableBga { get; set; }
    public bool EnablePreviewMovie { get; set; }
    public bool ConvertJacketToAssetBundle { get; set; }
    public int UiZoom { get; set; }
    public double TargetDpiScale { get; set; }
}

[ApiController]
[Route("MaiChartManagerServlet/[action]Api")]
public class SettingsController(MaiChartManager.Platform.IAppShell appShell) : ControllerBase
{
    [HttpGet]
    public SettingsDto GetSettings()
    {
        return new SettingsDto
        {
            MovieCodec = StaticSettings.Config.MovieCodec,
            Yuv420p = StaticSettings.Config.Yuv420p,
            NoScale = StaticSettings.Config.NoScale,
            IgnoreLevel = StaticSettings.Config.IgnoreLevel,
            DisableBga = StaticSettings.Config.DisableBga,
            EnablePreviewMovie = StaticSettings.Config.EnablePreviewMovie,
            ConvertJacketToAssetBundle = StaticSettings.Config.ConvertJacketToAssetBundle,
            UiZoom = StaticSettings.Config.UiZoom,
            TargetDpiScale = appShell.GetTargetDpiScale(),
        };
    }

    [HttpPut]
    public void SetSettings([FromBody] SettingsDto dto)
    {
        StaticSettings.Config.MovieCodec = dto.MovieCodec;
        StaticSettings.Config.Yuv420p = dto.Yuv420p;
        StaticSettings.Config.NoScale = dto.NoScale;
        StaticSettings.Config.IgnoreLevel = dto.IgnoreLevel;
        StaticSettings.Config.DisableBga = dto.DisableBga;
        StaticSettings.Config.EnablePreviewMovie = dto.EnablePreviewMovie;
        StaticSettings.Config.ConvertJacketToAssetBundle = dto.ConvertJacketToAssetBundle;
        StaticSettings.Config.Save();
    }
}
