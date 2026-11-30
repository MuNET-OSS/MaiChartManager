using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace MaiChartManager.Services.ChartSplitting;

internal static class ChartSplitPublisher
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateDirectoryW(string path, IntPtr descriptor);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool MoveFileExW(string source, string target, uint flags);
    [DllImport("libc", SetLastError = true)] private static extern int mkdir(string path, uint mode);
    [DllImport("libc", SetLastError = true)] private static extern int renameat2(int oldAt, string source, int newAt, string destination, uint flags);

    internal static Exception NativeError(int code, bool windows, string message)
    {
        var error = new System.ComponentModel.Win32Exception(code);
        // Windows: ERROR_ACCESS_DENIED, ERROR_WRITE_PROTECT, ERROR_PRIVILEGE_NOT_HELD.
        // POSIX: EPERM, EACCES, EROFS.
        return (windows ? code is 5 or 19 or 1314 : code is 1 or 13 or 30)
            ? new UnauthorizedAccessException(message, error) : new IOException(message, error);
    }

    internal static void Publish(ChartSplitPlan plan, Stream generatedZip, Action recheck, CancellationToken token, ChartSplitWork? work = null)
    {
        var root = Path.GetDirectoryName(plan.Destination)!; ChartSplitCatalog.NoLinks(root);
        if (!plan.CanInstall || !Directory.Exists(root)) throw new SplitConflict("固定 Option 根目录不可安装。");
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux()) throw new InvalidDataException("该平台未验证原子无覆盖安装，请导出 ZIP。");
        // A non-Opt sibling ensures scanners never see a partially generated game pack.
        // Exclusive creation, then writing only new files; never adopt an existing staging directory.
        var stage = Path.Combine(root, ".mcm-stage-" + Guid.NewGuid().ToString("N"));
        work?.Step("unpacking");
        if (!(OperatingSystem.IsWindows() ? CreateDirectoryW(stage, IntPtr.Zero) : mkdir(stage, 448) == 0)) throw NativeError(Marshal.GetLastWin32Error(), OperatingSystem.IsWindows(), "无法新建安装暂存目录。");
        bool moved = false;
        try
        {
            var prefix = plan.OptName + "/";
            using (var zip = new ZipArchive(generatedZip, ZipArchiveMode.Read, leaveOpen: true))
            {
                var count = zip.Entries.Count; int written = 0; work?.Step("unpacking", 0, 0, count);
                foreach (var entry in zip.Entries)
                {
                    token.ThrowIfCancellationRequested();
                    if (!entry.FullName.StartsWith(prefix, StringComparison.Ordinal)) throw new InvalidDataException("生成包前缀不匹配。");
                    var relative = entry.FullName[prefix.Length..];
                    if (relative.Contains('\\') || relative.Contains(':') || relative.Split('/').Any(x => x is "" or "." or "..")) throw new InvalidDataException("生成包包含无效文件名。");
                    var target = Path.Combine(stage, relative); Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    using (var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None)) using (var input = entry.Open()) input.CopyTo(output);
                    work?.Step("unpacking", 0, ++written, count);
                }
            }
            work?.Step("rechecking");
            // Serialize final *catalog* reservations across cooperating app processes (different Opt names can still collide on IDs).
            string key = OperatingSystem.IsWindows() ? root.ToUpperInvariant() : root;
            using var mutex = new Mutex(false, "mcm-opt-publish-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))));
            bool held = false;
            try
            {
                try { held = mutex.WaitOne(TimeSpan.FromSeconds(10)); } catch (AbandonedMutexException) { held = true; }
                if (!held) throw new SplitConflict("其他进程正在安装。请重新预检。");
                token.ThrowIfCancellationRequested(); ChartSplitCatalog.NoLinks(stage); recheck(); token.ThrowIfCancellationRequested();
                // Directory.Move on Unix may replace an existing empty directory. Request NOREPLACE explicitly.
                work?.Step("publishing");
                bool ok = OperatingSystem.IsWindows() ? MoveFileExW(stage, plan.Destination, 0) : renameat2(-100, stage, -100, plan.Destination, 1) == 0;
                if (!ok) { int err = Marshal.GetLastWin32Error(); if (err is 17 or 80 or 183 || Directory.Exists(plan.Destination) || File.Exists(plan.Destination)) throw new SplitConflict("安装目标刚刚被占用，不会覆盖。"); throw NativeError(err, OperatingSystem.IsWindows(), "原子安装未完成。"); }
                moved = true;
            }
            finally { if (held) mutex.ReleaseMutex(); }
        }
        finally { if (!moved && Directory.Exists(stage)) { ChartSplitCatalog.NoLinks(stage); Directory.Delete(stage, true); } }
    }
}
