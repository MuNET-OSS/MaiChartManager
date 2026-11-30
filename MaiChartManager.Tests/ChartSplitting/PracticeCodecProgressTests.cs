using MaiChartManager.Utils;
using NAudio.Wave;
using VGAudio;
using VGAudio.Cli;
namespace MaiChartManager.Tests.ChartSplitting;

public class PracticeCodecProgressTests
{
    [Fact]
    public async Task OverlappingLoopedCueAndPracticeEncodesMatchTheirSerialResults()
    {
        using var wave = new MemoryStream();
        using (var raw = new RawSourceWaveStream(new MemoryStream(new byte[44100 * 2]), new WaveFormat(44100, 16, 1)))
            WaveFileWriter.WriteWavFileToStream(wave, raw);
        var bytes = wave.ToArray();
        byte[] Looped() { using var w = new MemoryStream(bytes); return Audio.ConvertFile(w, FileType.Wave, FileType.Hca, true); }
        byte[] Practice(Action<int, int>? cb = null) { using var w = new MemoryStream(bytes); return PracticeHca.Encode(w, default, cb); }
        var expectedLooped = Looped(); var expectedPractice = Practice();
        using var started = new ManualResetEventSlim(); using var ordinaryStarted = new ManualResetEventSlim();
        var practice = Task.Run(() => Practice((_, _) => { started.Set(); Assert.True(ordinaryStarted.Wait(TimeSpan.FromSeconds(10))); }));
        var ordinary = Task.Run(() => { Assert.True(started.Wait(TimeSpan.FromSeconds(10))); ordinaryStarted.Set(); return Looped(); });
        await Task.WhenAll(practice, ordinary);
        Assert.Equal(expectedPractice, await practice); Assert.Equal(expectedLooped, await ordinary);
    }

    [Fact]
    public void RealFrameCountsAndByteIdenticalAudio()
    {
        using var wav = new MemoryStream();
        var samples = new byte[44100 * 2];
        for (int i = 0; i < samples.Length; i += 2) BitConverter.TryWriteBytes(samples.AsSpan(i), (short)(8000 * Math.Sin(i * .023)));
        using (var raw = new RawSourceWaveStream(new MemoryStream(samples), new WaveFormat(44100, 16, 1))) WaveFileWriter.WriteWavFileToStream(wav, raw);
        wav.Position = 0; var expected = Audio.ConvertFile(wav, FileType.Wave, FileType.Hca, false, 9170825592834449000); wav.Position = 0;
        var reports = new List<(int done, int total)>(); var actual = PracticeHca.Encode(wav, default, (d, t) => reports.Add((d, t)));
        Assert.Equal(expected, actual); Assert.True(reports[0].total > 1); Assert.Equal(0, reports[0].done); Assert.Equal(reports[^1].total, reports[^1].done);
        Assert.All(reports, r => Assert.InRange(r.done, 0, r.total));
    }
}
