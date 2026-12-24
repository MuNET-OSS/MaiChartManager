using System.Globalization;
using System.Xml.Linq;
using MaiChartManager.Utils;

namespace MaiChartManager.Controllers.Charts.Services;

// Naming and self-contained category resources for generated packs. MCM still publishes and scans them.
internal static class PracticeOpt
{
    internal const string Group = "练习分区";
    internal const string Image = "UI_CMN_TabTitle_MCMPractice";

    private static IEnumerable<string> Packs(string gameRoot)
    {
        var roots = new[]
        {
            Path.Combine(gameRoot, "Sinmai_Data", "StreamingAssets"),
            Path.Combine(gameRoot, "option")
        };

        foreach (var root in roots)
        {
            foreach (var path in StaticSettings.EnumerateOptEntries(root, checkOccupancy: true))
                yield return path;
        }
    }

    internal static string SuggestName(string gameRoot)
    {
        if (!Path.IsPathFullyQualified(gameRoot))
            throw new InvalidDataException("请先配置游戏目录。");

        var occupied = Packs(gameRoot)
            .Select(path => Path.GetFileName(path)[1..])
            .ToHashSet(StringComparer.Ordinal);

        // Prefer this range, but never reserve a number by guessing which packages a player has.
        var numbers = Enumerable.Range(789, 211)
            .Concat(Enumerable.Range(1, 788).Reverse());
        foreach (var number in numbers)
        {
            var suffix = number.ToString("D3", CultureInfo.InvariantCulture);
            if (occupied.Contains(suffix))
                continue;

            return "A" + suffix;
        }

        throw new InvalidDataException("没有可推荐的空闲 Opt 编号。");
    }

    internal static void CheckName(string gameRoot, string requested)
    {
        var taken = Packs(gameRoot).Any(path =>
            Path.GetFileName(path).Equals(requested, StringComparison.OrdinalIgnoreCase));
        if (taken)
            throw new IOException("这个 Opt 名称已经被占用，请换一个名称。不会覆盖或自动改名。");
    }

    internal const int FirstSlot = 8000;
    internal const int SlotCount = 1000;

    internal static int Slot(int id) => MaiUtils.SharedMusicResourceId(id);

    internal static (HashSet<int> Slots, HashSet<string> Titles) ReadOccupancy(
        string gameRoot,
        CancellationToken token)
    {
        var slots = new HashSet<int>();
        var titles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void ReserveName(string name)
        {
            foreach (var prefix in new[] { "music", "ui_jacket_" })
            {
                if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    continue;

                name = name[prefix.Length..];
                break;
            }

            var firstPart = name.Split('_', 2)[0];
            if (int.TryParse(firstPart, NumberStyles.None, CultureInfo.InvariantCulture, out var id))
                slots.Add(Slot(id));
        }

        void ReserveFiles(string? directory)
        {
            if (directory == null || !Directory.Exists(directory))
                return;

            foreach (var file in Directory.EnumerateFiles(directory))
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

            if (StaticSettings.ResolveSubDir(pack, "music") is not { } songs)
                continue;

            foreach (var directory in Directory.EnumerateDirectories(songs))
            {
                token.ThrowIfCancellationRequested();
                ReserveName(Path.GetFileName(directory));

                foreach (var file in Directory.EnumerateFiles(directory))
                {
                    var fileName = Path.GetFileName(file);
                    if (Path.GetExtension(file).Equals(".ma2", StringComparison.OrdinalIgnoreCase))
                    {
                        ReserveName(Path.GetFileNameWithoutExtension(file));
                    }

                    if (!fileName.Equals("Music.xml", StringComparison.OrdinalIgnoreCase))
                        continue;

                    using var xml = System.Xml.XmlReader.Create(
                        file,
                        new System.Xml.XmlReaderSettings
                        {
                            DtdProcessing = System.Xml.DtdProcessing.Prohibit,
                            XmlResolver = null,
                            MaxCharactersInDocument = 2 * 1024 * 1024
                        });
                    var music = XElement.Load(xml);

                    foreach (var key in new[] { "name", "cueName", "movieName" })
                    {
                        var value = (string?)music.Element(key)?.Element("id");
                        if (int.TryParse(value, out var id))
                            slots.Add(Slot(id));
                    }

                    if ((string?)music.Element("name")?.Element("str") is { } title)
                    {
                        titles.Add(title.Trim().Normalize(System.Text.NormalizationForm.FormKC));
                    }
                }
            }
        }

        ReserveFiles(StaticSettings.ImageAssetsDir);
        ReserveFiles(StaticSettings.MovieAssetsDir);
        return (slots, titles);
    }

    private static int VersionCode(int id) => id * 1000 + 1;

    private static (string Folder, string Prefix, string Tag) Layout(bool genre)
    {
        return genre
            ? ("musicGenre", "musicgenre", "MusicGenre")
            : ("musicVersion", "MusicVersion", "MusicVersion");
    }

