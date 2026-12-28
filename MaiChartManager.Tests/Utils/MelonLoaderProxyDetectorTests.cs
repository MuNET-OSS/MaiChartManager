using System.IO.Compression;
using MaiChartManager.Utils;

namespace MaiChartManager.Tests.Utils;

public class MelonLoaderProxyDetectorTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"mcm-ml-proxy-test-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, true);
        }
    }

    private static byte[] LoadBundledMelonLoaderProxyBytes()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var zipPath = Path.Combine(dir.FullName, "MaiChartManager", "Resources", "MelonLoader.x64.zip");
            if (File.Exists(zipPath))
            {
                using var stream = File.OpenRead(zipPath);
                using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
                var entry = zip.GetEntry("version.dll");
                Assert.NotNull(entry);
                using var entryStream = entry.Open();
                using var ms = new MemoryStream();
                entryStream.CopyTo(ms);
                return ms.ToArray();
            }

            dir = dir.Parent;
        }

        throw new FileNotFoundException("未能定位 MaiChartManager/Resources/MelonLoader.x64.zip");
    }

    private string CreateGameDir(bool withMelonLoaderDir = true)
    {
        var gameDir = Path.Combine(_tempDir, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(gameDir);
        if (withMelonLoaderDir)
        {
            Directory.CreateDirectory(Path.Combine(gameDir, "MelonLoader"));
        }
        return gameDir;
    }

    [Fact]
    public void IsMelonLoaderMultiProxy_BundledProxy_ReturnsTrue()
    {
        var bytes = LoadBundledMelonLoaderProxyBytes();
        Assert.True(MelonLoaderProxyDetector.IsMelonLoaderMultiProxy(bytes));
    }

    [Fact]
    public void IsMelonLoaderMultiProxy_InvalidOrRegularDll_ReturnsFalse()
    {
        Assert.False(MelonLoaderProxyDetector.IsMelonLoaderMultiProxy([]));
        Assert.False(MelonLoaderProxyDetector.IsMelonLoaderMultiProxy("not a pe file"u8.ToArray()));
        Assert.False(MelonLoaderProxyDetector.IsMelonLoaderMultiProxy(typeof(MelonLoaderProxyDetectorTests).Assembly.Location));
    }

    [Fact]
    public void IsMelonLoaderMultiProxy_OversizedFile_ReturnsFalse()
    {
        Directory.CreateDirectory(_tempDir);
        var path = Path.Combine(_tempDir, "oversized.dll");
        using (var fs = File.Create(path))
        {
            fs.SetLength(33L * 1024 * 1024);
        }

        Assert.False(MelonLoaderProxyDetector.IsMelonLoaderMultiProxy(path));
    }

    [Fact]
    public void Detect_WithoutMelonLoaderDir_ReturnsDefault()
    {
        var gameDir = CreateGameDir(withMelonLoaderDir: false);
        File.WriteAllBytes(Path.Combine(gameDir, "winhttp.dll"), LoadBundledMelonLoaderProxyBytes());

        var result = MelonLoaderProxyDetector.Detect(gameDir);

        Assert.False(result.HasAnyProxy);
        Assert.Null(result.ProxyName);
        Assert.False(result.CanRenameToWinHttp);
    }

    [Fact]
    public void Detect_LegacyVersionDll_KeepsCompatibilityWithoutRename()
    {
        var gameDir = CreateGameDir();
        File.WriteAllBytes(Path.Combine(gameDir, "version.dll"), "legacy"u8.ToArray());

        var result = MelonLoaderProxyDetector.Detect(gameDir);

        Assert.True(result.HasAnyProxy);
        Assert.True(result.HasVersionDll);
        Assert.False(result.IsVersionDllMultiProxy);
        Assert.False(result.HasWinHttpProxy);
        Assert.Equal("version.dll", result.ProxyName);
        Assert.False(result.CanRenameToWinHttp);
    }

    [Fact]
    public void Detect_MultiProxyVersionDll_CanRenameToWinHttp()
    {
        var gameDir = CreateGameDir();
        File.WriteAllBytes(Path.Combine(gameDir, "version.dll"), LoadBundledMelonLoaderProxyBytes());

        var result = MelonLoaderProxyDetector.Detect(gameDir);

        Assert.True(result.HasAnyProxy);
        Assert.True(result.HasVersionDll);
        Assert.True(result.IsVersionDllMultiProxy);
        Assert.False(result.HasWinHttpProxy);
        Assert.Equal("version.dll", result.ProxyName);
        Assert.True(result.CanRenameToWinHttp);
    }

    [Fact]
    public void Detect_MultiProxyWinHttpDll_ReportsWinHttp()
    {
        var gameDir = CreateGameDir();
        File.WriteAllBytes(Path.Combine(gameDir, "winhttp.dll"), LoadBundledMelonLoaderProxyBytes());

        var result = MelonLoaderProxyDetector.Detect(gameDir);

        Assert.True(result.HasAnyProxy);
        Assert.False(result.HasVersionDll);
        Assert.True(result.HasWinHttpProxy);
        Assert.Equal("winhttp.dll", result.ProxyName);
        Assert.False(result.CanRenameToWinHttp);
    }

    [Fact]
    public void Detect_NonMelonLoaderWinHttpDll_ReturnsNotInstalled()
    {
        var gameDir = CreateGameDir();
        File.WriteAllBytes(Path.Combine(gameDir, "winhttp.dll"), "other proxy"u8.ToArray());

        var result = MelonLoaderProxyDetector.Detect(gameDir);

        Assert.False(result.HasAnyProxy);
        Assert.False(result.HasWinHttpProxy);
        Assert.Null(result.ProxyName);
    }

    [Fact]
    public void Detect_BothVersionAndWinHttp_PrefersReportingVersionDll()
    {
        var gameDir = CreateGameDir();
        var bytes = LoadBundledMelonLoaderProxyBytes();
        File.WriteAllBytes(Path.Combine(gameDir, "version.dll"), bytes);
        File.WriteAllBytes(Path.Combine(gameDir, "winhttp.dll"), bytes);

        var result = MelonLoaderProxyDetector.Detect(gameDir);

        Assert.True(result.HasAnyProxy);
        Assert.True(result.HasVersionDll);
        Assert.True(result.HasWinHttpProxy);
        Assert.Equal("version.dll", result.ProxyName);
        Assert.True(result.CanRenameToWinHttp);
    }

    [Fact]
    public void IsNativeMelonLoaderInstalled_RequiresAllBootstrapFiles()
    {
        if (!OperatingSystem.IsLinux()) return;

        var gameDir = CreateGameDir();
        var melonLoaderDll = Path.Combine(gameDir, "MelonLoader", "net35", "MelonLoader.dll");
        var preloadLibrary = Path.Combine(gameDir, "Sinmai_Data", "Plugins", "x86_64", "libPreLoad.so");
        Directory.CreateDirectory(Path.GetDirectoryName(melonLoaderDll)!);
        Directory.CreateDirectory(Path.GetDirectoryName(preloadLibrary)!);
        File.WriteAllBytes(preloadLibrary, []);
        File.WriteAllBytes(Path.Combine(gameDir, "Sinmai.x86_64"), []);

        Assert.False(MelonLoaderProxyDetector.IsNativeMelonLoaderInstalled(gameDir));

        File.WriteAllBytes(melonLoaderDll, []);
        Assert.True(MelonLoaderProxyDetector.IsNativeMelonLoaderInstalled(gameDir));

        File.Delete(melonLoaderDll);
        Assert.False(MelonLoaderProxyDetector.IsNativeMelonLoaderInstalled(gameDir));

        File.WriteAllBytes(melonLoaderDll, []);
        File.Delete(preloadLibrary);
        Assert.False(MelonLoaderProxyDetector.IsNativeMelonLoaderInstalled(gameDir));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void IsNativeMelonLoaderInstalled_EmptyGamePath_ReturnsFalse(string? gamePath)
    {
        Assert.False(MelonLoaderProxyDetector.IsNativeMelonLoaderInstalled(gamePath));
    }

    [Fact]
    public void IsNativeMelonLoaderPresent_DoesNotTreatGameExecutableAloneAsBootstrap()
    {
        if (!OperatingSystem.IsLinux()) return;

        var gameDir = CreateGameDir(withMelonLoaderDir: false);
        File.WriteAllBytes(Path.Combine(gameDir, "Sinmai.x86_64"), []);

        Assert.False(MelonLoaderProxyDetector.IsNativeMelonLoaderPresent(gameDir));

        var preloadLibrary = Path.Combine(gameDir, "Sinmai_Data", "Plugins", "x86_64", "libPreLoad.so");
        Directory.CreateDirectory(Path.GetDirectoryName(preloadLibrary)!);
        File.WriteAllBytes(preloadLibrary, []);

        Assert.True(MelonLoaderProxyDetector.IsNativeMelonLoaderPresent(gameDir));
    }
}
