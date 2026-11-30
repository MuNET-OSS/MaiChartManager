using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace MaiChartManager.Services.ChartSplitting;

public sealed record SplitChoice(int Id, string Name);
public sealed record ChartSplitPlan(string OptName, string BaseTitle, string[] SegmentTitles, int GenreId, int VersionId,
    int[] Ids, string Destination, bool CanInstall, string LoaderNotice, SplitChoice[] Genres, SplitChoice[] Versions)
{
    public string TargetRoot => "Sinmai_Data/StreamingAssets";
}
internal sealed class SplitConflict(string message) : Exception(message);

// Do not use the in-memory music list alone: segatools' [vfs] option is independent of
// the StreamingAssets directories scanned by MaiChartManager. Snapshot both, read-only.
internal sealed partial class ChartSplitCatalog
{
    internal readonly HashSet<int> AudioSlots = [];
    internal readonly HashSet<string> Opts = new(StringComparer.OrdinalIgnoreCase);
    internal readonly HashSet<string> Names = new(StringComparer.OrdinalIgnoreCase);
    internal readonly ChartSplitPractice Practice = new();
    internal required string OptionRoot;
    internal required bool CanInstall;
    internal required string Notice;
    internal const string LoaderNotice = "安装到 Sinmai_Data/StreamingAssets 中一个新的独立 Opt 目录，不覆盖 A000 或已有包。重启游戏后验证；Practice 横幅需支持 Opt PNG 的 AquaMai/LoadLocalImages。";
    [GeneratedRegex(@"\A[A-Za-z][0-9]{3}\z")] private static partial Regex PackagePattern();
    [GeneratedRegex(@"\AA[0-9]{3}\z")] private static partial Regex InstallPattern();
    [GeneratedRegex(@"\A(?:music|ui_jacket_)?([0-9]{4,8})(?:_.*)?\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)] private static partial Regex IdPattern();
    internal void AddId(int id) => AudioSlots.Add((int)(Math.Abs((long)id) % 10000));
    private void NameId(string name) { var m = IdPattern().Match(name); if (m.Success) AddId(int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)); }
    private static string Key(string title) => title.Normalize(NormalizationForm.FormKC).Trim();
    internal static void NoLinks(string path)
    {
        for (var p = new DirectoryInfo(Path.GetFullPath(path)); p != null; p = p.Parent)
            if (p.LinkTarget != null || (Directory.Exists(p.FullName) || File.Exists(p.FullName)) && (File.GetAttributes(p.FullName) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException($"无法安全核对符号链接或目录联接：{p.Name}");
    }
    // During a top-down read-only scan the parent was checked already. Do not stat the
    // entire volume ancestry again for each of thousands of Music.xml files.
    internal static void CheckEntry(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException($"无法安全核对符号链接或目录联接：{Path.GetFileName(path)}");
    }
    internal void ScanLoose(string dir)
    {
        if (!Directory.Exists(dir)) return; NoLinks(dir);
        foreach (var f in Directory.EnumerateFiles(dir))
        {
            var name = Path.GetFileNameWithoutExtension(f); NameId(name);
            if (name.Equals(ChartSplitPractice.Texture, StringComparison.OrdinalIgnoreCase)) throw new SplitConflict("本地图片目录存在覆盖 Practice 横幅的同名资源。");
        }
    }
    internal static ChartSplitCatalog Scan(string game, CancellationToken token)
    {
        if (!Path.IsPathFullyQualified(game)) throw new InvalidDataException("请先配置游戏目录。");
        game = Path.GetFullPath(game); var streaming = Path.Combine(game, "Sinmai_Data", "StreamingAssets"); var option = Path.Combine(game, "option");
        NoLinks(streaming); NoLinks(option); if (!Directory.Exists(streaming)) throw new InvalidDataException("未找到游戏 StreamingAssets。");
        var baseData = Path.Combine(streaming, "A000", "DataConfig.xml");
        NoLinks(baseData); bool supported = File.Exists(baseData);
        var c = new ChartSplitCatalog { OptionRoot = streaming, CanInstall = supported, Notice = supported ? LoaderNotice : "未确认 StreamingAssets/A000/DataConfig.xml；不直接安装，请先检查游戏目录。" };
        foreach (var root in new[] { streaming, option })
        {
            if (!Directory.Exists(root)) continue;
            foreach (var p in Directory.EnumerateFileSystemEntries(root))
            {
                token.ThrowIfCancellationRequested(); var name = Path.GetFileName(p); if (!PackagePattern().IsMatch(name)) continue;
                c.Opts.Add(name); NoLinks(p); if (Directory.Exists(p)) { c.ScanPackage(p, token); c.Practice.Scan(p, token); }
            }
        }
        // LocalAssets may contain an orphan loose jacket, unused by the current in-memory music list.
        c.ScanLoose(Path.Combine(game, "LocalAssets"));
        return c;
    }
    private void ScanPackage(string p, CancellationToken token)
    {
        foreach (var parent in Directory.EnumerateDirectories(p))
        {
            token.ThrowIfCancellationRequested(); var key = Path.GetFileName(parent).ToLowerInvariant();
            if (key is not ("music" or "sounddata" or "moviedata" or "assetbundleimages")) continue;
            NoLinks(parent);
            if (key == "music")
            {
                foreach (var d in Directory.EnumerateDirectories(parent))
                {
                    token.ThrowIfCancellationRequested(); CheckEntry(d); NameId(Path.GetFileName(d));
                    foreach (var file in Directory.EnumerateFiles(d))
                    {
                        var name = Path.GetFileName(file);
                        if (name.EndsWith(".ma2", StringComparison.OrdinalIgnoreCase)) NameId(Path.GetFileNameWithoutExtension(file));
                        if (!name.Equals("Music.xml", StringComparison.OrdinalIgnoreCase)) continue;
                        CheckEntry(file);
                        try
                        {
                            using var r = XmlReader.Create(file, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 2 * 1024 * 1024 });
                            var x = XDocument.Load(r).Root; if (x?.Name != "MusicData") throw new InvalidDataException("缺少 MusicData");
                            foreach (var tag in new[] { "name", "cueName", "movieName" }) if (x.Element(tag) is { } el) { if (!int.TryParse(el.Element("id")?.Value, out var id)) throw new InvalidDataException($"{tag}/id 无效"); AddId(id); }
                            var title = x.Element("name")?.Element("str")?.Value; if (title == null) throw new InvalidDataException("缺少 name/str"); Names.Add(Key(title));
                            if (x.Element("dataName") is { } dn) NameId(dn.Value); Practice.ReserveMusic(x);
                        }
                        catch (Exception ex) when (ex is XmlException or InvalidDataException) { throw new InvalidDataException($"无法核对 {Path.GetFileName(p)}/{Path.GetFileName(d)}/Music.xml：{ex.Message}", ex); }
                    }
                }
            }
            else
            {
                IEnumerable<string> dirs = key == "assetbundleimages" ? Directory.EnumerateDirectories(parent).Where(d => Path.GetFileName(d).ToLowerInvariant() is "jacket" or "jacket_s") : [parent];
                foreach (var d in dirs) { NoLinks(d); foreach (var file in Directory.EnumerateFiles(d)) NameId(Path.GetFileNameWithoutExtension(file)); }
            }
        }
    }
    internal static string Text(string? v)
    {
        if (v == null || v.Any(char.IsControl) || string.IsNullOrWhiteSpace(v) || v.Trim().Length > 128) throw new InvalidDataException("曲名须为 1–128 个字符，不能包含控制字符。");
        try { return XmlConvert.VerifyXmlChars(v.Trim()); } catch (XmlException ex) { throw new InvalidDataException("曲名含无效 XML 字符。", ex); }
    }
    internal ChartSplitPlan Plan(int sourceId, string sourceTitle, int genre, int version, SplitChoice[] genres, SplitChoice[] versions, int parts, ChartSplitRequest? request)
    {
        if (parts is < 1 or > 32) throw new InvalidDataException("分段数应为 1–32。");
        var opt = request?.OptName ?? Enumerable.Range(1, 999).Reverse().Select(n => $"A{n:D3}").FirstOrDefault(n => !Opts.Contains(n)) ?? throw new SplitConflict("无空闲 Opt 名称。");
        if (!InstallPattern().IsMatch(opt) || opt == "A000") throw new InvalidDataException("Opt 名称必须为 A001–A999。");
        if (Opts.Contains(opt)) throw new SplitConflict($"Opt {opt} 已占用，不会覆盖。");
        var defaultBase = sourceTitle.Length <= 115 ? sourceTitle : string.Concat(sourceTitle.EnumerateRunes().Take(54).Select(r => r.ToString())); // leave room for numbering and collision suffixes, including surrogate pairs
        var baseTitle = Text(request?.BaseTitle ?? (string.IsNullOrWhiteSpace(defaultBase) ? $"练习曲 {sourceId}" : defaultBase)); string[] titles;
        if (request?.SegmentTitles is { } names)
        {
            if (names.Length != parts) throw new InvalidDataException("分段曲名数量不匹配。"); titles = names.Select(Text).ToArray();
        }
        else
        {
            titles = Enumerable.Range(1, parts).Select(i => Text($"{baseTitle} [{i:D2}]")).ToArray();
            // Recommend a fresh batch when the same source already has installed practice songs.
            if (request?.BaseTitle == null && titles.Any(t => Names.Contains(Key(t))))
            {
                for (int n = 2; ; n++) { var b = $"{baseTitle} ({n})"; titles = Enumerable.Range(1, parts).Select(i => Text($"{b} [{i:D2}]")).ToArray(); if (titles.All(t => !Names.Contains(Key(t)))) { baseTitle = b; break; } }
            }
        }
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase); foreach (var title in titles) if (!seen.Add(Key(title)) || Names.Contains(Key(title))) throw new SplitConflict($"展示曲名已占用或重复：{title}");
        AddId(sourceId); var ids = request?.Ids ?? ChartSplitExportService.AllocateIds(sourceId, AudioSlots, parts);
        if (ids.Length != parts || ids.Any(id => id <= 0 || id / 10000 != sourceId / 10000 || id % 10000 is < ChartSplitExportService.PracticeFirstSlot or > ChartSplitExportService.PracticeLastSlot)) throw new InvalidDataException("曲号必须位于本工具的练习范围：STD 8000–8999 或 DX 18000–18999。");
        var used = new HashSet<int>(AudioSlots); foreach (var id in ids) if (!used.Add(id % 10000)) throw new SplitConflict($"曲号 {id} 或其共享声源 {id % 10000} 已占用，不会覆盖。");
        var g = request?.GenreId ?? genre; var v = request?.VersionId ?? version;
        if (!genres.Any(x => x.Id == g) || !versions.Any(x => x.Id == v)) throw new InvalidDataException("请选择已加载的普通流派与版本。");
        return new(opt, baseTitle, titles, g, v, ids, Path.Combine(OptionRoot, opt), CanInstall, Notice, genres, versions);
    }
}
