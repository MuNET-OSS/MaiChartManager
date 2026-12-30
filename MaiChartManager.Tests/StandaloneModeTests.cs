using System.Text;
using MaiChartManager.Controllers.AssetDir;
using MaiChartManager.Controllers.Catagory;
using MaiChartManager.Models;
using MaiChartManager.Platform;
using MaiChartManager.Utils;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace MaiChartManager.Tests;

[Collection("Static settings")]
public class StandaloneModeTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly bool _origIsStandaloneMode;
    private readonly string _origStandaloneOptPath;
    private readonly string _origGamePath;
    private readonly Config _origConfig;

    public StandaloneModeTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"mcm-standalone-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempRoot);

        _origIsStandaloneMode = StaticSettings.IsStandaloneMode;
        _origStandaloneOptPath = StaticSettings.StandaloneOptPath;
        _origGamePath = StaticSettings.GamePath;
        _origConfig = StaticSettings.Config;
    }

    public void Dispose()
    {
        StaticSettings.IsStandaloneMode = _origIsStandaloneMode;
        StaticSettings.StandaloneOptPath = _origStandaloneOptPath;
        StaticSettings.GamePath = _origGamePath;
        StaticSettings.Config = _origConfig;
        StaticSettings.GenreList.Clear();
        StaticSettings.VersionList.Clear();
        StaticSettings.AssetBundleJacketMap.Clear();
        StaticSettings.PseudoAssetBundleJacketMap.Clear();
        StaticSettings.AcbAwb.Clear();
        StaticSettings.MovieDataMap.Clear();

        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }

    private static IFormFile CreateFormFile(string fileName, byte[] bytes)
    {
        var ms = new MemoryStream(bytes);
        return new FormFile(ms, 0, bytes.Length, "image", fileName);
    }

    [Fact]
    public void GetAssetDirPath_And_AssetsDirs_WorkInBothModes()
    {
        var gameDir = Path.Combine(_tempRoot, "Game");
        Directory.CreateDirectory(Path.Combine(gameDir, "Sinmai_Data", "StreamingAssets", "A000"));
        Directory.CreateDirectory(Path.Combine(gameDir, "Sinmai_Data", "StreamingAssets", "A001"));

        StaticSettings.IsStandaloneMode = false;
        StaticSettings.GamePath = gameDir;
        StaticSettings.StandaloneOptPath = "";

        Assert.Equal(Path.Combine(gameDir, "Sinmai_Data", "StreamingAssets", "A001"), StaticSettings.GetAssetDirPath("A001"));
        Assert.Contains("A000", StaticSettings.AssetsDirs);
        Assert.Contains("A001", StaticSettings.AssetsDirs);

        var optDir = Path.Combine(_tempRoot, "MyOpt");
        Directory.CreateDirectory(optDir);

        // 完整模式下即使全局 StaticSettings.GamePath 为空，显式传入 gamePath 仍能正确解析
        StaticSettings.GamePath = "";
        Assert.Equal(Path.Combine(gameDir, "Sinmai_Data", "StreamingAssets", "A001"), StaticSettings.GetAssetDirPath("A001", gameDir));

        StaticSettings.IsStandaloneMode = true;
        StaticSettings.StandaloneOptPath = optDir;
        StaticSettings.GamePath = "";

        Assert.Equal(optDir, StaticSettings.GetAssetDirPath(StaticSettings.StandaloneAssetDirName));
        Assert.Equal(optDir, StaticSettings.GetAssetDirPath("A000", gameDir));
        Assert.Equal([StaticSettings.StandaloneAssetDirName], StaticSettings.AssetsDirs.ToArray());
    }

    [Fact]
    public void BuiltInGenreAndVersion_AreReadOnlyInMemory()
    {
        var genre = GenreXml.CreateBuiltIn(101, "POPS&アニメ", "POPS&アニメ", 255, 100, 50, "UI_CMN_TabTitle_101");
        Assert.Equal("A000", genre.AssetDir);
        Assert.Equal("", genre.FilePath);
        Assert.True(genre.IsBuiltIn);
        Assert.Equal(101, genre.Id);
        Assert.Equal("POPS&アニメ", genre.GenreName);
        Assert.Equal(255, genre.ColorR);
        Assert.Throws<InvalidOperationException>(() => genre.Save());
        Assert.Throws<InvalidOperationException>(() => genre.Delete());

        var version = VersionXml.CreateBuiltIn(22, "PRiSM", "PRiSM", 25000, 10, 20, 30, "UI_CMN_TabTitle_MaimaiTitle_Ver22");
        Assert.Equal("A000", version.AssetDir);
        Assert.Equal("", version.FilePath);
        Assert.True(version.IsBuiltIn);
        Assert.Equal(25000, version.Version);
        Assert.Throws<InvalidOperationException>(() => version.Save());
        Assert.Throws<InvalidOperationException>(() => version.Delete());
    }

    [Fact]
    public void TitleImage_SaveAndLookup_StandaloneAndFullMode()
    {
        var optDir = Path.Combine(_tempRoot, "OptTitle");
        Directory.CreateDirectory(optDir);

        StaticSettings.IsStandaloneMode = true;
        StaticSettings.StandaloneOptPath = optDir;
        StaticSettings.GamePath = "";

        var genre = GenreXml.CreateNew(200, StaticSettings.StandaloneAssetDirName, "");
        StaticSettings.GenreList = [genre];

        var genreController = new GenreController(null!, NullLogger<StaticSettings>.Instance);
        // 先传 png，再传 jpg，验证旧 png 被清理且 MIME 正确为 image/jpeg
        genreController.SetGenreTitleImage(200, CreateFormFile("tab.png", Encoding.UTF8.GetBytes("png-data")));
        var titleDir = Path.Combine(optDir, "Common", "Sprites", "Tab", "Title");
        Assert.True(File.Exists(Path.Combine(titleDir, "UI_CMN_TabTitle_200.png")));

        genreController.SetGenreTitleImage(200, CreateFormFile("tab.jpg", Encoding.UTF8.GetBytes("jpg-data")));
        Assert.False(File.Exists(Path.Combine(titleDir, "UI_CMN_TabTitle_200.png")));
        Assert.True(File.Exists(Path.Combine(titleDir, "UI_CMN_TabTitle_200.jpg")));

        var localAssetsController = new LocalAssetsController(null!, NullLogger<StaticSettings>.Instance);
        var result = Assert.IsType<PhysicalFileResult>(localAssetsController.GetLocalAsset("UI_CMN_TabTitle_200"));
        Assert.Equal("image/jpeg", result.ContentType);

        // 兜底查找 <opt>/LocalAssets
        var fallbackDir = Path.Combine(optDir, "LocalAssets");
        Directory.CreateDirectory(fallbackDir);
        File.WriteAllText(Path.Combine(fallbackDir, "fallback_icon.png"), "png");
        var fallbackResult = Assert.IsType<PhysicalFileResult>(localAssetsController.GetLocalAsset("fallback_icon"));
        Assert.Equal("image/png", fallbackResult.ContentType);

        // Linux 大小写兼容：opt 里已有小写目录 common/sprites/tab/title 时直接复用而非新建兄弟目录
        var lowerOptDir = Path.Combine(_tempRoot, "OptLowerTitle");
        var existingLowerTitleDir = Path.Combine(lowerOptDir, "common", "sprites", "tab", "title");
        Directory.CreateDirectory(existingLowerTitleDir);
        StaticSettings.IsStandaloneMode = true;
        StaticSettings.StandaloneOptPath = lowerOptDir;
        StaticSettings.GamePath = "";
        var lowerGenre = GenreXml.CreateNew(201, StaticSettings.StandaloneAssetDirName, "");
        StaticSettings.GenreList = [lowerGenre];
        genreController.SetGenreTitleImage(201, CreateFormFile("tab.png", Encoding.UTF8.GetBytes("png-data")));
        Assert.True(File.Exists(Path.Combine(existingLowerTitleDir, "UI_CMN_TabTitle_201.png")));
        Assert.False(Directory.Exists(Path.Combine(lowerOptDir, "Common")));

        // 完整模式下未在 ImageAssetsDir 找到时，从高优先级 AssetDir 兜底查找
        var gameDir = Path.Combine(_tempRoot, "FullGame");
        var lowTitleDir = Path.Combine(gameDir, "Sinmai_Data", "StreamingAssets", "A001", "Common", "Sprites", "Tab", "Title");
        var highTitleDir = Path.Combine(gameDir, "Sinmai_Data", "StreamingAssets", "A002", "Common", "Sprites", "Tab", "Title");
        Directory.CreateDirectory(lowTitleDir);
        Directory.CreateDirectory(highTitleDir);
        File.WriteAllText(Path.Combine(lowTitleDir, "shared_tab.png"), "low");
        File.WriteAllText(Path.Combine(highTitleDir, "shared_tab.jpg"), "high");

        StaticSettings.IsStandaloneMode = false;
        StaticSettings.StandaloneOptPath = "";
        StaticSettings.GamePath = gameDir;

        var fullResult = Assert.IsType<PhysicalFileResult>(localAssetsController.GetLocalAsset("shared_tab"));
        Assert.Equal(Path.Combine(highTitleDir, "shared_tab.jpg"), fullResult.FileName);
        Assert.Equal("image/jpeg", fullResult.ContentType);
    }

    [Fact]
    public void StandaloneMode_OptNamedA000_CanCreateAndDeleteMusicAssets()
    {
        // 故意把用户的 opt 文件夹命名为 A000，验证不会误触发 A000 只读保护
        var optNamedA000 = Path.Combine(_tempRoot, "A000");
        Directory.CreateDirectory(optNamedA000);

        StaticSettings.IsStandaloneMode = true;
        StaticSettings.StandaloneOptPath = optNamedA000;
        StaticSettings.GamePath = "";

        var music = MusicXmlWithABJacket.CreateNew(1234, "", StaticSettings.StandaloneAssetDirName);
        Assert.True(File.Exists(music.FilePath));
        Assert.StartsWith(optNamedA000, music.FilePath);

        var jacketDir = Path.Combine(optNamedA000, "AssetBundleImages", "jacket");
        var soundDir = Path.Combine(optNamedA000, "SoundData");
        Directory.CreateDirectory(jacketDir);
        Directory.CreateDirectory(soundDir);

        var pseudoJacket = Path.Combine(jacketDir, "ui_jacket_001234.png");
        var acbPath = Path.Combine(soundDir, "music001234.acb");
        var awbPath = Path.Combine(soundDir, "music001234.awb");
        File.WriteAllText(pseudoJacket, "img");
        File.WriteAllText(acbPath, "acb");
        File.WriteAllText(awbPath, "awb");

        StaticSettings.PseudoAssetBundleJacketMap[1234] = pseudoJacket;
        StaticSettings.AcbAwb["music001234.acb"] = acbPath;
        StaticSettings.AcbAwb["music001234.awb"] = awbPath;

        music.Delete();

        Assert.False(File.Exists(pseudoJacket));
        Assert.False(File.Exists(acbPath));
        Assert.False(File.Exists(awbPath));
        Assert.False(Directory.Exists(Path.GetDirectoryName(music.FilePath)!));
    }

    [Fact]
    public void GetAssetsDirs_ReturnsSingleOptEntry_InStandaloneMode()
    {
        var optDir = Path.Combine(_tempRoot, "SingleOpt");
        Directory.CreateDirectory(optDir);
        File.WriteAllText(Path.Combine(optDir, "readme.txt"), "hello");

        StaticSettings.IsStandaloneMode = true;
        StaticSettings.StandaloneOptPath = optDir;
        StaticSettings.GamePath = "";

        var controller = new AssetDirController(null!, NullLogger<AssetDirController>.Instance, new NoopDialogService());
        var dirs = controller.GetAssetsDirs().ToList();

        Assert.Single(dirs);
        Assert.Equal(StaticSettings.StandaloneAssetDirName, dirs[0].DirName);
        Assert.Contains("readme.txt", dirs[0].SubFiles);
    }

    [Fact]
    public void StandaloneMode_LoadsBuiltInCatalog_ProtectsBuiltIns_AndOverlaysCustomEntries()
    {
        var optDir = Path.Combine(_tempRoot, "CatalogOpt");
        Directory.CreateDirectory(optDir);

        StaticSettings.IsStandaloneMode = true;
        StaticSettings.StandaloneOptPath = optDir;
        StaticSettings.GamePath = "";

        // 预先在 opt 目录里放一个自定义分类和一个自定义版本
        var customGenre = GenreXml.CreateNew(300, StaticSettings.StandaloneAssetDirName, "");
        customGenre.GenreName = "CustomGenre";
        customGenre.Save();

        var customVersion = VersionXml.CreateNew(99, StaticSettings.StandaloneAssetDirName, "");
        customVersion.GenreName = "CustomVersion";
        customVersion.Save();

        var settings = new StaticSettings(NullLogger<StaticSettings>.Instance, null!);
        Assert.Equal(BuiltInCatalog.DefaultStandaloneGameVersion, settings.gameVersion);
        Assert.Equal(70, settings.gameVersion);
        Assert.Equal(7 + 1, StaticSettings.GenreList.Count);
        Assert.Equal(28 + 1, StaticSettings.VersionList.Count);

        var builtInGenre = StaticSettings.GenreList.Single(g => g.Id == 101);
        Assert.Equal("A000", builtInGenre.AssetDir);
        Assert.Equal("POPS＆アニメ", builtInGenre.GenreName);
        Assert.True(builtInGenre.IsBuiltIn);

        var builtInVersion = StaticSettings.VersionList.Single(v => v.Id == 27);
        Assert.Equal("A000", builtInVersion.AssetDir);
        Assert.Equal("MAGiCAL", builtInVersion.GenreName);
        Assert.True(builtInVersion.IsBuiltIn);

        // 内置项不可通过控制器编辑、改标题图或删除，且抛异常后内存字段未被污染
        var genreController = new GenreController(settings, NullLogger<StaticSettings>.Instance);
        Assert.Throws<InvalidOperationException>(() =>
            genreController.EditGenre(101, new GenreController.GenreEditRequest("Hacked", "Hacked", 0, 0, 0)));
        Assert.Equal("POPS＆アニメ", builtInGenre.GenreName);
        Assert.Throws<InvalidOperationException>(() =>
            genreController.SetGenreTitleImage(101, CreateFormFile("tab.png", Encoding.UTF8.GetBytes("png"))));
        Assert.Throws<InvalidOperationException>(() => genreController.DeleteGenre(101));
        Assert.Contains(StaticSettings.GenreList, g => g.Id == 101);

        var versionController = new AddVersionController(settings, NullLogger<StaticSettings>.Instance);
        Assert.Throws<InvalidOperationException>(() =>
            versionController.EditVersion(27, new GenreController.GenreEditRequest("Hacked", "Hacked", 0, 0, 0)));
        Assert.Equal("MAGiCAL", builtInVersion.GenreName);
        Assert.Throws<InvalidOperationException>(() =>
            versionController.SetVersionTitleImage(27, CreateFormFile("tab.png", Encoding.UTF8.GetBytes("png"))));
        Assert.Throws<InvalidOperationException>(() => versionController.DeleteVersion(27));
        Assert.Contains(StaticSettings.VersionList, v => v.Id == 27);

        // 拒绝写入 A000，允许在 OPT 下覆盖内置同 ID
        Assert.Equal(Locale.GenreAssetDirInvalid, genreController.AddGenre(new GenreController.GenreAddRequest(301, "A000")));
        Assert.Equal("", genreController.AddGenre(new GenreController.GenreAddRequest(101, StaticSettings.StandaloneAssetDirName)));
        var overridden = StaticSettings.GenreList.Single(g => g.Id == 101);
        Assert.Equal(StaticSettings.StandaloneAssetDirName, overridden.AssetDir);
        Assert.False(overridden.IsBuiltIn);
    }

    [Fact]
    public void StandaloneMode_CreatesMusicJacketAssetBundles_WithoutGamePath()
    {
        var optDir = Path.Combine(_tempRoot, "JacketOpt");
        var abRootDir = Path.Combine(optDir, "AssetBundleImages");
        Directory.CreateDirectory(abRootDir);

        StaticSettings.IsStandaloneMode = true;
        StaticSettings.StandaloneOptPath = optDir;
        StaticSettings.GamePath = "";

        // 生成一张 32x32 测试 PNG，验证无 GamePath 时能通过内置 template_jacket.ab 正常打包与解回
        using var img = new Image<Rgba32>(32, 32, new Rgba32(12, 34, 56, 255));
        using var ms = new MemoryStream();
        img.SaveAsPng(ms);
        var pngBytes = ms.ToArray();

        var mainAbPath = AssetBundleCreator.CreateMusicJacketAssetBundles(pngBytes, abRootDir, 1234);
        var smallAbPath = Path.Combine(abRootDir, "jacket_s", "ui_jacket_001234_s.ab");

        Assert.True(File.Exists(mainAbPath));
        Assert.True(File.Exists(smallAbPath));

        var decodedMain = ImageConvert.GetTextureAsPngData(mainAbPath);
        Assert.NotNull(decodedMain);
        using var decodedMainImg = Image.Load<Rgba32>(decodedMain);
        Assert.Equal(32, decodedMainImg.Width);
        Assert.Equal(32, decodedMainImg.Height);

        var decodedSmall = ImageConvert.GetTextureAsPngData(smallAbPath);
        Assert.NotNull(decodedSmall);
        using var decodedSmallImg = Image.Load<Rgba32>(decodedSmall);
        Assert.Equal(200, decodedSmallImg.Width);
        Assert.Equal(200, decodedSmallImg.Height);
    }

    private sealed class NoopDialogService : IDesktopDialogService
    {
        public string? PickFolder(string? title = null) => null;
        public string? PickFile(string? title = null, string? filter = null) => null;
        public bool Confirm(string message, string title, bool defaultResult = false) => defaultResult;
        public void ShowError(string message, string title) { }
    }
}
