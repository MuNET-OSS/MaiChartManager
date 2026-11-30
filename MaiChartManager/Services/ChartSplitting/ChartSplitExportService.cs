using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using MaiChartManager.Controllers.Charts.Services;
using MaiChartManager.Models;
using MaiChartManager.Utils;
using NAudio.Wave;
using VGAudio.Cli;
using VGAudio;
using Xv2CoreLib.ACB;

namespace MaiChartManager.Services.ChartSplitting;

public sealed record ChartSplitRequest(long[] Cuts, double PreBeats, double PostBeats, double FadeInBeats, double FadeOutBeats,
    string? OptName = null, string? BaseTitle = null, string[]? SegmentTitles = null, int? GenreId = null, int? VersionId = null,
    int[]? Ids = null, string? ExpectedDestination = null);
public readonly record struct SplitWindow(double From, double To, double Lead, double FadeIn, double FadeOut);

public static class ChartSplitExportService
{
    private const long MiB = 1024 * 1024;
    private static void Check(bool valid, string message) { if (!valid) throw new InvalidDataException(message); }
    private static void LimitFile(string path, long maximum)
    {
        var info = new FileInfo(path);
        if (!info.Exists) throw new FileNotFoundException();
        Check(info.Length is > 0 && info.Length <= maximum && !info.Attributes.HasFlag(FileAttributes.ReparsePoint), "源文件为空、过大或是符号链接。");
    }

    public static (MusicXmlWithABJacket Music, Ma2SplitChart Chart) Resolve(StaticSettings settings, string assetDir, int songId, int level)
    {
        // assetDir is only a lookup key. Never resolve a client supplied filesystem path.
        Check(assetDir.Length == 4 && StaticSettings.ADirRegex().IsMatch(assetDir) && songId > 0 && level is >= 0 and < 6, "无效的曲目或难度。");
        var music = settings.GetMusic(songId, assetDir) ?? throw new FileNotFoundException();
        Check(songId < 20000 && music.GenreId != 107, "暂不支持宴会场或特殊曲目 ID。");
        var chart = music.Charts[level];
        Check(chart.Enable, "该难度没有启用。");
        var name = chart.Path;
        Check(!string.IsNullOrEmpty(name) && name.IndexOfAny(['/', '\\', ':']) < 0 && Path.GetFileName(name) == name &&
            name.EndsWith(".ma2", StringComparison.OrdinalIgnoreCase), "无效的谱面文件名。");
        var path = Path.Combine(Path.GetDirectoryName(music.FilePath)!, name);
        LimitFile(path, 2 * MiB);
        return (music, Ma2SplitChart.Parse(File.ReadAllText(path)));
    }

    public static (int Id, string Acb, string Awb) ResolveAudio(MusicXmlWithABJacket music)
    {
        if (!AudioConvert.TryResolveAcbAwb([music.CueId, music.Id], out int id, out var acb, out var awb) || acb == null || awb == null)
            throw new FileNotFoundException();
        // ACB_File.Load(path) resolves the AWB alongside that ACB. Don't silently read a different bank.
        Check(string.Equals(Path.ChangeExtension(acb, ".awb"), awb, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal), "ACB/AWB 位于不同目录或文件名不匹配。");
        return (id, acb, awb);
    }

    public static long[] Boundaries(ChartSplitRequest r, long end)
    {
        Check(r.Cuts is { Length: > 0 and <= 31 }, "每次须选 1–31 个切点。");
        foreach (var b in new[] { r.PreBeats, r.PostBeats, r.FadeInBeats, r.FadeOutBeats })
            Check(double.IsFinite(b) && b is >= 0 and <= 32, "保留和淡入淡出须为 0–32 拍。");
        long prev = 0;
        foreach (var t in r.Cuts!) { Check(t > prev && t < end, "切点必须递增且位于谱面内部。"); prev = t; }
        return [0, .. r.Cuts!, end];
    }

    public static SplitWindow Window(double start, double end, double bpmStart, double bpmEnd, double duration, ChartSplitRequest r)
    {
        Check(start < duration && end > start && start >= 0, "片段位于歌曲音频范围外。");
        double pre = 60 / bpmStart, post = 60 / bpmEnd;
        double from = Math.Max(0, start - pre * r.PreBeats), to = Math.Min(duration, end + post * r.PostBeats);
        return new(from, to, start - from, Math.Min(start - from, pre * r.FadeInBeats), Math.Min(Math.Max(0, to - end), post * r.FadeOutBeats));
    }

