using System.Diagnostics;

namespace MaiChartManager.Utils;

/// <summary>
/// Locates the Sinmai game process on Linux. Wine keeps the .exe suffix in the
/// Linux process name, while the native Unity build is named Sinmai.x86_64.
/// Windows and other platforms keep their existing process discovery logic.
/// </summary>
public static class SinmaiProcessLocator
{
    public static Process[] GetProcesses()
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

        return found.Values.ToArray();
    }

    public static string? GetProcessDirectory(Process process)
    {
        try
        {
            // Native Unity: /proc/<pid>/exe points at Sinmai.x86_64 in the game
            // directory. Wine: MainModule points at the Wine loader, so fall back
            // to the working directory, which is the game Package directory.
            var exe = Directory.ResolveLinkTarget($"/proc/{process.Id}/exe", returnFinalTarget: false)?.FullName;
            if (!string.IsNullOrWhiteSpace(exe)
                && string.Equals(Path.GetFileName(exe), "Sinmai.x86_64", StringComparison.Ordinal))
            {
                return Path.GetDirectoryName(exe);
            }

            return Directory.ResolveLinkTarget($"/proc/{process.Id}/cwd", returnFinalTarget: false)?.FullName;
        }
        catch
        {
            return null;
        }
    }
}
