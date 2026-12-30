using System.Diagnostics;
using MaiChartManager.Models;
using MaiChartManager.Platform;
using MaiChartManager.Utils;
using Microsoft.AspNetCore.Mvc;
using MusicXml = MaiChartManager.Models.MusicXml;

namespace MaiChartManager.Controllers.Music;

[ApiController]
[Route("MaiChartManagerServlet/[action]Api/{assetDir}/{id:int}")]
public class MusicController(StaticSettings settings, ILogger<MusicController> logger, IShellService shellService) : ControllerBase
{
    [HttpGet]
    public MusicXmlWithABJacket? GetMusicDetail(int id, string assetDir)
    {
        return settings.GetMusic(id, assetDir);
    }

    [HttpPost]
    public void EditMusicName(int id, [FromBody] string value, string assetDir)
    {
        var music = settings.GetMusic(id, assetDir);
        if (music != null)
        {
            music.Name = value;
        }
    }
    
    [HttpPost]
    public string EditMusicSortName(int id, [FromBody] string value, string assetDir)
    {
        var music = settings.GetMusic(id, assetDir);
        if (music != null)
        {
            music.SortName = value;
            return music.SortName; // 因为music.SortName的setter中会对内容做格式化、确保符合要求。所以把转化的结果返回前端供前端更新。
        }

        return "";
    }

    [HttpPost]
    public void EditMusicArtist(int id, [FromBody] string value, string assetDir)
    {
        var music = settings.GetMusic(id, assetDir);
        if (music != null)
        {
            music.Artist = value;
        }
    }

    [HttpPost]
    public void EditMusicUtageKanji(int id, [FromBody] string value, string assetDir)
    {
        var music = settings.GetMusic(id, assetDir);
        if (music != null)
        {
            music.UtageKanji = value;
        }
    }

    [HttpPost]
    // Utage 备注
    public void EditMusicComment(int id, [FromBody] string value, string assetDir)
    {
        var music = settings.GetMusic(id, assetDir);
        if (music != null)
        {
            music.Comment = value;
        }
    }

    [HttpPost]
    public void EditMusicBpm(int id, [FromBody] float value, string assetDir)
    {
        var music = settings.GetMusic(id, assetDir);
        if (music != null)
        {
            music.Bpm = value;
        }
    }

    [HttpPost]
    public void EditMusicVersion(int id, [FromBody] int value, string assetDir)
    {
        var music = settings.GetMusic(id, assetDir);
        if (music != null)
        {
            music.Version = value;
        }
    }

    [HttpPost]
    public void EditMusicGenre(int id, [FromBody] int value, string assetDir)
    {
        var music = settings.GetMusic(id, assetDir);
        if (music != null)
        {
            music.GenreId = value;
        }
    }

    [HttpPost]
    public void EditMusicAddVersion(int id, [FromBody] int value, string assetDir)
    {
        var music = settings.GetMusic(id, assetDir);
        if (music != null)
        {
            music.AddVersionId = value;
        }
    }

    [HttpPost]
    public void EditMusicLong(int id, [FromBody] bool value, string assetDir)
    {
        var music = settings.GetMusic(id, assetDir);
        if (music != null)
        {
            music.LongMusic = value;
        }
    }

    [HttpPost]
    public void SaveMusic(int id, string assetDir)
    {
        var music = settings.GetMusic(id, assetDir);
        music?.Save();
    }

    [HttpDelete]
    public void DeleteMusic(int id, string assetDir)
    {
        var music = settings.GetMusic(id, assetDir);
        if (music != null)
        {
            music.Delete();
            settings.GetMusicList().Remove(music);
        }
    }

    [HttpPost]
    public string AddMusic(int id, string assetDir)
    {
        if (settings.GetMusic(id, assetDir) is not null)
        {
            return Locale.MusicIdExists;
        }

        var music = MusicXmlWithABJacket.CreateNew(id, StaticSettings.GamePath, assetDir);
        settings.GetMusicList().Add(music);

        return "";
    }

    [HttpPut]
    public string SetMusicJacket(int id, IFormFile file, string assetDir)
    {
        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (!MusicXml.jacketExtensions.Contains(ext[1..]))
        {
            return Locale.UnsupportedImageFormat;
        }

        var music = settings.GetMusic(id, assetDir);
        if (music is null) return "Music not found!";
        music.DeleteJacket(); // 删除老的jacket

        var abiDir = Path.Combine(StaticSettings.GetAssetDirPath(assetDir), "AssetBundleImages", "jacket");
        Directory.CreateDirectory(abiDir);
        
        if (StaticSettings.Config.ConvertJacketToAssetBundle)
        { // 将图片转为AssetBundle
            using var buffer = new MemoryStream();
            file.CopyTo(buffer);
            var imageBytes = buffer.ToArray();

            var assetBundleDir = Path.GetDirectoryName(abiDir)!;
            var resultAbPath = AssetBundleCreator.CreateMusicJacketAssetBundles(
                imageBytes, assetBundleDir, music.NonDxId);
            StaticSettings.AssetBundleJacketMap[music.NonDxId] = resultAbPath;
        }
        else
        {
            var path = Path.Combine(abiDir, $"ui_jacket_{music.NonDxId:000000}{ext}");
            using var write = System.IO.File.Open(path, FileMode.Create);
            file.CopyTo(write);
            write.Close();
            music.JacketPath = path;
        }

        return "";
    }


    [HttpGet]
    public ActionResult GetJacket(int id, string assetDir)
    { // 直接根据ID从全局字典中读取音频视频封面资源，而不是具体的读特定assetDir下的资源，这是正确的预期行为，适配的是通过OPT修复A000中资源的“bug”的场景。
        // TODO 之后最好改成不需要assetDir的API签名。和之后的Music JacketPath大重构一起进行。
        var music = settings.GetMusic(id, assetDir);
        var data = ImageConvert.GetMusicJacketPngData(music);
        if (data is null)
        {
            return NotFound();
        }

        return File(data, "image/png");
    }

    [HttpPost]
    public void RequestOpenExplorer(int id, string assetDir)
    {
        var music = settings.GetMusic(id, assetDir);
        if (music != null)
        {
            shellService.RevealInFileManager(music.FilePath);
        }
    }

    [HttpPost]
    public void RequestOpenXml(int id, string assetDir)
    {
        var music = settings.GetMusic(id, assetDir);
        if (music != null)
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = music.FilePath,
                UseShellExecute = true
            });
        }
    }
}