using System.IO.Compression;
using System.Xml;
using MaiChartManager.Services.ChartSplitting;
using MaiChartManager.Utils;
using NAudio.Wave;

namespace MaiChartManager.Tests.Controllers.Charts;

public class ChartSplitExportTests
{
    private static readonly ChartSplitRequest Request = new([384], 2, 2, 8, 8);

    [Fact]
    public void WindowsClipToActualSourceAndFadesNeverTouchChart()
    {
        Assert.Equal(new SplitWindow(0, 2, .25, .25, .5), ChartSplitExportService.Window(.25, 1.5, 60, 120, 2, Request));
        Assert.Equal(new SplitWindow(1, 4.5, 1, 1, .5), ChartSplitExportService.Window(2, 4, 120, 240, 10, Request));
        Assert.Equal(0, ChartSplitExportService.Window(1, 4, 120, 120, 3.9, Request).FadeOut);
        Assert.Equal(new long[]{0,384,450}, ChartSplitExportService.Boundaries(Request, 450));
        foreach (long[] cuts in new long[][] { [], [0], [450], [10,10], [20,10] })
            Assert.Throws<InvalidDataException>(() => ChartSplitExportService.Boundaries(Request with { Cuts = cuts }, 450));
        Assert.Throws<InvalidDataException>(() => ChartSplitExportService.Boundaries(Request with { PreBeats = double.NaN }, 450));
    }

    [Theory]
    [InlineData("../A000", 1, 3)]
    [InlineData("A000/", 1, 3)]
    [InlineData("A000", -1, 3)]
    [InlineData("A000", 1, 6)]
    public void InvalidRouteKeysAreRejectedBeforeLibraryLookup(string asset, int song, int level)
    {
        Assert.Throws<InvalidDataException>(() => ChartSplitExportService.Resolve(null!, asset, song, level));
    }

    [Fact]
    public void IdAllocatorReservesSourceAndAllSharedSoundSuffixes()
    {
        Assert.Equal(new[]{18004,18005}, ChartSplitExportService.AllocateIds(18000, [8001,18002,108003], 2));
        Assert.Throws<InvalidDataException>(() => ChartSplitExportService.AllocateIds(22, Enumerable.Range(1,9999), 1));
    }

    private static MemoryStream AudioFixture(int seconds, int rate = 16000)
    {
        var bytes = new byte[seconds * rate * 2];
        for (int i = 0; i < bytes.Length; i += 2) { bytes[i] = 0x10; bytes[i + 1] = 0x27; } // 10000
        using var raw = new RawSourceWaveStream(new MemoryStream(bytes), new WaveFormat(rate,16,1));
        var wav = new MemoryStream(); WaveFileWriter.WriteWavFileToStream(wav, raw); wav.Position = 0; return wav;
    }

