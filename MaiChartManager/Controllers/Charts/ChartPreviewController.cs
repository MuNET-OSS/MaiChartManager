using Microsoft.AspNetCore.Mvc;
using MuConvert.mai;

namespace MaiChartManager.Controllers.Charts;

[ApiController]
[Route("MaiChartManagerServlet/[controller]Api/{assetDir}/{id:int}/{level:int}")]
public class ChartPreviewController(StaticSettings settings) : ControllerBase
{
    [HttpGet]
    public ActionResult<string> Maidata(int id, int level, string assetDir, [FromQuery] string? side = null)
    {
        var music = settings.GetMusic(id, assetDir);
        var chart = music?.Charts[level];
        if (chart == null)
        {
            return BadRequest("No chart found");
        }

        var chartPath = side is "L" or "R" ? chart.Path.Replace(".ma2", $"_{side}.ma2") : chart.Path;
        var path = Path.Combine(Path.GetDirectoryName(music!.FilePath)!, chartPath);
        if (!System.IO.File.Exists(path))
        {
            return BadRequest("No chart found");
        }

        var ma2Content = System.IO.File.ReadAllText(path);
        var (cvtChart, _) = new MA2Parser().Parse(ma2Content);
        var (simai, _) = new SimaiGenerator().Generate(cvtChart);
        
        return $"""
                &first=0
                &lv_1=1
                &inote_1={simai}
                """;
    }
}
