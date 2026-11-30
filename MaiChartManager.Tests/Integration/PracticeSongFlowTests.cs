using System.IO.Compression;
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;
using MaiChartManager.Models;
using MaiChartManager.Services.ChartSplitting;
using MaiChartManager.Utils;
using Microsoft.Extensions.Logging.Abstractions;
using NAudio.Wave;
using Xv2CoreLib.ACB;

namespace MaiChartManager.Tests.Integration;

[Collection("Static settings")]
public class PracticeSongFlowTests
{
    private const int SongId = 10123, Difficulty = 3;
    private const long Cut = 384;

    [Fact]
    public void ExportAndInstallTwoBatchesWithoutLosingFractionalTempoOrOverwritingAnExistingPack()
    {
        var temp = Directory.CreateTempSubdirectory("practice-flow-");
        var previous = (StaticSettings.GamePath, StaticSettings.AcbAwb, StaticSettings.AssetBundleJacketMap,
            StaticSettings.PseudoAssetBundleJacketMap, StaticSettings.MovieDataMap);
        var errors = StaticSettings.StartupErrorsList.ToArray();
        try
        {
            // Start without booting mod configuration; invoke the actual scanners on the fixture below.
            StaticSettings.GamePath = "";
            var settings = new StaticSettings(NullLogger<StaticSettings>.Instance, null!);
            StaticSettings.GamePath = temp.FullName;
            StaticSettings.AcbAwb = []; StaticSettings.AssetBundleJacketMap = [];
            StaticSettings.PseudoAssetBundleJacketMap = []; StaticSettings.MovieDataMap = [];
            Assert.Equal(Path.Combine(temp.FullName, "LocalAssets"), StaticSettings.ImageAssetsDir);
            var source = Directory.CreateDirectory(Path.Combine(StaticSettings.StreamingAssets, "A000")).FullName;
            WriteSource(source);
            var original = Snapshot(source);
            settings.ScanMusicList();
            settings.ScanSoundData();
            var (song, chart) = ChartSplitExportService.Resolve(settings, "A000", SongId, Difficulty);
            ChartSplitPlan Plan() => ChartSplitExportService.Plan(settings, song, 2, null, default);
            ChartSplitPlan Install(ChartSplitPlan p) => ChartSplitExportService.Install(settings, song, chart, Difficulty, Confirm(p), default);

            var first = Plan();
            Assert.True(first.CanInstall);
            Assert.Equal(Path.Combine(StaticSettings.StreamingAssets, first.OptName), first.Destination);
            var extracted = Path.Combine(temp.FullName, "export");
            using (var stream = ChartSplitExportService.Export(settings, song, chart, Difficulty, Confirm(first), default))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Read)) zip.ExtractToDirectory(extracted);
            Assert.False(Directory.Exists(first.Destination));
            VerifySongs(Path.Combine(extracted, first.OptName), first, chart);

