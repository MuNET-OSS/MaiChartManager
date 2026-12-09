using System.Globalization;
using System.Xml.Linq;

namespace MaiChartManager.Controllers.Charts.Services;

// Naming and self-contained category resources for generated packs. MCM still publishes and scans them.
internal static class PracticeOpt
{
    internal const string Group = "练习分区", Image = "UI_CMN_TabTitle_MCMPractice";

    private static IEnumerable<string> Packs(string gameRoot)
    {
        foreach (var root in new[] { Path.Combine(gameRoot, "Sinmai_Data", "StreamingAssets"), Path.Combine(gameRoot, "option") })
        {
            if (!Directory.Exists(root)) continue;
            foreach (var path in Directory.EnumerateFileSystemEntries(root))
                if (StaticSettings.ADirRegex().IsMatch(Path.GetFileName(path).ToUpperInvariant())) yield return path;
        }
    }

    internal static string SuggestName(string gameRoot)
    {
        if (!Path.IsPathFullyQualified(gameRoot)) throw new InvalidDataException("请先配置游戏目录。");
        var occupied = Packs(gameRoot).Select(p => Path.GetFileName(p)[1..]).ToHashSet(StringComparer.Ordinal);
        // Prefer this range, but never reserve a number by guessing which packages a player has.
        foreach (var n in Enumerable.Range(789, 211).Concat(Enumerable.Range(1, 788).Reverse()))
        {
            var suffix = n.ToString("D3", CultureInfo.InvariantCulture);
            if (!occupied.Contains(suffix)) return "A" + suffix;
        }
        throw new InvalidDataException("没有可推荐的空闲 Opt 编号。");
    }

    internal static void CheckName(string gameRoot, string requested)
    {
        if (Packs(gameRoot).Any(p => Path.GetFileName(p).Equals(requested, StringComparison.OrdinalIgnoreCase)))
            throw new IOException("这个 Opt 名称已经被占用，请换一个名称。不会覆盖或自动改名。");
    }

    internal const int FirstSlot = 8000, SlotCount = 1000;
    internal static int Slot(int id) => (int)(Math.Abs((long)id) % 10000);

