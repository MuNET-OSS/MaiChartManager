using MaiChartManager.Models;
using MaiChartManager.Utils;
using Microsoft.AspNetCore.Mvc;

namespace MaiChartManager.Controllers.Catagory;

[ApiController]
[Route("MaiChartManagerServlet/[action]Api")]
public class GenreController(StaticSettings settings, ILogger<StaticSettings> logger) : ControllerBase
{
    [HttpGet]
    public IEnumerable<GenreXml> GetAllGenres()
    {
        return StaticSettings.GenreList;
    }

    public record GenreEditRequest(string Name, string NameTwoLine, int r, int g, int b);

    [HttpPost]
    [Route("{id:int}")]
    public void EditGenre(int id, GenreEditRequest request)
    {
        var genre = StaticSettings.GenreList.FirstOrDefault(x => x.Id == id);
        if (genre == null)
        {
            throw new Exception("Genre not found");
        }
        if (genre.IsBuiltIn)
        {
            throw new InvalidOperationException("Cannot edit built-in genre.");
        }

        genre.GenreName = request.Name;
        genre.GenreNameTwoLine = request.NameTwoLine;
        genre.ColorR = request.r;
        genre.ColorG = request.g;
        genre.ColorB = request.b;
        genre.Save();
    }

    public record GenreAddRequest(int id, string assetDir);

    [HttpPost]
    public string AddGenre(GenreAddRequest req)
    {
        if (IsUnwritableAssetDir(req.assetDir))
        {
            return Locale.GenreAssetDirInvalid;
        }

        if (StaticSettings.GenreList.Any(x => x.Id == req.id))
        {
            var existed = StaticSettings.GenreList.First(x => x.Id == req.id);
            if (existed.AssetDir == req.assetDir)
            {
                return Locale.GenreIdExists;
            }

            if (string.Compare(existed.AssetDir, req.assetDir, StringComparison.Ordinal) > 0)
            {
                return Locale.GenreIdExistsHigherPriority;
            }

            StaticSettings.GenreList.Remove(existed);
        }

        var genre = GenreXml.CreateNew(req.id, req.assetDir, StaticSettings.GamePath);
        StaticSettings.GenreList.Add(genre);
        return "";
    }

    // A000 是游戏内置资源目录，如果写入进去，产生的流派既不会被游戏正常加载，也无法在界面里删除
    internal static bool IsUnwritableAssetDir(string? assetDir)
    {
        return string.IsNullOrWhiteSpace(assetDir) || string.Equals(assetDir, "A000", StringComparison.OrdinalIgnoreCase);
    }

    [HttpPut]
    public void SetGenreTitleImage([FromForm] int id, IFormFile image)
    {
        var genre = StaticSettings.GenreList.FirstOrDefault(x => x.Id == id);
        if (genre == null)
        {
            throw new Exception("Genre not found");
        }
        if (genre.IsBuiltIn)
        {
            throw new InvalidOperationException("Cannot set title image for built-in genre.");
        }

        genre.FileName = $"UI_CMN_TabTitle_{id}";
        genre.Save();
        SaveTitleImage(genre.FileName, image);
    }

    internal static void SaveTitleImage(string fileName, IFormFile image)
    {
        var ext = Path.GetExtension(image.FileName);
        if (StaticSettings.IsStandaloneMode)
        {
            // 独立转谱模式写入 opt 标准资源路径，打包后可直接放入游戏生效；
            // 用 ResolveIgnoreCase 复用 Linux 下已存在的不同大小写目录，避免建出兄弟目录
            var targetDir = PathUtils.ResolveIgnoreCase(StaticSettings.StandaloneOptPath, "Common", "Sprites", "Tab", "Title");
            Directory.CreateDirectory(targetDir);
            // 清理同名不同扩展名的旧图，避免同一标题图同时存在 png 和 jpg 导致冲突
            foreach (var existing in Directory.EnumerateFiles(targetDir))
            {
                if (string.Equals(Path.GetFileNameWithoutExtension(existing), fileName, StringComparison.OrdinalIgnoreCase))
                {
                    System.IO.File.Delete(existing);
                }
            }

            var standalonePath = Path.Combine(targetDir, fileName + ext.ToLowerInvariant());
            using var standaloneStream = new FileStream(standalonePath, FileMode.Create);
            image.CopyTo(standaloneStream);
            return;
        }

        var path = Path.Combine(StaticSettings.ImageAssetsDir, fileName + ext);
        using var stream = new FileStream(path, FileMode.Create);
        image.CopyTo(stream);
    }

    [HttpDelete]
    [Route("{id:int}")]
    public void DeleteGenre(int id)
    {
        var genre = StaticSettings.GenreList.FirstOrDefault(x => x.Id == id);
        if (genre == null)
        {
            throw new Exception("Genre not found");
        }
        if (genre.IsBuiltIn)
        {
            throw new InvalidOperationException("Cannot delete built-in genre.");
        }

        genre.Delete();
        StaticSettings.GenreList.Remove(genre);
    }
}