            Install(first);
            VerifySongs(first.Destination, first, chart);
            var installed = Snapshot(first.Destination);
            Assert.Throws<SplitConflict>(() => Install(first));
            var next = Plan();
            Assert.NotEqual(first.OptName, next.OptName);
            Assert.Empty(first.Ids.Intersect(next.Ids));
            Assert.Equal((first.GenreId, first.VersionId), (next.GenreId, next.VersionId));
            Install(next);
            VerifySongs(next.Destination, next, chart);
            Assert.Equal(installed, Snapshot(first.Destination));
            Assert.Equal(original, Snapshot(source));
            Assert.False(Directory.Exists(Path.Combine(temp.FullName, "option")));
        }
        finally
        {
            (StaticSettings.GamePath, StaticSettings.AcbAwb, StaticSettings.AssetBundleJacketMap,
                StaticSettings.PseudoAssetBundleJacketMap, StaticSettings.MovieDataMap) = previous;
            StaticSettings.StartupErrorsList.Clear(); StaticSettings.StartupErrorsList.AddRange(errors);
            temp.Delete(true);
        }
    }

    private static ChartSplitRequest Confirm(ChartSplitPlan p) => new([Cut], 0, 0, 0, 0, p.OptName,
        p.BaseTitle, p.SegmentTitles, p.GenreId, p.VersionId, p.Ids, p.Destination);

    private static void WriteSource(string source)
    {
        File.WriteAllText(Path.Combine(source, "DataConfig.xml"), "<DataConfig><version><minor>1</minor></version></DataConfig>");
        var music = MusicXml.CreateNew(SongId, StaticSettings.GamePath, "A000");
        var xml = XElement.Load(music.FilePath);
        xml.Element("name")!.SetElementValue("str", "Fixture");
        xml.SetElementValue("bpm", 120);
        var notes = xml.Element("notesData")!.Elements("Notes").ElementAt(Difficulty);
        notes.SetElementValue("isEnable", "true"); notes.SetElementValue("musicLevelID", 19);
        notes.SetElementValue("level", 13); notes.SetElementValue("levelDecimal", 4);
        xml.Save(music.FilePath);
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(music.FilePath)!, music.Charts[Difficulty].Path), """
            VERSION 0.00.00 1.03.00
            BPM_DEF 120 120 120 83.75
            MET_DEF 4 4
            RESOLUTION 384
            CLK_DEF 384
            COMPATIBLE_CODE MA2
            BPM 0 0 120
            BPM 1 0 83.75
            TAP 0 0 0
            TAP 1 0 1
            TAP 1 48 2
            """);

        // No jacket (thus no game bundle template), ffmpeg or external game resources.
        const int rate = 44100;
        var pcm = new byte[rate * 4 * sizeof(short)];
        for (int i = 0; i < pcm.Length; i += 2) BitConverter.TryWriteBytes(pcm.AsSpan(i), (short)(8000 * Math.Sin(i * .02)));
        using var raw = new RawSourceWaveStream(new MemoryStream(pcm), new WaveFormat(rate, 16, 1));
        using var wav = new MemoryStream();
        WaveFileWriter.WriteWavFileToStream(wav, raw); wav.Position = 0;
        var bank = new ACB_Wrapper(ACB_File.Load(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "nopreview.acb")), null));
        bank.Cues[0].AddTrackToCue(PracticeHca.Encode(wav, default, null), true, false, EncodeType.HCA);
        var sound = Directory.CreateDirectory(Path.Combine(source, "SoundData")).FullName;
        bank.AcbFile.Save(Path.Combine(sound, $"music{SongId % 10000:D6}.acb"));
    }

    private static void VerifySongs(string pack, ChartSplitPlan plan, Ma2SplitChart source)
    {
        for (int i = 0; i < 2; i++)
        {
            int id = plan.Ids[i];
            var dir = Path.Combine(pack, "music", $"music{id:D6}");
            var music = XElement.Load(Path.Combine(dir, "Music.xml"));
            Assert.Equal(120, XmlConvert.ToInt32(music.Element("bpm")!.Value)); // game XML contract, not MA2 tempo
            Assert.Equal(plan.SegmentTitles[i], (string?)music.Element("name")!.Element("str"));
            Assert.Equal(plan.GenreId, (int)music.Element("genreName")!.Element("id")!);
            Assert.Equal(plan.VersionId, (int)music.Element("AddVersion")!.Element("id")!);
            var enabled = Assert.Single(music.Element("notesData")!.Elements("Notes").Where(n => (bool)n.Element("isEnable")!));
            Assert.Equal(19, (int)enabled.Element("musicLevelID")!);
            Assert.Equal((0, 0), ((int)enabled.Element("level")!, (int)enabled.Element("levelDecimal")!));
            var chart = Ma2SplitChart.Parse(File.ReadAllText(Path.Combine(dir, enabled.Element("file")!.Element("path")!.Value)));
            Assert.Equal(i == 0 ? 120 : 83.75, chart.Tempos[0].Bpm);
            Assert.Equal(i + 1, chart.Notes.Count);
            int cue = (int)music.Element("cueName")!.Element("id")!;
            Assert.Equal(id % 10000, cue);
            var acb = Path.Combine(pack, "SoundData", $"music{cue:D6}.acb");
            using var decoded = new WaveFileReader(new MemoryStream(Audio.AcbToWav(acb)));
            var seconds = i == 0 ? source.SecondsAt(Cut) : source.SecondsAt(source.EndTick) - source.SecondsAt(Cut);
            Assert.InRange(decoded.TotalTime.TotalSeconds, seconds - .05, seconds + .05);
        }
    }

    private static string[] Snapshot(string root) => Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
        .Select(f => $"{Path.GetRelativePath(root, f)}:{Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f)))}")
        .Order(StringComparer.Ordinal).ToArray();
}
