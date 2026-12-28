using MaiChartManager.Utils;

namespace MaiChartManager.Tests.Utils;

public class SinmaiProcessLocatorTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"mcm-sinmai-locator-test-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, true);
        }
    }

    [Fact]
    public void NormalizeDirectoryPath_ResolvesDirectorySymlink()
    {
        if (!OperatingSystem.IsLinux()) return;

        Directory.CreateDirectory(_tempDir);
        var target = Path.Combine(_tempDir, "actual");
        var link = Path.Combine(_tempDir, "alias");
        Directory.CreateDirectory(target);
        Directory.CreateSymbolicLink(link, target);

        Assert.Equal(
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(target)),
            SinmaiProcessLocator.NormalizeDirectoryPath(link));
    }
}
