using System.Text.Json.Serialization;
using System.Xml;

namespace MaiChartManager.Models;

public class GenreXml
{
    private readonly XmlDocument xmlDoc;
    private readonly bool _isBuiltIn;
    [JsonIgnore] public string GamePath { get; }
    [JsonIgnore] public bool IsBuiltIn => _isBuiltIn;
    public string AssetDir { get; }

    // name.str 在游戏里不会被用到
    public int Id { get; }
    public string FilePath => _isBuiltIn
        ? ""
        : MaiChartManager.Utils.PathUtils.ResolveIgnoreCase(StaticSettings.GetAssetDirPath(AssetDir, GamePath), "musicGenre", $"musicgenre{Id:000000}", "MusicGenre.xml");

    public GenreXml(int id, string assetDir, string gamePath)
    {
        Id = id;
        GamePath = gamePath;
        AssetDir = assetDir;
        xmlDoc = new XmlDocument();
        xmlDoc.Load(FilePath);
    }

    private GenreXml(int id, string genreName, string genreNameTwoLine, int colorR, int colorG, int colorB, string fileName)
    {
        _isBuiltIn = true;
        Id = id;
        GamePath = "";
        AssetDir = "A000";
        xmlDoc = new XmlDocument();

        // 在内存中构建 XML 结构，避免独立模式下依赖磁盘上的 A000 目录
        var root = xmlDoc.CreateElement("MusicGenreData");
        xmlDoc.AppendChild(root);

        void AppendText(XmlNode parent, string name, string value)
        {
            var el = xmlDoc.CreateElement(name);
            el.InnerText = value;
            parent.AppendChild(el);
        }

        AppendText(root, "genreName", genreName);
        AppendText(root, "genreNameTwoLine", genreNameTwoLine);
        AppendText(root, "FileName", fileName);
        var color = xmlDoc.CreateElement("Color");
        AppendText(color, "R", colorR.ToString());
        AppendText(color, "G", colorG.ToString());
        AppendText(color, "B", colorB.ToString());
        root.AppendChild(color);
    }

    /// <summary>
    /// 构造内存中的只读内置流派项（AssetDir 固定为 A000，不读写磁盘），供独立转谱模式使用。
    /// </summary>
    internal static GenreXml CreateBuiltIn(int id, string genreName, string genreNameTwoLine, int colorR, int colorG, int colorB, string fileName)
        => new(id, genreName, genreNameTwoLine, colorR, colorG, colorB, fileName);

    public static GenreXml CreateNew(int id, string assetDir, string gamePath)
    {
        var dir = MaiChartManager.Utils.PathUtils.ResolveIgnoreCase(StaticSettings.GetAssetDirPath(assetDir, gamePath), "musicGenre", $"musicgenre{id:000000}");
        Directory.CreateDirectory(dir);
        var text = $"""
                    <?xml version="1.0" encoding="utf-8"?>
                    <MusicGenreData xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns:xsd="http://www.w3.org/2001/XMLSchema">
                      <dataName>musicgenre{id:000000}</dataName>
                      <name>
                        <id>{id}</id>
                        <str></str>
                      </name>
                      <genreName></genreName>
                      <genreNameTwoLine></genreNameTwoLine>
                      <Color>
                        <R>110</R>
                    <G>217</G>
                    <B>67</B>
                      </Color>
                      <FileName>UI_CMN_TabTitle_{id}</FileName>
                      <priority>0</priority>
                      <disable>false</disable>
                    </MusicGenreData>
                    """;

        File.WriteAllText(Path.Combine(dir, "MusicGenre.xml"), text);
        return new GenreXml(id, assetDir, gamePath);
    }

    // 游戏识别分类的时候是对比 genreName 而不是 id，所以 genreName 不能重复
    public string GenreName
    {
        get => xmlDoc.SelectSingleNode("/MusicGenreData/genreName")?.InnerText;
        set => xmlDoc.SelectSingleNode("/MusicGenreData/genreName").InnerText = value;
    }

    public string GenreNameTwoLine
    {
        get => xmlDoc.SelectSingleNode("/MusicGenreData/genreNameTwoLine")?.InnerText;
        set => xmlDoc.SelectSingleNode("/MusicGenreData/genreNameTwoLine").InnerText = value;
    }

    public string FileName
    {
        get => xmlDoc.SelectSingleNode("/MusicGenreData/FileName")?.InnerText;
        set => xmlDoc.SelectSingleNode("/MusicGenreData/FileName").InnerText = value;
    }

    public int ColorR
    {
        get => int.Parse(xmlDoc.SelectSingleNode("/MusicGenreData/Color/R")?.InnerText);
        set => xmlDoc.SelectSingleNode("/MusicGenreData/Color/R").InnerText = value.ToString();
    }

    public int ColorG
    {
        get => int.Parse(xmlDoc.SelectSingleNode("/MusicGenreData/Color/G")?.InnerText);
        set => xmlDoc.SelectSingleNode("/MusicGenreData/Color/G").InnerText = value.ToString();
    }

    public int ColorB
    {
        get => int.Parse(xmlDoc.SelectSingleNode("/MusicGenreData/Color/B")?.InnerText);
        set => xmlDoc.SelectSingleNode("/MusicGenreData/Color/B").InnerText = value.ToString();
    }

    public void Save()
    {
        if (_isBuiltIn) throw new InvalidOperationException("Cannot save built-in genre.");
        xmlDoc.Save(FilePath);
    }

    public void Delete()
    {
        if (_isBuiltIn) throw new InvalidOperationException("Cannot delete built-in genre.");
        // 跨平台删除（Windows 进回收站，Linux 直接删除）
        MaiChartManager.Platform.PlatformFile.DeleteDirectory(MaiChartManager.Utils.PathUtils.ResolveIgnoreCase(StaticSettings.GetAssetDirPath(AssetDir, GamePath), "musicGenre", $"musicgenre{Id:000000}"));
    }
}
