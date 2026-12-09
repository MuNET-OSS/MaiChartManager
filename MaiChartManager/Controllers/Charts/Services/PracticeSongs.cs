using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Xml.Linq;
using MaiChartManager.Models;
using MaiChartManager.Utils;
using NAudio.Utils;
using NAudio.Wave;

namespace MaiChartManager.Controllers.Charts.Services;

public static class PracticeSongs
{
    public sealed record Request(long[] Cuts, string OptName, string BaseTitle, double PreBeats = 2, double PostBeats = 2, double FadeInBeats = 1, double FadeOutBeats = 1, string[]? SegmentTitles = null);
    internal sealed record Result(string OptName, int[] Ids, string[] Titles);
    internal sealed record Update(string Stage, int Part, int Parts, string Message);
    private const string Group = PracticeOpt.Group;
    private static void Require(bool condition, string reason) { if (!condition) throw new InvalidDataException(reason); }
    private static int Slot(int id) => PracticeOpt.Slot(id);

    internal static (MusicXmlWithABJacket Music, PracticeChart Chart, int Cue) Read(StaticSettings settings, string assetDir, int id, int level)
    {
        Require(id is > 0 and < 20000 && level is >= 0 and < 5 && assetDir.Length == 4 && StaticSettings.ADirRegex().IsMatch(assetDir), "仅支持普通单人谱面。");
        var music = settings.GetMusic(id, assetDir) ?? throw new FileNotFoundException();
        Require(music.GenreId != 107 && music.UtagePlayStyle != 1 && music.Charts[level].Enable, "这张谱面未启用或不是普通单人谱。");
        var name = music.Charts[level].Path;
        Require(!string.IsNullOrEmpty(name) && name.IndexOfAny(['/', '\\', ':']) < 0 && name.EndsWith(".ma2", StringComparison.OrdinalIgnoreCase), "无效谱面文件名。");
        var file = new FileInfo(Path.Combine(Path.GetDirectoryName(music.FilePath)!, name));
        if (!file.Exists) throw new FileNotFoundException();
        Require(file.Length is > 0 and <= 2097152, "谱面为空或太大。");
        if (!AudioConvert.TryResolveAcbAwb([music.CueId, id], out var cue, out _, out _)) throw new FileNotFoundException();
        return (music, PracticeChart.Parse(File.ReadAllText(file.FullName)), cue);
    }

