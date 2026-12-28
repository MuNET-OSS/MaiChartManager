using PeNet;

namespace MaiChartManager.Utils;

/// <summary>
/// MelonLoader 代理 DLL 检测结果。
/// </summary>
public readonly record struct MelonLoaderProxySnapshot(
    bool HasVersionDll,
    bool IsVersionDllMultiProxy,
    bool HasWinHttpProxy)
{
    public bool HasAnyProxy => HasWinHttpProxy || HasVersionDll;

    // 同时存在 version.dll 和 winhttp.dll 时仍报 version.dll，以便开启独占全屏时提示切换或清理旧代理。
    public string? ProxyName => HasVersionDll
        ? "version.dll"
        : HasWinHttpProxy
            ? "winhttp.dll"
            : null;

    public bool CanRenameToWinHttp => HasVersionDll && IsVersionDllMultiProxy;
}

/// <summary>
/// 通过 PE 导出表特征识别支持改名为 winhttp.dll 的 MelonLoader 多合一代理 DLL。
/// </summary>
public static class MelonLoaderProxyDetector
{
    // 代理 DLL 通常仅数百 KB，限制解析上限以避免异常超大文件导致高内存分配。
    private const long MaxProxyFileSizeBytes = 32 * 1024 * 1024;

    public static bool IsMelonLoaderMultiProxy(string dllPath)
    {
        try
        {
            using var stream = new FileStream(dllPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (stream.Length is <= 0 or > MaxProxyFileSizeBytes) return false;
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            return IsMelonLoaderMultiProxy(ms.ToArray());
        }
        catch
        {
            return false;
        }
    }

    public static bool IsMelonLoaderMultiProxy(byte[] peBytes)
    {
        if (peBytes.Length == 0) return false;

        try
        {
            var pe = new PeFile(peBytes);
            var exportedFunctions = pe.ExportedFunctions;
            if (exportedFunctions is null) return false;

            var exportNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (var func in exportedFunctions)
            {
                if (!string.IsNullOrEmpty(func.Name))
                {
                    exportNames.Add(func.Name);
                }
            }

            // MelonLoader 0.6+ 的代理 DLL 同时导出了 version / winhttp / winmm 等多组 API 并带有 wait_dll_proxy_init，
            // 据此与系统 DLL 或 BepInEx 等仅代理单一 DLL 的工具区分开。
            var hasWinHttp = exportNames.Contains("WinHttpOpen");
            if (!hasWinHttp) return false;

            return exportNames.Contains("wait_dll_proxy_init")
                || (exportNames.Contains("GetFileVersionInfoW") && exportNames.Contains("PlaySoundW"));
        }
        catch
        {
            return false;
        }
    }

    public static MelonLoaderProxySnapshot Detect(string? gamePath)
    {
        if (string.IsNullOrWhiteSpace(gamePath) || !Directory.Exists(Path.Combine(gamePath, "MelonLoader")))
        {
            return default;
        }

        var versionPath = Path.Combine(gamePath, "version.dll");
        var winHttpPath = Path.Combine(gamePath, "winhttp.dll");

        // version.dll 保留按文件名识别，以兼容旧版单代理 MelonLoader（会被标记为非推荐版本并引导重装）。
        var hasVersionDll = File.Exists(versionPath);
        var isVersionMultiProxy = hasVersionDll && IsMelonLoaderMultiProxy(versionPath);
        // winhttp.dll 必须命中导出表特征，避免把其他工具的代理 DLL 误认成 MelonLoader。
        var hasWinHttpProxy = File.Exists(winHttpPath) && IsMelonLoaderMultiProxy(winHttpPath);

        return new MelonLoaderProxySnapshot(hasVersionDll, isVersionMultiProxy, hasWinHttpProxy);
    }

    /// <summary>
    /// Native Linux MelonLoader bootstrap used by the maimai-linux runtime:
    /// Sinmai.x86_64 + MelonLoader/net35 + the libPreLoad.so preload hook.
    /// It does not use the Windows version.dll/winhttp.dll proxies.
    /// </summary>
    public static bool IsNativeMelonLoaderInstalled(string? gamePath)
    {
        if (!OperatingSystem.IsLinux() || string.IsNullOrWhiteSpace(gamePath)) return false;
        return File.Exists(Path.Combine(gamePath, "Sinmai.x86_64"))
            && File.Exists(Path.Combine(gamePath, "MelonLoader", "net35", "MelonLoader.dll"))
            && File.Exists(Path.Combine(gamePath, "Sinmai_Data", "Plugins", "x86_64", "libPreLoad.so"));
    }

    /// <summary>
    /// Detects a native Linux bootstrap even when installation was interrupted.
    /// This prevents the Windows proxy installer from replacing a partially
    /// installed native MelonLoader tree.
    /// </summary>
    public static bool IsNativeMelonLoaderPresent(string? gamePath)
    {
        if (!OperatingSystem.IsLinux() || string.IsNullOrWhiteSpace(gamePath)) return false;
        return File.Exists(Path.Combine(gamePath, "Sinmai.x86_64"))
            && (File.Exists(Path.Combine(gamePath, "MelonLoader", "net35", "MelonLoader.dll"))
                || File.Exists(Path.Combine(gamePath, "Sinmai_Data", "Plugins", "x86_64", "libPreLoad.so")));
    }
}
