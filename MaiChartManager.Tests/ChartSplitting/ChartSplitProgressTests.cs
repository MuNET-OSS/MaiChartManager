using System.IO.Compression;
using MaiChartManager.Services.ChartSplitting;

namespace MaiChartManager.Tests.ChartSplitting;

public class ChartSplitProgressTests
{
    private static readonly SplitCaller Caller = new("A000", 10123, 3, "127.0.0.1", "");
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public void OnlyMatchingTokenRouteAndCallerCanReadAndReplayNeverOverwritesReceipt()
    {
        var store = new ChartSplitProgressStore(TimeProvider.System); var id = Guid.NewGuid();
        Assert.True(ChartSplitProgressStore.ValidToken(id.ToString("D"), out var parsed)); Assert.Equal(id, parsed);
        Assert.False(ChartSplitProgressStore.ValidToken(Guid.Empty.ToString(), out _));
        Assert.False(ChartSplitProgressStore.ValidToken("../A000", out _));
        Assert.Null(store.Read(id, Caller)); var w = store.TryStart(id, Caller, 3, out var duplicate)!; Assert.False(duplicate);
        w.Step("encoding", 2, 32, 107); var s = store.Read(id, Caller)!; Assert.Equal("encoding", s.Stage); Assert.Equal(32, s.Completed); Assert.Equal(107, s.Total); Assert.Equal(3, s.Parts); Assert.Null(s.Outcome);
        Assert.Null(store.Read(id, Caller with { Level = 2 })); Assert.Null(store.Read(id, Caller with { Address = "::2" })); Assert.Null(store.Read(id, Caller with { Principal = "other" }));
        store.Finish(w, "installed"); Assert.Null(store.TryStart(id, Caller, 4, out duplicate)); Assert.True(duplicate); Assert.Equal("installed", store.Read(id, Caller)!.Outcome);
    }

    [Fact]
    public void RetentionIsBoundedActiveWorkDoesNotExpireAndPollsCannotExtendReceiptLifetime()
    {
        var clock = new Clock(); var store = new ChartSplitProgressStore(clock, 1); var id = Guid.NewGuid(); var work = store.TryStart(id, Caller, 2, out _)!;
        clock.Now += TimeSpan.FromHours(1); Assert.NotNull(store.Read(id, Caller)); Assert.Null(store.TryStart(Guid.NewGuid(), Caller, 2, out _));
        store.Finish(work, "failed", "没有读取或安装权限。"); clock.Now += TimeSpan.FromMinutes(9); Assert.Equal("failed", store.Read(id, Caller)!.Outcome);
        clock.Now += TimeSpan.FromMinutes(1); Assert.Null(store.Read(id, Caller)); Assert.NotNull(store.TryStart(Guid.NewGuid(), Caller, 2, out _));
    }

    [Theory]
    [InlineData(5, true)]
    [InlineData(19, true)]
    [InlineData(1314, true)]
    [InlineData(1, false)]
    [InlineData(13, false)]
    [InlineData(30, false)]
    public void NativePermissionAndReadOnlyErrorsAreNotServerErrors(int errno, bool windows)
        => Assert.IsType<UnauthorizedAccessException>(ChartSplitPublisher.NativeError(errno, windows, "无法创建暂存目录。"));

    [Fact]
    public void RecheckAndPublishAreNotTerminalUntilAtomicRenameReturns()
    {
        var root = Directory.CreateTempSubdirectory("chart-progress-test-");
        try
        {
            var streaming = Path.Combine(root.FullName, "Sinmai_Data", "StreamingAssets");
            var a000 = Directory.CreateDirectory(Path.Combine(streaming, "A000"));
            File.WriteAllText(Path.Combine(a000.FullName, "DataConfig.xml"), "<DataConfig><version><minor>70</minor></version></DataConfig>");
            var dest = Path.Combine(streaming, "A999"); var plan = new ChartSplitPlan("A999", "test", ["one", "two"], 1, 1, [18000, 18001], dest, true, "", [], []);
            var store = new ChartSplitProgressStore(TimeProvider.System); var id = Guid.NewGuid(); var w = store.TryStart(id, Caller, 2, out _)!;
            using var memory = new MemoryStream(); using (var z = new ZipArchive(memory, ZipArchiveMode.Create, true)) { z.CreateEntry("A999/fixture.txt"); }
            memory.Position = 0;
            ChartSplitPublisher.Publish(plan, memory, () => { Assert.False(Directory.Exists(dest)); var status = store.Read(id, Caller)!; Assert.Equal("rechecking", status.Stage); Assert.Null(status.Outcome); }, default, w);
            Assert.True(File.Exists(Path.Combine(dest, "fixture.txt"))); Assert.Equal("publishing", store.Read(id, Caller)!.Stage);
            store.Finish(w, "installed"); Assert.Equal("done", store.Read(id, Caller)!.Stage);
        }
        finally { root.Delete(true); }
    }
}
