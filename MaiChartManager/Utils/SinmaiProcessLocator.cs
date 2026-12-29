using System.Diagnostics;

namespace MaiChartManager.Utils;

/// <summary>
/// Locates the Sinmai game process and normalizes its directory across platforms.
/// Upstream already detects Wine's Sinmai process; Linux additionally recognizes
/// the native Unity executable named Sinmai.x86_64.
/// </summary>
public static class SinmaiProcessLocator
{
    private static readonly string[] ProcessNames = OperatingSystem.IsLinux()
        ? ["Sinmai", "Sinmai.x86_64"]
        : ["Sinmai"];

#if WINDOWS
    private static readonly StringComparison PathComparison = StringComparison.OrdinalIgnoreCase;
#else
    private static readonly StringComparison PathComparison = StringComparison.Ordinal;
#endif

    public static Process[] GetProcesses(string? gamePath = null)
    {
        var found = new Dictionary<int, Process>();
        foreach (var name in ProcessNames)
        {
            Process[] candidates;
            try
            {
                candidates = Process.GetProcessesByName(name);
            }
            catch
            {
                continue;
            }

            foreach (var process in candidates)
            {
                if (!found.TryAdd(process.Id, process))
                {
                    process.Dispose();
                }
            }
        }

        if (string.IsNullOrWhiteSpace(gamePath))
        {
            return found.Values.ToArray();
        }

        var expectedDirectory = NormalizeDirectoryPath(gamePath);
        var matching = new List<Process>();
        foreach (var process in found.Values)
        {
            var processDirectory = GetNormalizedProcessDirectory(process);
            if (processDirectory is not null &&
                string.Equals(processDirectory, expectedDirectory, PathComparison))
            {
                matching.Add(process);
            }
            else
            {
                process.Dispose();
            }
        }

        return matching.ToArray();
    }

    public static (bool Running, int? Pid, bool? PathMatches) GetStatus(string? gamePath)
    {
        var processes = GetProcesses();
        try
        {
            if (processes.Length == 0)
                return (false, null, null);

            string? normalizedGamePath = null;
            if (!string.IsNullOrWhiteSpace(gamePath))
            {
                normalizedGamePath = NormalizeDirectoryPath(gamePath);
            }

            (bool Running, int? Pid, bool? PathMatches)? unknownCandidate = null;
            (bool Running, int? Pid, bool? PathMatches)? firstMismatch = null;

            foreach (var proc in processes)
            {
                int? pid = null;
                bool? pathMatches = null;

                try
                {
                    pid = proc.Id;
                }
                catch
                {
                    // 进程恰好退出
                }

                if (normalizedGamePath != null)
                {
                    try
                    {
                        var procDir = GetNormalizedProcessDirectory(proc);
                        if (!string.IsNullOrWhiteSpace(procDir))
                        {
                            pathMatches = string.Equals(procDir, normalizedGamePath, PathComparison);
                        }
                    }
                    catch
                    {
                        // 权限不足或进程已退出时，将路径标记为未知
                        pathMatches = null;
                    }
                }

                if (pathMatches == true)
                    return (true, pid, true);

                if (pathMatches == null)
                    unknownCandidate ??= (true, pid, null);
                else
                    firstMismatch ??= (true, pid, false);
            }

            // 存在多个 Sinmai 实例时优先返回匹配当前目录的进程，其次无法读取路径的进程，避免误报目录不匹配
            return unknownCandidate ?? firstMismatch ?? (true, null, null);
        }
        finally
        {
            foreach (var p in processes)
            {
                p.Dispose();
            }
        }
    }

    public static string? GetNormalizedProcessDirectory(Process process)
    {
        var directory = GetProcessDirectory(process);
        return string.IsNullOrWhiteSpace(directory) ? null : NormalizeDirectoryPath(directory);
    }

    public static string? GetProcessDirectory(Process process)
    {
        try
        {
            if (OperatingSystem.IsLinux())
            {
                // 原生 Unity 可执行文件通过 /proc/<pid>/exe 指向游戏目录。
                // Wine 的 MainModule 指向 Wine loader，因此回退到进程工作目录（游戏 Package）。
                var exe = Directory.ResolveLinkTarget($"/proc/{process.Id}/exe", returnFinalTarget: true)?.FullName;
                if (!string.IsNullOrWhiteSpace(exe)
                    && string.Equals(Path.GetFileName(exe), "Sinmai.x86_64", StringComparison.Ordinal))
                {
                    return Path.GetDirectoryName(exe);
                }

                var cwd = Directory.ResolveLinkTarget($"/proc/{process.Id}/cwd", returnFinalTarget: true)?.FullName;
                if (!string.IsNullOrWhiteSpace(cwd))
                {
                    return cwd;
                }
            }

            var exePath = process.MainModule?.FileName;
            return string.IsNullOrWhiteSpace(exePath) ? null : Path.GetDirectoryName(exePath);
        }
        catch
        {
            return null;
        }
    }

    public static string NormalizeDirectoryPath(string path)
    {
        var fullPath = Path.GetFullPath(path);
        try
        {
            var resolved = new DirectoryInfo(fullPath).ResolveLinkTarget(returnFinalTarget: true)?.FullName;
            if (!string.IsNullOrWhiteSpace(resolved)) fullPath = resolved;
        }
        catch
        {
            // Keep lexical normalization for paths that do not exist yet.
        }

        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(fullPath));
    }
}