    internal static (HashSet<int> Slots, HashSet<string> Titles) ReadOccupancy(string gameRoot, CancellationToken token)
    {
        var slots = new HashSet<int>();
        var titles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void ReserveName(string name)
        {
            foreach (var prefix in new[] { "music", "ui_jacket_" })
                if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) { name = name[prefix.Length..]; break; }
            if (int.TryParse(name.Split('_', 2)[0], NumberStyles.None, CultureInfo.InvariantCulture, out var id)) slots.Add(Slot(id));
        }
        void ReserveFiles(string? dir)
        {
            if (dir == null || !Directory.Exists(dir)) return;
            foreach (var file in Directory.EnumerateFiles(dir))
            {
                token.ThrowIfCancellationRequested();
                ReserveName(Path.GetFileNameWithoutExtension(file));
            }
        }
        foreach (var pack in Packs(gameRoot).Where(Directory.Exists))
        {
            token.ThrowIfCancellationRequested();
            ReserveFiles(StaticSettings.ResolveSubDir(pack, "SoundData"));
            ReserveFiles(StaticSettings.ResolveSubDir(pack, "MovieData"));
            if (StaticSettings.ResolveSubDir(pack, "AssetBundleImages") is { } images)
            {
                ReserveFiles(StaticSettings.ResolveSubDir(images, "jacket"));
                ReserveFiles(StaticSettings.ResolveSubDir(images, "jacket_s"));
            }
            if (StaticSettings.ResolveSubDir(pack, "music") is not { } songs) continue;
            foreach (var dir in Directory.EnumerateDirectories(songs))
            {
                token.ThrowIfCancellationRequested();
                ReserveName(Path.GetFileName(dir));
                foreach (var file in Directory.EnumerateFiles(dir))
                {
                    if (Path.GetExtension(file).Equals(".ma2", StringComparison.OrdinalIgnoreCase)) ReserveName(Path.GetFileNameWithoutExtension(file));
                    if (!Path.GetFileName(file).Equals("Music.xml", StringComparison.OrdinalIgnoreCase)) continue;
                    using var xml = System.Xml.XmlReader.Create(file, new System.Xml.XmlReaderSettings
                    {
                        DtdProcessing = System.Xml.DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 2 * 1024 * 1024
                    });
                    var music = XElement.Load(xml);
                    foreach (var key in new[] { "name", "cueName", "movieName" })
                        if (int.TryParse((string?)music.Element(key)?.Element("id"), out int id)) slots.Add(Slot(id));
                    if ((string?)music.Element("name")?.Element("str") is { } title)
                        titles.Add(title.Trim().Normalize(System.Text.NormalizationForm.FormKC));
                }
            }
        }
        ReserveFiles(StaticSettings.ImageAssetsDir);
        ReserveFiles(StaticSettings.MovieAssetsDir);
        return (slots, titles);
    }

    private static int VersionCode(int id) => id * 1000 + 1;

    private static (string Folder, string Prefix, string Tag) Layout(bool genre) => genre
        ? ("musicGenre", "musicgenre", "MusicGenre")
        : ("musicVersion", "MusicVersion", "MusicVersion");

    private static XElement Definition(bool genre, int id)
    {
        var (_, prefix, tag) = Layout(genre);
        return new XElement(tag + "Data", new XElement("dataName", $"{prefix}{id:D6}"),
            new XElement("name", new XElement("id", id), new XElement("str", Group)),
            new XElement("genreName", Group), new XElement("genreNameTwoLine", Group),
            genre ? null : new XElement("version", VersionCode(id)),
            new XElement("Color", new XElement("R", 99), new XElement("G", 190), new XElement("B", 168)),
            new XElement("FileName", Image), new XElement("priority", 0), new XElement("disable", false));
    }

    internal static (int Genre, int Version, int Code) WriteResources(string gameRoot, string stage,
        IEnumerable<int> referencedGenres, IEnumerable<int> referencedVersions, IEnumerable<int> referencedVersionCodes)
    {
        var packs = Packs(gameRoot).Where(Directory.Exists).ToArray();
        var art = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "PracticeTab.png"));
        foreach (var pack in packs)
        {
            var titleDir = new[] { "Common", "Sprites", "Tab", "Title" }.Aggregate((string?)pack,
                (parent, name) => parent == null ? null : StaticSettings.ResolveSubDir(parent, name));
            if (titleDir == null) continue;
            foreach (var file in Directory.EnumerateFiles(titleDir).Where(f => Path.GetFileNameWithoutExtension(f).Equals(Image, StringComparison.OrdinalIgnoreCase)))
                if (new FileInfo(file).Length != art.Length || !File.ReadAllBytes(file).AsSpan().SequenceEqual(art))
                    throw new InvalidDataException("已有 Opt 提供了不同的 Practice 标签图，不会覆盖。");
        }
        var codes = referencedVersionCodes.ToHashSet();
        int Resolve(bool genre, IEnumerable<int> references)
        {
            var (folder, prefix, tag) = Layout(genre);
            var occupied = references.ToHashSet();
            var definitions = new List<(int Id, XElement Xml)>();
            foreach (var pack in packs)
            {
                var parent = StaticSettings.ResolveSubDir(pack, folder);
                if (parent == null) continue;
                foreach (var dir in Directory.EnumerateDirectories(parent))
                {
                    var name = Path.GetFileName(dir);
                    if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && int.TryParse(name.AsSpan(prefix.Length), out int diskId)) occupied.Add(diskId);
                    foreach (var file in Directory.EnumerateFiles(dir).Where(f => Path.GetFileName(f).Equals(tag + ".xml", StringComparison.OrdinalIgnoreCase)))
                    {
                        var xml = XElement.Load(file);
                        if (!int.TryParse((string?)xml.Element("name")?.Element("id"), out int id)) continue;
                        occupied.Add(id);
                        if (!genre && int.TryParse((string?)xml.Element("version"), out int code)) codes.Add(code);
                        definitions.Add((id, xml));
                    }
                }
            }
            var related = definitions.Where(d => (string?)d.Xml.Element("genreName") == Group ||
                string.Equals((string?)d.Xml.Element("FileName"), Image, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (related.Length == 0)
                return Enumerable.Range(900, 9100).FirstOrDefault(n => !occupied.Contains(n) && (genre || !codes.Contains(VersionCode(n)))) is var next && next > 0
                    ? next : throw new InvalidDataException("没有空闲的练习分类编号。");

            // Compare the whole native definition (also recognizes bundles made before this refactor).
            // Do not adopt an unrelated same-name category, or allow a later load to shadow the ID.
            int owned = related[0].Id;
            if (related.Any(d => d.Id != owned) || definitions.Any(d => d.Id == owned && !XNode.DeepEquals(d.Xml, Definition(genre, owned))))
                throw new InvalidDataException("已有不同定义的练习分区或版本，不会覆盖。请先检查现有 Opt。");
            return owned;
        }
        int g = Resolve(true, referencedGenres), v = Resolve(false, referencedVersions);
        foreach (var (genre, id) in new[] { (true, g), (false, v) })
        {
            var (folder, prefix, tag) = Layout(genre);
            var dir = Directory.CreateDirectory(Path.Combine(stage, folder, $"{prefix}{id:D6}"));
            Definition(genre, id).Save(Path.Combine(dir.FullName, tag + ".xml"));
        }
        var images = Directory.CreateDirectory(Path.Combine(stage, "Common", "Sprites", "Tab", "Title"));
        File.WriteAllBytes(Path.Combine(images.FullName, Image + ".png"), art);
        return (g, v, VersionCode(v));
    }
}