    private static XElement Definition(bool genre, int id)
    {
        var (_, prefix, tag) = Layout(genre);
        return new XElement(
            tag + "Data",
            new XElement("dataName", $"{prefix}{id:D6}"),
            new XElement(
                "name",
                new XElement("id", id),
                new XElement("str", Group)),
            new XElement("genreName", Group),
            new XElement("genreNameTwoLine", Group),
            genre ? null : new XElement("version", VersionCode(id)),
            new XElement(
                "Color",
                new XElement("R", 99),
                new XElement("G", 190),
                new XElement("B", 168)),
            new XElement("FileName", Image),
            new XElement("priority", 0),
            new XElement("disable", false));
    }

    internal static (int Genre, int Version, int Code) WriteResources(
        string gameRoot,
        string? stage,
        IEnumerable<int> referencedGenres,
        IEnumerable<int> referencedVersions,
        IEnumerable<int> referencedVersionCodes)
    {
        var packs = Packs(gameRoot).Where(Directory.Exists).ToArray();
        var art = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "PracticeTab.png"));

        ValidateExistingArtwork(packs, art);

        var codes = referencedVersionCodes.ToHashSet();
        var genre = Resolve(true, referencedGenres, packs, codes);
        var version = Resolve(false, referencedVersions, packs, codes);

        if (stage == null)
            return (genre, version, VersionCode(version));

        foreach (var (isGenre, id) in new[] { (true, genre), (false, version) })
        {
            var (folder, prefix, tag) = Layout(isGenre);
            var directory = Directory.CreateDirectory(
                Path.Combine(stage, folder, $"{prefix}{id:D6}"));
            Definition(isGenre, id).Save(Path.Combine(directory.FullName, tag + ".xml"));
        }

        var images = Directory.CreateDirectory(
            Path.Combine(stage, "Common", "Sprites", "Tab", "Title"));
        File.WriteAllBytes(Path.Combine(images.FullName, Image + ".png"), art);
        return (genre, version, VersionCode(version));
    }

    private static void ValidateExistingArtwork(IEnumerable<string> packs, byte[] expected)
    {
        foreach (var pack in packs)
        {
            var titleDir = new[] { "Common", "Sprites", "Tab", "Title" }
                .Aggregate(
                    (string?)pack,
                    (parent, name) => parent == null
                        ? null
                        : StaticSettings.ResolveSubDir(parent, name));
            if (titleDir == null)
                continue;

            foreach (var file in Directory.EnumerateFiles(titleDir))
            {
                var name = Path.GetFileNameWithoutExtension(file);
                if (!name.Equals(Image, StringComparison.OrdinalIgnoreCase))
                    continue;

                var matches = new FileInfo(file).Length == expected.Length
                    && File.ReadAllBytes(file).AsSpan().SequenceEqual(expected);
                if (!matches)
                    throw new InvalidDataException("已有 Opt 提供了不同的 Practice 标签图，不会覆盖。");
            }
        }
    }

    private static int Resolve(
        bool genre,
        IEnumerable<int> references,
        IEnumerable<string> packs,
        HashSet<int> codes)
    {
        var (folder, prefix, tag) = Layout(genre);
        var occupied = references.ToHashSet();
        var definitions = new List<(int Id, XElement Xml)>();

        foreach (var pack in packs)
        {
            var parent = StaticSettings.ResolveSubDir(pack, folder);
            if (parent == null)
                continue;

            foreach (var directory in Directory.EnumerateDirectories(parent))
            {
                var name = Path.GetFileName(directory);
                if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                    && int.TryParse(name.AsSpan(prefix.Length), out var diskId))
                {
                    occupied.Add(diskId);
                }

                foreach (var file in Directory.EnumerateFiles(directory))
                {
                    if (!Path.GetFileName(file).Equals(tag + ".xml", StringComparison.OrdinalIgnoreCase))
                        continue;

                    var xml = XElement.Load(file);
                    if (!int.TryParse((string?)xml.Element("name")?.Element("id"), out var id))
                        continue;

                    occupied.Add(id);
                    if (!genre && int.TryParse((string?)xml.Element("version"), out var code))
                        codes.Add(code);
                    definitions.Add((id, xml));
                }
            }
        }

        var related = definitions
            .Where(definition =>
                (string?)definition.Xml.Element("genreName") == Group
                || string.Equals(
                    (string?)definition.Xml.Element("FileName"),
                    Image,
                    StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (related.Length == 0)
        {
            var next = Enumerable.Range(900, 9100)
                .FirstOrDefault(id =>
                    !occupied.Contains(id)
                    && (genre || !codes.Contains(VersionCode(id))));
            if (next > 0)
                return next;

            throw new InvalidDataException("没有空闲的练习分类编号。");
        }

        // Compare the whole native definition (also recognizes bundles made before this refactor).
        // Do not adopt an unrelated same-name category, or allow a later load to shadow the ID.
        var owned = related[0].Id;
        var hasDifferentId = related.Any(definition => definition.Id != owned);
        var hasDifferentDefinition = definitions.Any(definition =>
            definition.Id == owned
            && !XNode.DeepEquals(definition.Xml, Definition(genre, owned)));
        if (hasDifferentId || hasDifferentDefinition)
        {
            throw new InvalidDataException(
                "已有不同定义的练习分区或版本，不会覆盖。请先检查现有 Opt。");
        }

        return owned;
    }
}
