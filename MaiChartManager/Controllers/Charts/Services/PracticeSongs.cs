using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using MaiChartManager.Models;
using MaiChartManager.Utils;
using NAudio.Utils;
using NAudio.Wave;

namespace MaiChartManager.Controllers.Charts.Services;

public static class PracticeSongs
{
    public sealed record Request(long[] Cuts, string OptName, string BaseTitle, double PreBeats = 2, double PostBeats = 2, double FadeInBeats = 1, double FadeOutBeats = 1, string[]? SegmentTitles = null, int? GenreId = null, int? AddVersionId = null);
    private sealed record Category(int GenreId, int VersionId, int VersionCode, string GenreName, string VersionName);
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

    private static Category SelectedCategory(MusicXml music, Request request)
    {
        var genreId = request.GenreId ?? music.GenreId;
        var versionId = request.AddVersionId ?? music.AddVersionId;
        var genre = StaticSettings.GenreList.FirstOrDefault(item => item.Id == genreId);
        var version = StaticSettings.VersionList.FirstOrDefault(item => item.Id == versionId);
        Require(genre != null && version != null, "请选择有效的流派和版本分类。");
        return new(genreId, versionId, music.Version, genre.GenreName, version.GenreName);
    }

    private static Category CreateDefaultCategory(string gameRoot, string? stage, StaticSettings settings)
    {
        var music = settings.GetMusicList().ToArray();
        var (genreId, versionId, versionCode) = PracticeOpt.WriteResources(
            gameRoot,
            stage,
            music.Select(item => item.GenreId),
            music.Select(item => item.AddVersionId),
            music.Select(item => item.Version));
        return new(genreId, versionId, versionCode, Group, Group);
    }

    internal static (int GenreId, int VersionId, int VersionCode) GetDefaultCategory(StaticSettings settings)
    {
        var category = CreateDefaultCategory(StaticSettings.GamePath, null, settings);
        return (category.GenreId, category.VersionId, category.VersionCode);
    }

    internal static async Task<Result> Generate(StaticSettings settings, string assetDir, int id, int level, Request request, Func<Update, Task>? progress, CancellationToken token)
    {
        var game = StaticSettings.GamePath;
        Require(Path.IsPathFullyQualified(game) && File.Exists(Path.Combine(StaticSettings.StreamingAssets, "A000", "DataConfig.xml")), "没有确认待写入的游戏曲库。");
        var (music, chart, cue) = Read(settings, assetDir, id, level);
        Require((request.GenreId is null) == (request.AddVersionId is null), "流派和版本分类需要同时选择。");
        var selected = request.GenreId is null ? null : SelectedCategory(music, request);
        Require(request.Cuts is { Length: > 0 and <= 31 } && new[] { request.PreBeats, request.PostBeats, request.FadeInBeats, request.FadeOutBeats }.All(n => n is >= 0 and <= 32), "切点或留音设置不正确。");
        long[] bounds = [0, ..request.Cuts, chart.EndTick];
        var count = bounds.Length - 1;
        Task Step(string stage, int part, string message) => progress?.Invoke(new(stage, part, count, message)) ?? Task.CompletedTask;
        await Step("validating", 0, "检查切点与曲库…");
        string[] titles = request.SegmentTitles ?? Enumerable.Range(1, count).Select(n => $"{request.BaseTitle} [{n:D2}]").ToArray();
        titles = titles.Select(t => t?.Trim() ?? "").ToArray();
        Require(titles.Length == count && titles.All(t => t.Length is > 0 and <= 128 && !t.Any(char.IsControl)), "每段需要有效曲名。");
        Require(int.TryParse(music.DisplayBpmText, NumberStyles.Integer, CultureInfo.InvariantCulture, out _), "源曲的显示 BPM 不是整数。");
        var jacket = music.GetMusicJacketPngData();
        var path = await AudioConvert.GetCachedWavPath(cue) ?? throw new FileNotFoundException("没有可读取的源曲音频。");
        using var reader = new WaveFileReader(path);
        Require(reader.WaveFormat.Encoding == WaveFormatEncoding.Pcm && reader.WaveFormat.BitsPerSample == 16 && reader.WaveFormat.Channels is 1 or 2 && reader.TotalTime.TotalSeconds is > 0 and <= 900, "仅支持 15 分钟以内的 PCM16 乐曲。");
        var parts = new (double Start, double End, double CountIn, double In, double Out, string Ma2, int Notes)[count];
        for (int i = 0; i < count; i++)
        {
            var a = bounds[i]; var b = bounds[i+1];
            Require(a >= 0 && b <= chart.EndTick && a < b, "切点必须递增且位于谱面内。");
            var from = chart.SecondsAt(a); var to = chart.SecondsAt(b);
            var beatIn = 60 / chart.BpmAt(a); var beatOut = 60 / chart.BpmAt(b);
            var start = Math.Max(0, from - request.PreBeats * beatIn);
            var end = Math.Min(reader.TotalTime.TotalSeconds, to + request.PostBeats * beatOut);
            Require(from < reader.TotalTime.TotalSeconds && end > start, "片段超出乐曲范围。");
            // 游戏按 CLK_DEF 播放倒数。先留出等长静音，再接原曲留音，谱面与音频一起后移。
            var countInTicks = chart.CountInTicks(a);
            var countIn = countInTicks * 4.0 / chart.Resolution * beatIn;
            var (ma2, notes) = chart.Slice(a, b, checked(countInTicks + chart.LeadTicks(a, from - start)));
            parts[i] = (start, end, countIn, Math.Min(from - start, request.FadeInBeats * beatIn), Math.Clamp(end - to, 0, request.FadeOutBeats * beatOut), ma2, notes);
        }
        Require(parts.Sum(p => p.CountIn + p.End - p.Start) <= 1200, "一次生成的音频总长度不得超过 20 分钟。");

        int[] ids = [];
        var opt = await settings.PublishPracticeAssetDir(request.OptName, async stage =>
        {
            PracticeOpt.CheckName(game, request.OptName);
            var (used, names) = PracticeOpt.ReadOccupancy(game, token);
            Require(titles.All(t => names.Add(t.Normalize(NormalizationForm.FormKC))), "曲名重复或已经存在。");
            used.Add(Slot(id)); used.Add(Slot(cue));
            ids = Enumerable.Range(PracticeOpt.FirstSlot, PracticeOpt.SlotCount).Where(n => !used.Contains(n))
                .Take(count).Select(n => id / 10000 * 10000 + n).ToArray();
            Require(ids.Length == count, "练习曲号段没有足够的空位。");
            var category = selected ?? CreateDefaultCategory(game, stage, settings);
            var sound = Directory.CreateDirectory(Path.Combine(stage, "SoundData"));
            for (int i = 0; i < count; i++)
            {
                token.ThrowIfCancellationRequested();
                await Step("encoding", i+1, $"正在生成第 {i+1}/{count} 段…");
                var dir = Directory.CreateDirectory(Path.Combine(stage, "music", $"music{ids[i]:D6}"));
                var part = parts[i]; var key = Slot(ids[i]);
                File.WriteAllText(Path.Combine(dir.FullName, $"{ids[i]:D6}_{level:D2}.ma2"), part.Ma2);
                WriteMusic(music.CopyForEdit(Path.Combine(dir.FullName, "Music.xml")), ids[i], level, titles[i], part.Notes, category);
                using var clip = Crop(reader, part.Start, part.End, part.In, part.Out, token);
                await Task.Run(() => Audio.ConvertToMai("clip.wav", Path.Combine(sound.FullName, $"music{key:D6}.acb"), (float)part.CountIn, clip), token);
                if (jacket != null) AssetBundleCreator.CreateMusicJacketAssetBundles(jacket, Path.Combine(stage, "AssetBundleImages"), key);
                File.WriteAllText(
                    Path.Combine(dir.FullName, "练习曲生成记录.txt"),
                    BuildMemo(music, assetDir, id, level, request, titles[i], ids[i], parts[i], bounds[i], bounds[i + 1], chart));
            }
            await Step("publishing", count, "正在加入曲库…");
        }, token);
        if (ids.Any(n => settings.GetMusic(n, opt) == null))
            throw new StaticSettings.AssetDirPublishedException(opt);
        return new(opt, ids, titles);
    }