    internal static async Task<Result> Generate(StaticSettings settings, string assetDir, int id, int level, Request request, Func<Update, Task>? progress, CancellationToken token)
    {
        var game = StaticSettings.GamePath;
        Require(Path.IsPathFullyQualified(game) && File.Exists(Path.Combine(StaticSettings.StreamingAssets, "A000", "DataConfig.xml")), "没有确认待写入的游戏曲库。");
        var (music, chart, cue) = Read(settings, assetDir, id, level);
        Require(request.Cuts is { Length: > 0 and <= 31 } && new[] { request.PreBeats, request.PostBeats, request.FadeInBeats, request.FadeOutBeats }.All(n => n is >= 0 and <= 32), "切点或留音设置不正确。");
        long[] bounds = [0, ..request.Cuts, chart.EndTick];
        var count = bounds.Length - 1;
        Task Step(string stage, int part, string message) => progress?.Invoke(new(stage, part, count, message)) ?? Task.CompletedTask;
        await Step("validating", 0, "检查切点与曲库…");
        string[] titles = request.SegmentTitles ?? Enumerable.Range(1, count).Select(n => $"{request.BaseTitle} [{n:D2}]").ToArray();
        titles = titles.Select(t => t?.Trim() ?? "").ToArray();
        Require(titles.Length == count && titles.All(t => t.Length is > 0 and <= 128 && !t.Any(char.IsControl)), "每段需要有效曲名。");
        var xml = XElement.Parse(music.GetInnerXmlClone().OuterXml);
        var jacket = music.GetMusicJacketPngData();
        var path = await AudioConvert.GetCachedWavPath(cue) ?? throw new FileNotFoundException("没有可读取的源曲音频。");
        using var reader = new WaveFileReader(path);
        Require(reader.WaveFormat.Encoding == WaveFormatEncoding.Pcm && reader.WaveFormat.BitsPerSample == 16 && reader.WaveFormat.Channels is 1 or 2 && reader.TotalTime.TotalSeconds is > 0 and <= 900, "仅支持 15 分钟以内的 PCM16 乐曲。");
        var parts = new (double Start, double End, double In, double Out, string Ma2, int Notes)[count];
        for (int i = 0; i < count; i++)
        {
            var a = bounds[i]; var b = bounds[i+1];
            Require(a >= 0 && b <= chart.EndTick && a < b, "切点必须递增且位于谱面内。");
            var from = chart.SecondsAt(a); var to = chart.SecondsAt(b);
            var beatIn = 60 / chart.BpmAt(a); var beatOut = 60 / chart.BpmAt(b);
            var start = Math.Max(0, from - request.PreBeats * beatIn);
            var end = Math.Min(reader.TotalTime.TotalSeconds, to + request.PostBeats * beatOut);
            Require(from < reader.TotalTime.TotalSeconds && end > start, "片段超出乐曲范围。");
            var ma2 = chart.Slice(a, b, chart.LeadTicks(a, from - start));
            parts[i] = (start, end, Math.Min(from - start, request.FadeInBeats * beatIn), Math.Clamp(end - to, 0, request.FadeOutBeats * beatOut), ma2, MaidataImportService.ParseTNumAllFromMa2(ma2));
        }
        Require(parts.Sum(p => p.End - p.Start) <= 1200, "一次生成的音频总长度不得超过 20 分钟。");

        int[] ids = [];
        var opt = await settings.PublishAssetDir(request.OptName, false, async stage =>
        {
            if (StaticSettings.GamePath != game) throw new IOException("游戏目录已变化，请重新打开谱面。");
            PracticeOpt.CheckName(game, request.OptName);
            var existing = settings.GetMusicList().ToArray();
            var (used, names) = PracticeOpt.ReadOccupancy(game, token);
            Require(titles.All(t => names.Add(t.Normalize(NormalizationForm.FormKC))), "曲名重复或已经存在。");
            used.Add(Slot(id)); used.Add(Slot(cue));
            ids = Enumerable.Range(PracticeOpt.FirstSlot, PracticeOpt.SlotCount).Where(n => !used.Contains(n))
                .Take(count).Select(n => id / 10000 * 10000 + n).ToArray();
            Require(ids.Length == count, "练习曲号段没有足够的空位。");
            var (g, v, code) = PracticeOpt.WriteResources(game, stage,
                existing.Select(x => x.GenreId), existing.Select(x => x.AddVersionId), existing.Select(x => x.Version));
            var sound = Directory.CreateDirectory(Path.Combine(stage, "SoundData"));
            for (int i = 0; i < count; i++)
            {
                token.ThrowIfCancellationRequested();
                await Step("encoding", i+1, $"正在生成第 {i+1}/{count} 段…");
                var dir = Directory.CreateDirectory(Path.Combine(stage, "music", $"music{ids[i]:D6}"));
                var part = parts[i]; var key = Slot(ids[i]);
                File.WriteAllText(Path.Combine(dir.FullName, $"{ids[i]:D6}_{level:D2}.ma2"), part.Ma2);
                WriteMusic(xml, ids[i], level, titles[i], part.Notes, g, v, code).Save(Path.Combine(dir.FullName, "Music.xml"));
                using var clip = Crop(reader, part.Start, part.End, part.In, part.Out, token);
                await Task.Run(() => Audio.SavePcmBank(Path.Combine(sound.FullName, $"music{key:D6}.acb"), clip), token);
                if (jacket != null) AssetBundleCreator.CreateMusicJacketAssetBundles(jacket, Path.Combine(stage, "AssetBundleImages"), key);
            }
            // Opt Manager already exposes top-level TXT files as memos. Keep the record with its batch.
            var memo = new StringBuilder()
                .AppendLine("练习曲生成记录")
                .AppendLine($"生成时间：{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}")
                .AppendLine($"源曲：{music.Name}（{assetDir} / #{id} / {new[] { "BASIC", "ADVANCED", "EXPERT", "MASTER", "Re:MASTER" }[level]}）")
                .AppendLine($"生成 Opt：{request.OptName}")
                .AppendLine(FormattableString.Invariant($"前保留 {request.PreBeats:G} 拍，后保留 {request.PostBeats:G} 拍；淡入 {request.FadeInBeats:G} 拍，淡出 {request.FadeOutBeats:G} 拍"))
                .AppendLine();
            for (int i = 0; i < count; i++)
            {
                var part = parts[i];
                memo.AppendLine($"{i + 1:D2}. {titles[i]}（#{ids[i]}，{part.Notes} 音符）")
                    .AppendLine(FormattableString.Invariant($"    谱面：{chart.SecondsAt(bounds[i]):F3}–{chart.SecondsAt(bounds[i + 1]):F3} 秒（tick {bounds[i]}–{bounds[i + 1]}）"))
                    .AppendLine(FormattableString.Invariant($"    原曲音频截取：{part.Start:F3}–{part.End:F3} 秒"));
            }
            File.WriteAllText(Path.Combine(stage, "练习曲生成记录.txt"), memo.ToString());
            await Step("publishing", count, "正在加入曲库…");
            PracticeOpt.CheckName(game, request.OptName);
            var (currentSlots, currentTitles) = PracticeOpt.ReadOccupancy(game, token);
            if (ids.Any(n => currentSlots.Contains(Slot(n))) || titles.Any(t => currentTitles.Contains(t.Normalize(NormalizationForm.FormKC))))
                throw new IOException("编码期间曲号、共享资源编号或曲名已被占用，本批未发布。请重新生成。");
        }, token);
        if (ids.Any(n => settings.GetMusic(n, opt) == null)) throw new IOException($"{opt} 已写入，但曲库未读回全部分段；请检查新包，不要重试。");
        return new(opt, ids, titles);
    }