    // Local allocation policy, NOT an official reserved range. Never wrap into lower IDs.
    internal const int PracticeFirstSlot = 8000, PracticeLastSlot = 8999;
    public static int[] AllocateIds(int sourceId, IEnumerable<int> occupied, int count, int first = PracticeFirstSlot)
    {
        Check(sourceId is > 0 and < 20000 && first is >= PracticeFirstSlot and <= PracticeLastSlot && count is > 0 and <= 32, "练习曲号分配参数无效。");
        var busy = occupied.Append(sourceId).Select(x => (int)(Math.Abs((long)x) % 10000)).ToHashSet();
        var ids = new List<int>();
        for (int n = first; n <= PracticeLastSlot && ids.Count < count; n++)
            if (!busy.Contains(n)) ids.Add(sourceId / 10000 * 10000 + n);
        Check(ids.Count == count, "本工具的练习号段没有足够空位，不会自动改用其他号段。");
        return ids.ToArray();
    }

    private static IEnumerable<int> Occupied(StaticSettings settings)
    {
        foreach (var music in settings.GetMusicList()) { yield return music.Id; yield return music.CueId; yield return music.MovieId; }
        foreach (var k in StaticSettings.AssetBundleJacketMap.Keys.Concat(StaticSettings.PseudoAssetBundleJacketMap.Keys).Concat(StaticSettings.MovieDataMap.Keys)) yield return k;
        foreach (var k in StaticSettings.AcbAwb.Keys)
        {
            var stem = Path.GetFileNameWithoutExtension(k);
            if (stem.StartsWith("music", StringComparison.OrdinalIgnoreCase) && int.TryParse(stem.AsSpan(5), out var id)) yield return id;
        }
    }

