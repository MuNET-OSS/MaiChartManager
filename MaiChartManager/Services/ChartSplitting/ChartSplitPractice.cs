using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace MaiChartManager.Services.ChartSplitting;

// Every generated pack is self contained. A marker is a format discriminator, not permission
// to overwrite other packs: read existing copies and require identical semantics and pixels.
internal sealed class ChartSplitPractice
{
    internal const string Label = "练习分区", Texture = "UI_CMN_TabTitle_MCMPractice", Marker = "mcm-practice-v1.txt";
    private const string MarkerValue = "MaiChartManager chart split / practice category v1";
    private readonly HashSet<int> genreIds = [], versionIds = [], versionCodes = [], foreignGenres = [], foreignVersions = [];
    private int? ownGenre, ownVersion;
    private static int Code(int id) => checked(id * 1000 + 1);
    private static readonly Lazy<byte[]> Art = new(() =>
    {
        using var s = typeof(ChartSplitPractice).Assembly.GetManifestResourceStream("MaiChartManager.PracticeTab.png") ?? throw new InvalidOperationException("Practice 横幅未嵌入。");
        using var m = new MemoryStream(); s.CopyTo(m); return m.ToArray();
    });
    private static XElement Definition(bool genre, int id)
    {
        var cat = genre ? "MusicGenre" : "MusicVersion"; string number = id.ToString("D6", CultureInfo.InvariantCulture);
        return new XElement(cat + "Data", new XElement("dataName", (genre ? "musicgenre" : "MusicVersion") + number), new XElement("name", new XElement("id", id), new XElement("str", Label)), new XElement("genreName", Label), new XElement("genreNameTwoLine", Label),
            genre ? null : new XElement("version", Code(id)), new XElement("Color", new XElement("R", 99), new XElement("G", 190), new XElement("B", 168)), new XElement("FileName", Texture), new XElement("priority", 0), new XElement("disable", "false"));
    }
    internal static void AddDefinitions(ZipArchive archive, string opt, int genreId, int versionId)
    {
        void Bytes(string path, byte[] bytes) { using var stream = archive.CreateEntry(opt + "/" + path, CompressionLevel.Optimal).Open(); stream.Write(bytes); }
        foreach (var genre in new[] { true, false }) { int id = genre ? genreId : versionId; string path = genre ? $"musicGenre/musicgenre{id:D6}/MusicGenre.xml" : $"musicVersion/musicversion{id:D6}/MusicVersion.xml"; Bytes(path, Encoding.UTF8.GetBytes(Definition(genre, id).ToString())); }
        Bytes($"Common/Sprites/Tab/Title/{Texture}.png", Art.Value); Bytes(Marker, Encoding.UTF8.GetBytes(MarkerValue));
    }
    internal void ReserveMusic(XElement song) { if (int.TryParse(song.Element("genreName")?.Element("id")?.Value, out var g)) genreIds.Add(g); if (int.TryParse(song.Element("AddVersion")?.Element("id")?.Value, out var v)) versionIds.Add(v); if (int.TryParse(song.Element("version")?.Value, out var code)) versionCodes.Add(code); }
    internal void Scan(string opt, CancellationToken token)
    {
        var marker = Path.Combine(opt, Marker); ChartSplitCatalog.NoLinks(marker); bool ours = File.Exists(marker) && new FileInfo(marker).Length < 200 && File.ReadAllText(marker) == MarkerValue;
        bool foundG = false, foundV = false, foundArt = false;
        foreach (var parent in Directory.EnumerateDirectories(opt))
        {
            bool genre = Path.GetFileName(parent).Equals("musicGenre", StringComparison.OrdinalIgnoreCase);
            if (!genre && !Path.GetFileName(parent).Equals("musicVersion", StringComparison.OrdinalIgnoreCase)) continue;
            ChartSplitCatalog.NoLinks(parent);
            foreach (var dir in Directory.EnumerateDirectories(parent))
            {
                token.ThrowIfCancellationRequested(); ChartSplitCatalog.NoLinks(dir); var basename = Path.GetFileName(dir); var prefix = genre ? "musicgenre" : "musicversion";
                var ids = genre ? genreIds : versionIds; if (basename.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && int.TryParse(basename[prefix.Length..], out var dirId)) ids.Add(dirId);
                foreach (var f in Directory.EnumerateFiles(dir).Where(f => Path.GetFileName(f).Equals(prefix + ".xml", StringComparison.OrdinalIgnoreCase)))
                {
                    ChartSplitCatalog.NoLinks(f);
                    using var reader = XmlReader.Create(f, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreWhitespace = true, MaxCharactersInDocument = 1024 * 1024 });
                    XElement x; try { x = XElement.Load(reader); } catch (XmlException e) { throw new InvalidDataException("分类定义 XML 不能安全解析。", e); }
                    if (!int.TryParse(x.Element("name")?.Element("id")?.Value, out int id)) throw new InvalidDataException("分类定义缺少 ID。"); ids.Add(id);
                    if (!genre && int.TryParse(x.Element("version")?.Value, out int vc)) versionCodes.Add(vc);
                    bool usesKey = string.Equals(x.Element("FileName")?.Value, Texture, StringComparison.OrdinalIgnoreCase) || new[] { x.Element("genreName")?.Value, x.Element("name")?.Element("str")?.Value, x.Element("genreNameTwoLine")?.Value }.Any(n => n?.Normalize(NormalizationForm.FormKC).Trim() == Label);
                    if (usesKey)
                    {
                        if (!ours || !XNode.DeepEquals(x, Definition(genre, id))) throw new SplitConflict("已有非本工具或已修改的同名练习分区或横幅引用，不会覆盖。");
                        ref int? own = ref (genre ? ref ownGenre : ref ownVersion); if (own != null && own != id) throw new SplitConflict("多个练习分区定义 ID 不一致。"); own = id; if (genre) foundG = true; else foundV = true;
                    }
                    else { (genre ? foreignGenres : foreignVersions).Add(id); }
                }
            }
        }
        string? artDir = opt; foreach (var name in new[] { "Common", "Sprites", "Tab", "Title" }) { artDir = artDir == null ? null : StaticSettings.ResolveSubDir(artDir, name); if (artDir != null) ChartSplitCatalog.NoLinks(artDir); }
        if (artDir != null) foreach (var f in Directory.EnumerateFiles(artDir).Where(f => Path.GetFileNameWithoutExtension(f).Equals(Texture, StringComparison.OrdinalIgnoreCase)))
        {
            ChartSplitCatalog.NoLinks(f); if (!ours || Path.GetExtension(f).ToLowerInvariant() != ".png" || new FileInfo(f).Length != Art.Value.Length || !File.ReadAllBytes(f).AsSpan().SequenceEqual(Art.Value)) throw new SplitConflict("Practice 横幅名称已被其他包或不同内容占用。"); foundArt = true;
        }
        if (ours && !(foundG && foundV && foundArt)) throw new SplitConflict("已有练习分包的分类/横幅不完整，请先检查该包。");
    }
    internal (int Genre, int Version) Resolve()
    {
        if (ownGenre is int g && foreignGenres.Contains(g) || ownVersion is int v && foreignVersions.Contains(v)) throw new SplitConflict("练习分区 ID 被其他普通分类占用。");
        int Free(HashSet<int> used, bool version) { for (var i = 900; i <= 9999; i++) if (!used.Contains(i) && (!version || !versionCodes.Contains(Code(i)))) return i; throw new SplitConflict("无空闲练习分类编号。"); }
        return (ownGenre ?? Free(genreIds, false), ownVersion ?? Free(versionIds, true));
    }
    internal static int VersionCode(int id) => Code(id);
}
