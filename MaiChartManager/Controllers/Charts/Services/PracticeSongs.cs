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
    public sealed record Request(
        long[] Cuts,
        string OptName,
        string BaseTitle,
        double PreBeats = 2,
        double PostBeats = 2,
        double FadeInBeats = 1,
        double FadeOutBeats = 1,
        string[]? SegmentTitles = null,
        int? GenreId = null,
        int? AddVersionId = null);

    private sealed record Category(
        int GenreId,
        int VersionId,
        int VersionCode,
        string GenreName,
        string VersionName);

    internal sealed record Result(string OptName, int[] Ids, string[] Titles);

    internal sealed record Update(string Stage, int Part, int Parts, string Message);

    private const string Group = PracticeOpt.Group;

    private static void Require(bool condition, string reason)
    {
        if (!condition)
            throw new InvalidDataException(reason);
    }

    private static int Slot(int id) => PracticeOpt.Slot(id);

    internal static (MusicXmlWithABJacket Music, PracticeChart Chart, int Cue) Read(
        StaticSettings settings,
        string assetDir,
        int id,
        int level)
    {
        var validSource = id is > 0 and < 20000
            && level is >= 0 and < 5
            && assetDir.Length == 4
            && StaticSettings.ADirRegex().IsMatch(assetDir);
        Require(validSource, "仅支持普通单人谱面。");

        var music = settings.GetMusic(id, assetDir)
            ?? throw new FileNotFoundException();
        Require(
            music.GenreId != 107
            && music.UtagePlayStyle != 1
            && music.Charts[level].Enable,
            "这张谱面未启用或不是普通单人谱。");

        var name = music.Charts[level].Path;
        var validChartName = !string.IsNullOrEmpty(name)
            && name.IndexOfAny(['/', '\\', ':']) < 0
            && name.EndsWith(".ma2", StringComparison.OrdinalIgnoreCase);
        Require(validChartName, "无效谱面文件名。");

        var file = new FileInfo(Path.Combine(Path.GetDirectoryName(music.FilePath)!, name));
        if (!file.Exists)
            throw new FileNotFoundException();
        Require(file.Length is > 0 and <= 2097152, "谱面为空或太大。");

        if (!AudioConvert.TryResolveAcbAwb([music.CueId, id], out var cue, out _, out _))
            throw new FileNotFoundException();

        return (music, PracticeChart.Parse(File.ReadAllText(file.FullName)), cue);
    }

    private static Category SelectedCategory(
        MusicXml music,
        Request request,
        StaticSettings settings)
    {
        var genreId = request.GenreId ?? music.GenreId;
        var versionId = request.AddVersionId ?? music.AddVersionId;
        var genre = StaticSettings.GenreList.FirstOrDefault(item => item.Id == genreId);
        var version = StaticSettings.VersionList.FirstOrDefault(item => item.Id == versionId);

        if (genre != null && version != null)
            return new(genreId, versionId, music.Version, genre.GenreName, version.GenreName);

        var defaultCategory = GetDefaultCategory(settings);
        if (genreId == defaultCategory.GenreId
            && versionId == defaultCategory.VersionId)
        {
            return new(
                genreId,
                versionId,
                defaultCategory.VersionCode,
                Group,
                Group);
        }

        throw new InvalidDataException("请选择有效的流派和版本分类。");
    }

    private static Category CreateDefaultCategory(
        string gameRoot,
        string? stage,
        StaticSettings settings)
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

    internal static (int GenreId, int VersionId, int VersionCode) GetDefaultCategory(
        StaticSettings settings)
    {
        var category = CreateDefaultCategory(StaticSettings.GamePath, null, settings);
        return (category.GenreId, category.VersionId, category.VersionCode);
    }

    internal static async Task<Result> Generate(
        StaticSettings settings,
        string assetDir,
        int id,
        int level,
        Request request,
        Func<Update, Task>? progress,
        CancellationToken token)
    {
        var game = StaticSettings.GamePath;
        var hasGameData = Path.IsPathFullyQualified(game)
            && File.Exists(Path.Combine(StaticSettings.StreamingAssets, "A000", "DataConfig.xml"));
        Require(hasGameData, "没有确认待写入的游戏曲库。");

        var (music, chart, cue) = Read(settings, assetDir, id, level);
        Require(
            (request.GenreId is null) == (request.AddVersionId is null),
            "流派和版本分类需要同时选择。");
        var selected = request.GenreId is null
            ? null
            : SelectedCategory(music, request, settings);

        var validMargins = new[]
        {
            request.PreBeats,
            request.PostBeats,
            request.FadeInBeats,
            request.FadeOutBeats
        }.All(value => value is >= 0 and <= 32);
        Require(request.Cuts is { Length: > 0 and <= 31 } && validMargins,
            "切点或留音设置不正确。");

        long[] bounds = [0, .. request.Cuts, chart.EndTick];
        var count = bounds.Length - 1;

        Task Step(string stage, int part, string message)
        {
            return progress?.Invoke(new(stage, part, count, message))
                ?? Task.CompletedTask;
        }

        await Step("validating", 0, "检查切点与曲库…");

        var titles = request.SegmentTitles
            ?? Enumerable.Range(1, count)
                .Select(number => $"{request.BaseTitle} [{number:D2}]")
                .ToArray();
        titles = titles.Select(title => title?.Trim() ?? "").ToArray();
        var validTitles = titles.Length == count
            && titles.All(title => title.Length is > 0 and <= 128
                && !title.Any(char.IsControl));
        Require(validTitles, "每段需要有效曲名。");

        var validBpm = int.TryParse(
            music.DisplayBpmText,
            NumberStyles.Integer,
            CultureInfo.InvariantCulture,
            out _);
        Require(validBpm, "源曲的显示 BPM 不是整数。");

        var jacket = music.GetMusicJacketPngData();
        var path = await AudioConvert.GetCachedWavPath(cue)
            ?? throw new FileNotFoundException("没有可读取的源曲音频。");
        using var reader = new WaveFileReader(path);

        var validAudio = reader.WaveFormat.Encoding == WaveFormatEncoding.Pcm
            && reader.WaveFormat.BitsPerSample == 16
            && reader.WaveFormat.Channels is 1 or 2
            && reader.TotalTime.TotalSeconds is > 0 and <= 900;
        Require(validAudio, "仅支持 15 分钟以内的 PCM16 乐曲。");

        var parts = new (double Start, double End, double CountIn, double In, double Out,
            string Ma2, int Notes)[count];
        for (var i = 0; i < count; i++)
        {
            var startTick = bounds[i];
            var endTick = bounds[i + 1];
            Require(
                startTick >= 0
                && endTick <= chart.EndTick
                && startTick < endTick,
                "切点必须递增且位于谱面内。");

            var from = chart.SecondsAt(startTick);
            var to = chart.SecondsAt(endTick);
            var beatIn = 60 / chart.BpmAt(startTick);
            var beatOut = 60 / chart.BpmAt(endTick);
            var start = Math.Max(0, from - request.PreBeats * beatIn);
            var end = Math.Min(reader.TotalTime.TotalSeconds, to + request.PostBeats * beatOut);
            Require(
                from < reader.TotalTime.TotalSeconds && end > start,
                "片段超出乐曲范围。");

            // 游戏按 CLK_DEF 播放倒数。先留出等长静音，再接原曲留音，谱面与音频一起后移。
            var countInTicks = chart.CountInTicks(startTick);
            var countIn = countInTicks * 4.0 / chart.Resolution * beatIn;
            var (ma2, notes) = chart.Slice(
                startTick,
                endTick,
                checked(countInTicks + chart.LeadTicks(startTick, from - start)));
            var fadeIn = Math.Min(from - start, request.FadeInBeats * beatIn);
            var fadeOut = Math.Clamp(end - to, 0, request.FadeOutBeats * beatOut);
            parts[i] = (start, end, countIn, fadeIn, fadeOut, ma2, notes);
        }

        Require(
            parts.Sum(part => part.CountIn + part.End - part.Start) <= 1200,
            "一次生成的音频总长度不得超过 20 分钟。");

        int[] ids = [];
        var opt = await settings.PublishAssetDir(request.OptName, async stage =>
        {
            var (used, names) = PracticeOpt.ReadOccupancy(game, token);
            var uniqueTitles = titles.All(title =>
                names.Add(title.Normalize(NormalizationForm.FormKC)));
            Require(uniqueTitles, "曲名重复或已经存在。");

            used.Add(Slot(id));
            used.Add(Slot(cue));
            ids = Enumerable.Range(PracticeOpt.FirstSlot, PracticeOpt.SlotCount)
                .Where(number => !used.Contains(number))
                .Take(count)
                .Select(number => id / 10000 * 10000 + number)
                .ToArray();
            Require(ids.Length == count, "练习曲号段没有足够的空位。");

            var category = selected is { GenreName: Group, VersionName: Group }
                ? CreateDefaultCategory(game, stage, settings)
                : selected ?? CreateDefaultCategory(game, stage, settings);
            var sound = Directory.CreateDirectory(Path.Combine(stage, "SoundData"));
            for (var i = 0; i < count; i++)
            {
                token.ThrowIfCancellationRequested();
                await Step("encoding", i + 1, $"正在生成第 {i + 1}/{count} 段…");

                var key = Slot(ids[i]);
                var dir = Directory.CreateDirectory(
                    Path.Combine(stage, "music", $"music{ids[i]:D6}"));
                var part = parts[i];
                var chartPath = Path.Combine(dir.FullName, $"{ids[i]:D6}_{level:D2}.ma2");
                File.WriteAllText(chartPath, part.Ma2);

                var musicPath = Path.Combine(dir.FullName, "Music.xml");
                WriteMusic(
                    music.CopyForEdit(musicPath),
                    ids[i],
                    level,
                    titles[i],
                    part.Notes,
                    category);

                using var clip = Crop(reader, part.Start, part.End, part.In, part.Out, token);
                var audioPath = Path.Combine(sound.FullName, $"music{key:D6}.acb");
                await Task.Run(
                    () => Audio.ConvertToMai("clip.wav", audioPath, (float)part.CountIn, clip),
                    token);

                if (jacket != null)
                {
                    var imageDir = Path.Combine(stage, "AssetBundleImages");
                    AssetBundleCreator.CreateMusicJacketAssetBundles(jacket, imageDir, key);
                }

                var memoPath = Path.Combine(dir.FullName, "练习曲生成记录.txt");
                File.WriteAllText(
                    memoPath,
                    BuildMemo(
                        music,
                        assetDir,
                        id,
                        level,
                        request,
                        titles[i],
                        ids[i],
                        part,
                        bounds[i],
                        bounds[i + 1],
                        chart));
            }

            await Step("publishing", count, "正在加入曲库…");
        }, token);

        if (ids.Any(number => settings.GetMusic(number, opt) == null))
            throw new StaticSettings.AssetDirPublishedException(opt);
        return new(opt, ids, titles);
    }

    private static string BuildMemo(
        MusicXml music,
        string assetDir,
        int sourceId,
        int level,
        Request request,
        string title,
        int id,
        (double Start, double End, double CountIn, double In, double Out, string Ma2, int Notes) part,
        long startTick,
        long endTick,
        PracticeChart chart)
    {
        var difficulty = new[] { "BASIC", "ADVANCED", "EXPERT", "MASTER", "Re:MASTER" }[level];
        var margins = string.Format(
            CultureInfo.InvariantCulture,
            "前保留 {0:G} 拍，后保留 {1:G} 拍；淡入 {2:G} 拍，淡出 {3:G} 拍",
            request.PreBeats,
            request.PostBeats,
            request.FadeInBeats,
            request.FadeOutBeats);
        return new StringBuilder()
            .AppendLine("练习曲生成记录")
            .AppendLine($"生成时间：{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}")
            .AppendLine($"源曲：{music.Name}（{assetDir} / #{sourceId} / {difficulty}）")
            .AppendLine($"生成 Opt：{request.OptName}")
            .AppendLine(margins)
            .AppendLine()
            .AppendLine($"曲名：{title}（#{id}，{part.Notes} 音符）")
            .AppendLine(FormattableString.Invariant(
                $"谱面：{chart.SecondsAt(startTick):F3}–{chart.SecondsAt(endTick):F3} 秒（tick {startTick}–{endTick}）"))
            .AppendLine(FormattableString.Invariant(
                $"原曲音频截取：{part.Start:F3}–{part.End:F3} 秒；额外倒数留白：{part.CountIn:F3} 秒"))
            .ToString();
    }

    private static void WriteMusic(
        MusicXml music,
        int id,
        int level,
        string title,
        int count,
        Category category)
    {
        music.Id = id;
        music.SetNameAndSortKey(title, $"{music.SortName}{id:D6}");
        music.SetCategoryReferences(
            category.GenreId,
            category.VersionId,
            category.GenreName,
            category.VersionName);
        music.Version = category.VersionCode;
        music.ClearArtworkReferences();

        for (var i = 0; i < music.Charts.Length; i++)
        {
            var chart = music.Charts[i];
            chart.Path = $"{id:D6}_{i:D2}.ma2";
            chart.Enable = i == level;
            chart.MaxNotes = i == level ? count : 0;
            chart.Level = 0;
            chart.LevelDecimal = 0;
        }

        music.Save();
    }

    private static MemoryStream Crop(
        WaveFileReader wav,
        double start,
        double end,
        double fadeIn,
        double fadeOut,
        CancellationToken token)
    {
        var format = wav.WaveFormat;
        var stride = format.BlockAlign;
        var rate = format.SampleRate;

        long Frame(double seconds)
        {
            return Math.Clamp((long)Math.Round(seconds * rate), 0, wav.Length / stride);
        }

        var startFrame = Frame(start);
        var endFrame = Frame(end);
        var length = endFrame - startFrame;
        var lead = Frame(start + fadeIn) - startFrame;
        var tail = endFrame - Frame(end - fadeOut);
        Require(length > 0, "片段音频为空。");

        wav.Position = startFrame * stride;
        var data = new byte[8192 * stride];
        var destination = new MemoryStream();
        using (var writer = new WaveFileWriter(new IgnoreDisposeStream(destination), format))
        {
            for (long offset = 0; offset < length;)
            {
                token.ThrowIfCancellationRequested();
                var frames = (int)Math.Min(8192, length - offset);
                wav.ReadExactly(data.AsSpan(0, frames * stride));

                for (var frame = 0; frame < frames; frame++)
                {
                    var position = offset + frame;
                    var gain = position < lead
                        ? (double)position / lead
                        : position >= length - tail
                            ? (double)(length - 1 - position) / tail
                            : 1;
                    if (gain == 1)
                        continue;

                    for (var channel = 0; channel < stride; channel += 2)
                    {
                        var sample = data.AsSpan(frame * stride + channel, 2);
                        var value = BinaryPrimitives.ReadInt16LittleEndian(sample);
                        BinaryPrimitives.WriteInt16LittleEndian(
                            sample,
                            (short)Math.Round(value * gain));
                    }
                }

                writer.Write(data, 0, frames * stride);
                offset += frames;
            }
        }

        destination.Position = 0;
        return destination;
    }
}