    [Theory]
    [InlineData(2, false)] [InlineData(4, false)] [InlineData(8, true)]
    public void ReadOnlyBankFallbackKeepsPointerWidthsAndAlternateNames(int width, bool alternate)
    {
        var dir = Directory.CreateTempSubdirectory("mcm-awb-reader-");
        try
        {
            var acbPath = Path.Combine(dir.FullName, "cue.acb");
            var template = Audio.LoadCueTemplate(Path.Combine(AppContext.BaseDirectory, "nopreview.acb"));
            var wrapper = new Xv2CoreLib.ACB.ACB_Wrapper(template);
            using var wav = AudioFixture(1);
            var hca = PracticeHca.Encode(wav, default, null);
            wrapper.Cues[0].AddTrackToCue(hca, true, false, Xv2CoreLib.ACB.EncodeType.HCA);
            wrapper.AcbFile.Save(acbPath);
            var mainBank = Path.ChangeExtension(acbPath, ".awb");
            var expected = Audio.AcbToWav(acbPath);
            var id = Assert.Single(Xv2CoreLib.AFS2.AFS2_File.LoadFromStream(mainBank).Entries).ID;
            File.Delete(mainBank);
            var bank = alternate ? Path.Combine(dir.FullName, "cue_streamfiles.awb") : mainBank;
            // A one-entry AFS2 fixture; a 64-bit pointer table need not contain gigabytes of PCM.
            using (var output = new BinaryWriter(File.Create(bank)))
            {
                output.Write("AFS2"u8); output.Write((byte)1); output.Write((byte)width);
                output.Write((short)2); output.Write(1); output.Write(1); output.Write((ushort)id);
                void Pointer(long n) { if (width == 2) output.Write(checked((ushort)n)); else if(width == 4) output.Write((uint)n); else output.Write(n); }
                var first=18+2*width; Pointer(first); Pointer(first+hca.Length); output.Write(hca);
            }
            var bankOriginal = File.ReadAllBytes(bank);
            using var readOnlyHandle = new FileStream(bank, FileMode.Open, FileAccess.Read, FileShare.Read);
            Assert.Equal(expected, Audio.AcbToWav(acbPath));
            var staged = Audio.LoadReadOnlyCue(acbPath);
            var waveform = staged.GetWaveformsFromCue(staged.Cues[0])[0];
            Assert.Equal(hca, staged.GetAfs2Entry(waveform.AwbId).bytes);
            Assert.Equal(bankOriginal, File.ReadAllBytes(bank));
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void PcmFadeIsAudibleOnlyOutsidePracticeRegion()
    {
        using var source = new WaveFileReader(AudioFixture(2));
        using var slice = ChartSplitExportService.Crop(source, new SplitWindow(.25,1.75,.25,.25,.5), default);
        using var wave = new WaveFileReader(slice);
        Assert.Equal(1.5, wave.TotalTime.TotalSeconds, 6);
        short At(int frame) { wave.Position = frame * 2; var b = new byte[2]; wave.ReadExactly(b); return BitConverter.ToInt16(b); }
        Assert.Equal(0, At(0)); Assert.Equal(5000, At(2000)); Assert.Equal(10000, At(4000));
        Assert.Equal(10000, At(15999)); Assert.Equal(0, At(23999));
    }

    [Fact]
    public void RealOptZipContainsTwoDecodableBanksAndIndependentCharts()
    {
        var chart = Ma2SplitChart.Parse("""
            VERSION 0.00.00 1.03.00
            BPM_DEF 120 120 120 120
            MET_DEF 4 4
            RESOLUTION 384
            CLK_DEF 384
            COMPATIBLE_CODE MA2
            TAP 0 0 0
            TAP 1 0 1
            TAP 1 96 2
            """);
        var xml = new XmlDocument();
        xml.LoadXml("<MusicData><name><id>31</id><str>Original</str></name><cueName><id>31</id><str/></cueName><movieName><id>31</id><str/></movieName><sortName>ORIG</sortName><dataName>music000031</dataName><bpm>120</bpm><rightsInfoName><id>83</id></rightsInfoName><notesData>" + string.Concat(Enumerable.Repeat("<Notes><file><path>old.ma2</path></file><isEnable>true</isEnable><maxNotes>99</maxNotes></Notes>",6)) + "</notesData></MusicData>");
        var original = xml.OuterXml;
        using var source = new WaveFileReader(AudioFixture(4,44100));
        string path;
        using (var payload = ChartSplitExportService.BuildZip(chart,3,Request,[0,384,chart.EndTick],[18000,18001],"A998",null,xml,source,default))
        {
            path = payload.Name;
            using var zip = new ZipArchive(payload, ZipArchiveMode.Read);
            Assert.Equal(8,zip.Entries.Count);
            var scratch = Directory.CreateTempSubdirectory("split-test-");
            try
            {
                for(int i=0;i<2;i++)
                {
                    var music = $"A998/music/music{18000+i:D6}/";
                    var doc = new XmlDocument(); using(var stream = zip.GetEntry(music+"Music.xml")!.Open()) doc.Load(stream);
                    Assert.Equal(1, doc.SelectNodes("//Notes[isEnable='true']")!.Count);
                    Assert.Equal($"{i+1}", doc.SelectSingleNode("//Notes[isEnable='true']/maxNotes")!.InnerText);
                    Assert.Equal("83",doc.SelectSingleNode("//rightsInfoName/id")!.InnerText);
                    using var reader = new StreamReader(zip.GetEntry(music+$"{18000+i:D6}_03.ma2")!.Open());
                    Assert.Equal(i+1,Ma2SplitChart.Parse(reader.ReadToEnd()).Notes.Count);
                    var stem = $"music{8000+i:D6}";
                    foreach(var ext in new[]{".acb",".awb"}) zip.GetEntry($"A998/SoundData/{stem}{ext}")!.ExtractToFile(Path.Combine(scratch.FullName,stem+ext));
                    using var decoded = new WaveFileReader(new MemoryStream(Audio.AcbToWav(Path.Combine(scratch.FullName,stem+".acb"))));
                    Assert.InRange(decoded.TotalTime.TotalSeconds, i == 0 ? 2.95 : 2.45, i == 0 ? 3.05 : 2.56);
                }
            }
            finally { scratch.Delete(true); }
        }
        Assert.False(File.Exists(path)); Assert.Equal(original,xml.OuterXml);
    }
}