    public static XmlDocument BuildXml(XmlDocument source, int id, int part, int level, int count, double bpm, string? titleOverride = null)
    {
        // Clone rather than using the live MusicXml setters/Save, preserving rights/events, provenance and levels.
        var doc = (XmlDocument)source.CloneNode(true);
        var root = doc.DocumentElement ?? throw new InvalidDataException("缺少 MusicData。");
        void Set(string key, string v) { var n = root.SelectSingleNode(key) ?? throw new InvalidDataException($"缺少 XML 字段 {key}。"); n.InnerText = v; }
        var title = titleOverride ?? $"{root.SelectSingleNode("name/str")?.InnerText} [{part:D2}]";
        Set("dataName", $"music{id:D6}"); Set("name/id", id.ToString(CultureInfo.InvariantCulture)); Set("name/str", title);
        Set("sortName", $"{root.SelectSingleNode("sortName")?.InnerText}{part:D2}");
        // MusicData.bpm is an Int32 display field in Sinmai, not the MA2 tempo map.
        // Keep the original song's integer display BPM. A slice can legitimately start at 57.333 BPM in MA2.
        if (!int.TryParse(root["bpm"]?.InnerText, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
            Set("bpm", checked((int)Math.Round(bpm, MidpointRounding.AwayFromZero)).ToString(CultureInfo.InvariantCulture));
        foreach (var k in new[] { "cueName", "movieName" }) { Set(k + "/id", (id % 10000).ToString(CultureInfo.InvariantCulture)); Set(k + "/str", title); }
        foreach (var k in new[] { "jacketFile", "thumbnailName" }) if (root.SelectSingleNode(k) is { } node) node.InnerText = "";
        var notes = root.SelectNodes("notesData/Notes")!;
        Check(notes.Count > level, "曲目 XML 缺少所选难度。");
        for (int i = 0; i < notes.Count; i++)
        {
            var at = $"notesData/Notes[{i + 1}]/";
            Set(at + "file/path", $"{id:D6}_{i:D2}.ma2"); Set(at + "isEnable", i == level ? "true" : "false");
            Set(at + "maxNotes", (i == level ? count : 0).ToString(CultureInfo.InvariantCulture));
            // The game's displayed badge (musicLevelID) is independent of its chart constant.
            // Clear both integer components on the clone only, including disabled difficulties.
            var note = (XmlElement)notes[i]!;
            foreach (var field in new[] { "level", "levelDecimal" })
                (note[field] ?? (XmlElement)note.AppendChild(doc.CreateElement(field))!).InnerText = "0";
        }
        return doc;
    }

    internal static void ApplyCategory(XmlDocument xml, int genre, string genreRef, int version, string versionRef, int versionCode, bool changedVersion)
    {
        var root = xml.DocumentElement!;
        void Set(string key, string value) { var node = root.SelectSingleNode(key) ?? throw new InvalidDataException($"曲目缺少 {key}。"); node.InnerText = value; }
        Set("genreName/id", genre.ToString(CultureInfo.InvariantCulture)); Set("genreName/str", genreRef);
        Set("AddVersion/id", version.ToString(CultureInfo.InvariantCulture)); Set("AddVersion/str", versionRef);
        if (changedVersion) Set("version", versionCode.ToString(CultureInfo.InvariantCulture));
    }

    // Crop on whole sample frames; all channels share exactly the same linear amplitude envelope.
    public static MemoryStream Crop(WaveFileReader source, SplitWindow w, CancellationToken token)
    {
        var fmt = source.WaveFormat;
        Check(fmt.Encoding == WaveFormatEncoding.Pcm && fmt.BitsPerSample == 16 && fmt.Channels is 1 or 2 && fmt.SampleRate is >= 8000 and <= 96000, "仅支持 16-bit 单/双声道 PCM。");
        long Frame(double sec) => Math.Clamp((long)Math.Round(sec * fmt.SampleRate), 0, source.Length / fmt.BlockAlign);
        long start = Frame(w.From), end = Frame(w.To), frames = end - start;
        Check(frames > 0 && frames * fmt.BlockAlign <= 192 * MiB, "音频片段为空或过长。");
        long fi = Frame(w.From + w.FadeIn) - start, fo = end - Frame(w.To - w.FadeOut);
        int bytes = checked((int)(frames * fmt.BlockAlign));
        var wav = new MemoryStream(44 + bytes);
        using var writer = new BinaryWriter(wav, Encoding.ASCII, leaveOpen: true);
        writer.Write("RIFF"u8); writer.Write(bytes + 36); writer.Write("WAVEfmt "u8); writer.Write(16); writer.Write((short)1);
        writer.Write((short)fmt.Channels); writer.Write(fmt.SampleRate); writer.Write(fmt.AverageBytesPerSecond); writer.Write((short)fmt.BlockAlign); writer.Write((short)16);
        writer.Write("data"u8); writer.Write(bytes);
        source.Position = start * fmt.BlockAlign;
        var buffer = new byte[8192 * fmt.BlockAlign];
        for (long offset = 0; offset < frames;)
        {
            token.ThrowIfCancellationRequested();
            int n = (int)Math.Min(8192, frames - offset);
            source.ReadExactly(buffer.AsSpan(0, n * fmt.BlockAlign));
            for (int j = 0; j < n; j++)
            {
                long at = offset + j;
                double gain = at < fi ? (double)at / fi : at >= frames - fo ? (double)(frames - 1 - at) / fo : 1;
                if (gain == 1) continue;
                for (int c = 0; c < fmt.Channels; c++)
                {
                    var sample = buffer.AsSpan((j * fmt.Channels + c) * 2, 2);
                    BinaryPrimitives.WriteInt16LittleEndian(sample, (short)Math.Round(BinaryPrimitives.ReadInt16LittleEndian(sample) * gain));
                }
            }
            writer.Write(buffer, 0, n * fmt.BlockAlign); offset += n;
        }
        wav.Position = 0; return wav;
    }

    private static void Encode(MemoryStream wav, string acbPath, CancellationToken token, Action<int, int>? frames)
    {
        // Same no-preview template and HCA encoding as Audio.ConvertToMai; input is already PCM16,
        // so avoid a redundant ffmpeg roundtrip and its shared debug dump.
        var template = Audio.LoadCueTemplate(Path.Combine(AppContext.BaseDirectory, "nopreview.acb"));
        var wrapper = new ACB_Wrapper(template);
        var track = PracticeHca.Encode(wav, token, frames);
        wrapper.Cues[0].AddTrackToCue(track, true, false, EncodeType.HCA);
        wrapper.AcbFile.Save(acbPath);
        Check(File.Exists(acbPath) && File.Exists(Path.ChangeExtension(acbPath, ".awb")), "音频编码未生成 ACB/AWB。");
    }

    internal static ChartSplitPlan Plan(StaticSettings settings, MusicXmlWithABJacket music, int parts, ChartSplitRequest? request, CancellationToken token)
    {
        var game = StaticSettings.GamePath;
        if (!string.Equals(Path.GetFullPath(music.GamePath), Path.GetFullPath(game), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)) throw new SplitConflict("当前游戏目录已改变，请重新载入曲库。");
        var cat = ChartSplitCatalog.Scan(game, token);
        var imagePath = Path.GetFullPath(StaticSettings.ImageAssetsDir);
        if (!imagePath.Equals(Path.GetFullPath(Path.Combine(game, "LocalAssets")), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)) cat.ScanLoose(imagePath);
        foreach (var id in Occupied(settings)) cat.AddId(id);
        foreach (var song in settings.GetMusicList()) cat.Names.Add((song.Name ?? "").Normalize(NormalizationForm.FormKC).Trim());
        var (g, v) = cat.Practice.Resolve();
        if (request?.GenreId is int expectedGenre && expectedGenre != g || request?.VersionId is int expectedVersion && expectedVersion != v) throw new SplitConflict("练习分区编号已变更，请重新预检。");
        return cat.Plan(music.Id, music.Name, g, v, [new(g, ChartSplitPractice.Label)], [new(v, ChartSplitPractice.Label)], parts, request);
    }
    internal static void ValidateCuts(Ma2SplitChart chart, ChartSplitRequest request) { var cuts = Boundaries(request, chart.EndTick); for (int i = 1; i < cuts.Length; i++) chart.Slice(cuts[i - 1], cuts[i], 0); }
    internal static ChartSplitPlan Install(StaticSettings settings, MusicXmlWithABJacket music, Ma2SplitChart chart, int level, ChartSplitRequest request, CancellationToken token, ChartSplitWork? work = null)
    {
        Check(request.OptName != null && request.Ids != null && request.SegmentTitles != null && request.GenreId != null && request.VersionId != null && request.BaseTitle != null, "直接安装前请先完成预检确认。");
        ChartSplitPlan Recheck()
        {
            var p = Plan(settings, music, Boundaries(request, chart.EndTick).Length - 1, request, token);
            if (!p.CanInstall) throw new SplitConflict(p.LoaderNotice);
            if (!string.Equals(p.Destination, request.ExpectedDestination, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)) throw new SplitConflict("游戏目录或 Opt 已变化，请重新预检。");
            return p;
        }
        work?.Step("validating");
        var plan = Recheck(); using var zip = ExportTracked(settings, music, chart, level, request, token, plan, work);
        ChartSplitPublisher.Publish(plan, zip, () => { Recheck(); }, token, work); return plan;
    }
    public static FileStream Export(StaticSettings settings, MusicXmlWithABJacket music, Ma2SplitChart chart, int level, ChartSplitRequest request, CancellationToken token, ChartSplitPlan? prepared = null)
        => ExportTracked(settings, music, chart, level, request, token, prepared, null);

    internal static FileStream ExportTracked(StaticSettings settings, MusicXmlWithABJacket music, Ma2SplitChart chart, int level, ChartSplitRequest request, CancellationToken token, ChartSplitPlan? prepared, ChartSplitWork? work)
    {
        var cuts = Boundaries(request, chart.EndTick);
        var (_, acb, awb) = ResolveAudio(music);
        LimitFile(acb, 4 * MiB); LimitFile(awb, 32 * MiB);
        var plan = prepared ?? Plan(settings, music, cuts.Length - 1, request, token);
        var ids = plan.Ids; var opt = plan.OptName;
        request = request with { SegmentTitles = plan.SegmentTitles, GenreId = plan.GenreId, VersionId = plan.VersionId };
        if (music.RealJacketPath is { } image) LimitFile(image, 16 * MiB);
        byte[]? jacket = music.GetMusicJacketPngData();
        Check(!music.HasJacket || jacket != null, "无法读取原曲封面。");
        var xml = music.GetInnerXmlClone();
        ApplyCategory(xml, plan.GenreId, ChartSplitPractice.Label, plan.VersionId, ChartSplitPractice.Label, ChartSplitPractice.VersionCode(plan.VersionId), true);
        token.ThrowIfCancellationRequested();
        work?.Step("decoding");
        using var decoded = new MemoryStream(Audio.AcbToWav(acb), writable: false);
        Check(decoded.Length <= 192 * MiB, "原曲音频过长。");
        using var pcm = new WaveFileReader(decoded);
        return BuildZip(chart, level, request, cuts, ids, opt, jacket, xml, pcm, token, work);
    }

    internal static FileStream BuildZip(Ma2SplitChart chart, int level, ChartSplitRequest request, long[] cuts, int[] ids, string opt, byte[]? jacket, XmlDocument xml, WaveFileReader pcm, CancellationToken token, ChartSplitWork? work = null)
    {
        var duration = pcm.TotalTime.TotalSeconds;
        Check(duration is > 0 and <= 900, "仅支持 15 分钟以内的音频。");
        double Bpm(long t) => chart.Tempos.Last(x => x.Tick <= t).Bpm;
        var planned = Enumerable.Range(0, ids.Length).Select(i =>
        {
            token.ThrowIfCancellationRequested(); work?.Step("chart", i + 1);
            var a = cuts[i]; var b = cuts[i + 1];
            var w = Window(chart.SecondsAt(a), chart.SecondsAt(b), Bpm(a), Bpm(b), duration, request);
            return (window: w, chart: chart.Slice(a, b, chart.LeadTicks(a, w.Lead)), bpm: Bpm(a));
        }).ToArray();
        Check(planned.Sum(x => x.window.To - x.window.From) <= 1200, "导出音频累计不得超过 20 分钟。");
        string temp = Directory.CreateTempSubdirectory("mcm-split-").FullName;
        FileStream? zip = null;
        try
        {
            zip = new FileStream(Path.Combine(Path.GetTempPath(), $"mcm-split-{Guid.NewGuid():N}.zip"), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read, 81920, FileOptions.DeleteOnClose);
            using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, leaveOpen: true))
            {
                if (request.GenreId is int genre && request.VersionId is int version) ChartSplitPractice.AddDefinitions(archive, opt, genre, version);
                long total = 0;
                for (int i = 0; i < ids.Length; i++)
                {
                    token.ThrowIfCancellationRequested();
                    work?.Step("chart", i + 1);
                    var (window, ma2, bpm) = planned[i]; int id = ids[i], audioId = id % 10000;
                    var dir = Directory.CreateDirectory(Path.Combine(temp, $"part{i}")).FullName;
                    var song = Directory.CreateDirectory(Path.Combine(dir, "music", $"music{id:D6}")).FullName;
                    File.WriteAllText(Path.Combine(song, $"{id:D6}_{level:D2}.ma2"), ma2);
                    BuildXml(xml, id, i + 1, level, MaidataImportService.ParseTNumAllFromMa2(ma2), bpm, request.SegmentTitles?[i]).Save(Path.Combine(song, "Music.xml"));
                    var sound = Directory.CreateDirectory(Path.Combine(dir, "SoundData")).FullName;
                    work?.Step("cropping", i + 1);
                    using (var slice = Crop(pcm, window, token))
                    {
                        token.ThrowIfCancellationRequested(); work?.Step("encoding", i + 1);
                        Encode(slice, Path.Combine(sound, $"music{audioId:D6}.acb"), token,
                            work is null ? null : (completed, totalFrames) => work.Step("encoding", i + 1, completed, totalFrames));
                    }
                    token.ThrowIfCancellationRequested();
                    if (jacket != null) { work?.Step("jacket", i + 1); AssetBundleCreator.CreateMusicJacketAssetBundles(jacket, Path.Combine(dir, "AssetBundleImages"), audioId); }
                    var files = Directory.GetFiles(dir, "*", SearchOption.AllDirectories); int written = 0;
                    work?.Step("packing", i + 1, 0, files.Length);
                    foreach (var file in files)
                    {
                        token.ThrowIfCancellationRequested();
                        total += new FileInfo(file).Length; Check(total <= 256 * MiB, "导出包过大。");
                        archive.CreateEntryFromFile(file, opt + "/" + Path.GetRelativePath(dir, file).Replace('\\', '/'), CompressionLevel.Fastest);
                        work?.Step("packing", i + 1, ++written, files.Length);
                    }
                    Directory.Delete(dir, recursive: true);
                }
            }
            zip.Position = 0; return zip;
        }
        catch { zip?.Dispose(); throw; }
        finally { Directory.Delete(temp, recursive: true); }
    }
}
