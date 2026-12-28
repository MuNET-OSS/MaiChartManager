using System.Diagnostics;

namespace MaiChartManager.Utils;

/// <summary>
/// Locates the Sinmai game process on Linux. Wine keeps the .exe suffix in the
/// Linux process name, while the native Unity build is named Sinmai.x86_64.
/// Windows and other platforms keep their existing process discovery logic.
/// </summary>
public static class SinmaiProcessLocator
{
    public static Process[] GetProcesses(string? gamePath = null)
    {
        var found = new Dictionary<int, Process>();
        foreach (var name in (string[])["Sinmai", "sinmai.exe", "Sinmai.exe", "Sinmai.x86_64"])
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
            var processDirectory = GetProcessDirectory(process);
            if (processDirectory is not null &&
                string.Equals(NormalizeDirectoryPath(processDirectory), expectedDirectory, StringComparison.Ordinal))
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

    public static string? GetProcessDirectory(Process process)
    {
        try
        {
            // Native Unity: /proc/<pid>/exe points at Sinmai.x86_64 in the game
            // directory. Wine: MainModule points at the Wine loader, so fall back
            // to the working directory, which is the game Package directory.
            var exe = Directory.ResolveLinkTarget($"/proc/{process.Id}/exe", returnFinalTarget: true)?.FullName;
            if (!string.IsNullOrWhiteSpace(exe)
                && string.Equals(Path.GetFileName(exe), "Sinmai.x86_64", StringComparison.Ordinal))
            {
                return Path.GetDirectoryName(exe);
            }

            return Directory.ResolveLinkTarget($"/proc/{process.Id}/cwd", returnFinalTarget: true)?.FullName;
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
