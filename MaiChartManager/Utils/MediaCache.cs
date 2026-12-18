namespace MaiChartManager.Utils;

/**
 * 一套对 StaticSettings.tempPath 下的wav、mp4缓存文件进行管理，包括原子化写入、LRU自动清除旧缓存等机制的系统。
 */
public static class MediaCache
{
    public const long MaxTotalBytes = 2L * 1024 * 1024 * 1024; // 当缓存量超时过此值时，就会开始清理掉较旧的缓存。当前值为2GB。

    private static readonly TimeSpan CleanupInterval = TimeSpan.FromDays(1);
    private static readonly TimeSpan AccessRefreshInterval = TimeSpan.FromHours(6);
    private static readonly TimeSpan TempFileRetention = TimeSpan.FromHours(6);
    private static readonly object SyncRoot = new();
    private static bool _cleanupQueued;
    private static DateTime _lastCleanupUtc = DateTime.MinValue;

    private static string[] CacheDirectories =>
    [
        StaticSettings.tempPath,
        Path.Combine(StaticSettings.tempPath, "IntroAudioPreview"),
    ];

    /**
     * 异步触发缓存的尝试清理。
     * 当缓存总大小超过MaxTotalBytes时，旧的缓存就会被清理。
     * 本函数内部是异步的，会立即返回，清理任务在后台进程执行。
     */
    public static void CleanUp(bool isStartup = false)
    {
        lock (SyncRoot)
        {
            var now = DateTime.UtcNow;
            if (_cleanupQueued || now - _lastCleanupUtc < CleanupInterval) return;
            _lastCleanupUtc = now;
            _cleanupQueued = true;
        }

        _ = Task.Run(() =>
        {
            try
            {
                _cleanup(CacheDirectories, MaxTotalBytes, DateTime.UtcNow, isStartup);
            }
            catch (Exception e)
            {
                Console.Error.WriteLine($"清理临时缓存失败: {e}");
            }
            finally
            {
                lock (SyncRoot)
                {
                    _cleanupQueued = false;
                }
            }
        });
    }

    /**
     * 媒体文件的原子化写入
     */
    public static void Write(string destinationPath, Action<string> writeToTemp, bool cleanUpAfterWrite = true)
    {
        var tempPath = CreateTempPath(destinationPath);
        try
        {
            writeToTemp(tempPath);
            File.Move(tempPath, destinationPath, true);
            if (cleanUpAfterWrite) CleanUp();
        }
        finally
        {
            File.Delete(tempPath);
        }
    }

    /**
     * 媒体文件的原子化写入
     */
    public static async Task WriteAsync(string destinationPath, Func<string, Task> writeToTemp, bool cleanUpAfterWrite = true)
    {
        var tempPath = CreateTempPath(destinationPath);
        try
        {
            await writeToTemp(tempPath);
            File.Move(tempPath, destinationPath, true);
            if (cleanUpAfterWrite) CleanUp();
        }
        finally
        {
            File.Delete(tempPath);
        }
    }

    /**
     * 当访问受本缓存系统管理的文件时，可以通过此方法，更新该文件记录在文件系统中的访问时间access time。
     */
    public static void Touch(string path)
    {
        try
        {
            var now = DateTime.UtcNow;
            var lastAccess = File.GetLastAccessTimeUtc(path);
            if (lastAccess <= now && now - lastAccess < AccessRefreshInterval) return;
            File.SetLastAccessTimeUtc(path, now);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // 文件可能正好被清理或替换，下次命中时再更新。
        }
    }

    internal static void _cleanup(IEnumerable<string> cacheDirectories, long maxTotalBytes, DateTime utcNow,
        bool deleteAllTempFiles = false)
    {
        if (maxTotalBytes < 0) throw new ArgumentOutOfRangeException(nameof(maxTotalBytes));

        var pathComparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var files = new List<CacheFile>();
        long totalBytes = 0;

        foreach (var directory in cacheDirectories.Distinct(pathComparer))
        {
            if (!Directory.Exists(directory)) continue;

            string[] paths;
            try
            {
                paths = Directory.GetFiles(directory);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var path in paths)
            {
                try
                {
                    var info = new FileInfo(path);
                    if (!info.Exists) continue;
                    var isMediaFile = info.Extension.Equals(".mp4", StringComparison.OrdinalIgnoreCase)
                                      || info.Extension.Equals(".wav", StringComparison.OrdinalIgnoreCase);
                    if (!isMediaFile) continue;

                    if (info.Name.StartsWith(".tmp.", StringComparison.Ordinal))
                    {
                        if (deleteAllTempFiles || info.LastWriteTimeUtc <= utcNow - TempFileRetention) TryDelete(path);
                        continue;
                    }

                    var lastUsedTimeUtc = info.LastAccessTimeUtc > info.LastWriteTimeUtc
                        ? info.LastAccessTimeUtc
                        : info.LastWriteTimeUtc;
                    files.Add(new CacheFile(path, info.Length, lastUsedTimeUtc));
                    totalBytes += info.Length;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // 单个文件不可读时保留它，继续处理其它缓存。
                }
            }
        }

        if (totalBytes <= maxTotalBytes) return;

        foreach (var file in files.OrderBy(file => file.LastUsedTimeUtc).ThenBy(file => file.Path, pathComparer))
        {
            if (totalBytes <= maxTotalBytes) break;
            if (!TryDelete(file.Path)) continue;
            totalBytes -= file.Length;
        }
    }

    private static string CreateTempPath(string destinationPath)
    {
        var directory = Path.GetDirectoryName(destinationPath)!;
        Directory.CreateDirectory(directory);
        return Path.Combine(directory, $".tmp.{Guid.NewGuid().ToString("N")[..8]}.{Path.GetFileName(destinationPath)}");
    }

    private static bool TryDelete(string path)
    {
        try
        {
            File.Delete(path);
            return !File.Exists(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private sealed record CacheFile(string Path, long Length, DateTime LastUsedTimeUtc);
}