    private static XElement WriteMusic(XElement source, int id, int level, string title, int count, int genre, int version, int code)
    {
        var x = new XElement(source);
        void Reference(string field, int n, string name)
        {
            var value = new XElement(field, new XElement("id", n), new XElement("str", name));
            if (x.Element(field) is { } original) original.ReplaceWith(value);
            else x.Add(value);
        }
        x.SetElementValue("dataName", $"music{id:D6}"); x.SetElementValue("sortName", $"{source.Element("sortName")?.Value}{id:D6}");
        Require(int.TryParse(x.Element("bpm")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out _), "源曲的显示 BPM 不是整数。");
        Reference("name", id, title); Reference("cueName", Slot(id), title); Reference("movieName", Slot(id), title);
        Reference("genreName", genre, Group); Reference("AddVersion", version, Group); x.SetElementValue("version", code);
        x.SetElementValue("jacketFile", ""); x.SetElementValue("thumbnailName", "");
        foreach (var (note, i) in x.Element("notesData")!.Elements("Notes").Select((n,i) => (n,i)))
        {
            note.Element("file")!.SetElementValue("path", $"{id:D6}_{i:D2}.ma2");
            note.SetElementValue("isEnable", i == level); note.SetElementValue("maxNotes", i == level ? count : 0);
            note.SetElementValue("level", 0); note.SetElementValue("levelDecimal", 0);
        }
        return x;
    }

    private static MemoryStream Crop(WaveFileReader wav, double start, double end, double fadeIn, double fadeOut, CancellationToken token)
    {
        var fmt = wav.WaveFormat; int stride = fmt.BlockAlign, rate = fmt.SampleRate;
        long Frame(double seconds) => Math.Clamp((long)Math.Round(seconds * rate), 0, wav.Length / stride);
        var a = Frame(start); var b = Frame(end); var len = b - a; var lead = Frame(start + fadeIn) - a; var tail = b - Frame(end - fadeOut);
        Require(len > 0, "片段音频为空。");
        wav.Position = a * stride; var data = new byte[8192 * stride]; var dst = new MemoryStream();
        using (var writer = new WaveFileWriter(new IgnoreDisposeStream(dst), fmt))
        {
            for (long i = 0; i < len;)
            {
                token.ThrowIfCancellationRequested(); int n = (int)Math.Min(8192, len - i); wav.ReadExactly(data.AsSpan(0, n * stride));
                for (int j = 0; j < n; j++)
                {
                    long at = i + j;
                    double gain = at < lead ? (double)at / lead : at >= len - tail ? (double)(len - 1 - at) / tail : 1;
                    if (gain == 1) continue;
                    for (int c = 0; c < stride; c += 2)
                    {
                        var sample = data.AsSpan(j * stride + c, 2);
                        BinaryPrimitives.WriteInt16LittleEndian(sample, (short)Math.Round(BinaryPrimitives.ReadInt16LittleEndian(sample) * gain));
                    }
                }
                writer.Write(data, 0, n * stride); i += n;
            }
        }
        dst.Position = 0;
        return dst;
    }
}
