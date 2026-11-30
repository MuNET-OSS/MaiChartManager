using System.Diagnostics;
using VGAudio;
using VGAudio.Codecs.CriHca;
using VGAudio.Containers.Hca;
using VGAudio.Containers.Wave;

namespace MaiChartManager.Utils;

/// <summary>Use the same PCM reader and HCA writer/key as the normal no-loop bank export,
/// but supply the encoder's own frame counter rather than estimating from elapsed time.</summary>
internal static class PracticeHca
{
    internal static byte[] Encode(MemoryStream wav, CancellationToken token, Action<int,int>? progress)
    {
        token.ThrowIfCancellationRequested();
        var audio = new WaveReader().ReadWithConfig(wav).Audio;
        var config = new HcaConfiguration { EncryptionKey = new CriHcaKey(9170825592834449000UL), Progress = new Frames(token,progress) };
        return Audio.WithHcaLoop(false, () => {
            token.ThrowIfCancellationRequested();
            using var output = new MemoryStream();
            new HcaWriter().WriteToStream(audio,output,config);
            token.ThrowIfCancellationRequested();
            return output.ToArray();
        });
    }

    private sealed class Frames(CancellationToken token, Action<int,int>? report) : IProgressReport
    {
        private int done,total;
        private long last;
        public void SetTotal(int value) { total=value; done=0; last=Stopwatch.GetTimestamp(); report?.Invoke(0,total); }
        public void Report(int value) { done=value; Publish(); }
        public void ReportAdd(int value) { done+=value; Publish(); }
        private void Publish() {
            token.ThrowIfCancellationRequested();
            if (report is null || total<=0) return;
            var now=Stopwatch.GetTimestamp();
            if (done<total && Stopwatch.GetElapsedTime(last,now).TotalMilliseconds<120) return;
            last=now; report(Math.Clamp(done,0,total),total);
        }
        public void LogMessage(string message) { }
    }
}