    private static string BuildMemo(MusicXml music, string assetDir, int sourceId, int level, Request request,
        string title, int id, (double Start, double End, double CountIn, double In, double Out, string Ma2, int Notes) part,
        long startTick, long endTick, PracticeChart chart)
    {
        var difficulty = new[] { "BASIC", "ADVANCED", "EXPERT", "MASTER", "Re:MASTER" }[level];
        return new StringBuilder()
            .AppendLine("练习曲生成记录")
            .AppendLine($"生成时间：{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}")
            .AppendLine($"源曲：{music.Name}（{assetDir} / #{sourceId} / {difficulty}）")
            .AppendLine($"生成 Opt：{request.OptName}")
            .AppendLine(FormattableString.Invariant($"前保留 {request.PreBeats:G} 拍，后保留 {request.PostBeats:G} 拍；淡入 {request.FadeInBeats:G} 拍，淡出 {request.FadeOutBeats:G} 拍"))
            .AppendLine()
            .AppendLine($"曲名：{title}（#{id}，{part.Notes} 音符）")
            .AppendLine(FormattableString.Invariant($"谱面：{chart.SecondsAt(startTick):F3}–{chart.SecondsAt(endTick):F3} 秒（tick {startTick}–{endTick}）"))
            .AppendLine(FormattableString.Invariant($"原曲音频截取：{part.Start:F3}–{part.End:F3} 秒；额外倒数留白：{part.CountIn:F3} 秒"))
            .ToString();
    }

    private static void WriteMusic(MusicXml music, int id, int level, string title, int count, Category category)
    {
        music.Id = id;
        music.SetNameAndSortKey(title, $"{music.SortName}{id:D6}");
        music.SetCategoryReferences(category.GenreId, category.VersionId, category.GenreName, category.VersionName);
        music.Version = category.VersionCode;
        music.ClearArtworkReferences();
        for (int i = 0; i < music.Charts.Length; i++)
        {
            var chart = music.Charts[i];
            chart.Path = $"{id:D6}_{i:D2}.ma2";
            chart.Enable = i == level;
            chart.MaxNotes = i == level ? count : 0;
            chart.Level = chart.LevelDecimal = 0;
        }
        music.Save();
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
