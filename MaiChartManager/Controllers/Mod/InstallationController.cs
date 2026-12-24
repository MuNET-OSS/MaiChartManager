using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using MaiChartManager.Platform;
using MaiChartManager.Utils;
using Microsoft.AspNetCore.Mvc;

namespace MaiChartManager.Controllers.Mod;

[ApiController]
[Route("MaiChartManagerServlet/[action]Api")]
public class InstallationController(StaticSettings settings, ILogger<InstallationController> logger, MuModService muModService) : ControllerBase
{
    private const string RecommendedMelonLoaderVersion = "0.6.4";
    private static readonly object MelonLoaderLock = new();
    private static string judgeDisplay4BPath = Path.Combine(StaticSettings.exeDir, "Resources", "JudgeDisplay4B");

    [NonAction]
    private static void EnsureGamePathConfigured()
    {
        if (string.IsNullOrWhiteSpace(StaticSettings.GamePath))
        {
            throw new InvalidOperationException("未配置游戏目录");
        }
    }

    [NonAction]
    private static bool IsMelonInstalledCore()
    {
        return MelonLoaderProxyDetector.Detect(StaticSettings.GamePath).HasAnyProxy;
    }

    [HttpGet]
    public bool IsMelonInstalled()
    {
        lock (MelonLoaderLock)
        {
            return IsMelonInstalledCore();
        }
    }

    [NonAction]
    private (bool Installed, string? Version, bool IsRecommended, string? ProxyName, bool CanRenameToWinHttp) GetMelonLoaderSnapshot()
    {
        lock (MelonLoaderLock)
        {
            var proxy = MelonLoaderProxyDetector.Detect(StaticSettings.GamePath);
            if (!proxy.HasAnyProxy) return (false, null, false, null, false);

            var dllPath = System.IO.File.Exists(ModPaths.MelonLoaderDllPath)
                ? ModPaths.MelonLoaderDllPath
                : System.IO.File.Exists(ModPaths.MelonLoaderLegacyDllPath)
                    ? ModPaths.MelonLoaderLegacyDllPath
                    : null;
            if (dllPath is null) return (true, null, false, proxy.ProxyName, proxy.CanRenameToWinHttp);

            try
            {
                var info = FileVersionInfo.GetVersionInfo(dllPath);
                // Linux 上 .NET 的 FileVersionInfo 会把 MelonLoader 的 ProductVersion 读成四段 "0.6.4.0"，
                // 而 FileVersion 在双平台均为 "0.6.4"，因此优先取 FileVersion 保持比对一致。
                var version = (!string.IsNullOrWhiteSpace(info.FileVersion) ? info.FileVersion : info.ProductVersion)?.Trim();
                var isRecommended = dllPath == ModPaths.MelonLoaderDllPath
                    && string.Equals(version, RecommendedMelonLoaderVersion, StringComparison.Ordinal)
                    && info.ProductVersion?.Contains('-') != true;
                return (true, version, isRecommended, proxy.ProxyName, proxy.CanRenameToWinHttp);
            }
            catch (Exception e)
            {
                logger.LogWarning(e, "读取 MelonLoader 版本失败：{Path}", dllPath);
                return (true, null, false, proxy.ProxyName, proxy.CanRenameToWinHttp);
            }
        }
    }

    [HttpGet]
    public bool IsAquaMaiInstalled()
    {
        return System.IO.File.Exists(ModPaths.AquaMaiDllInstalledPath);
    }

    public record GameModInfo(
        bool MelonLoaderInstalled,
        string? MelonLoaderVersion,
        bool IsMelonLoaderRecommendedVersion,
        string? MelonLoaderProxy,
        bool CanRenameMelonLoaderToWinHttp,
        bool AquaMaiInstalled,
        string AquaMaiVersion,
        bool IsJudgeDisplay4BInstalled,
        bool IsHidConflictExist,
        AquaMaiSignatureV2.VerifyResult? Signature,
        bool IsAdxHidIoModAbsent,
        bool IsMmlLegacyLibsInstalled,
        bool MuModInstalled,
        string? MuModVersion,
        string? MuModChannel,
        string? MuModCacheVersion,
        bool IsBothModsPresent
    );

    [HttpGet]
    public GameModInfo GetGameModInfo()
    {
        var aquaMaiInstalled = IsAquaMaiInstalled();
        var aquaMaiVersion = "N/A";
        if (aquaMaiInstalled)
        {
            aquaMaiVersion = FileVersionInfo.GetVersionInfo(ModPaths.AquaMaiDllInstalledPath).ProductVersion ?? "N/A";
        }

        var muModInstalled = muModService.IsMuModInstalled();

        AquaMaiSignatureV2.VerifyResult? sig = null;
        if (aquaMaiInstalled)
        {
            sig = AquaMaiSignatureV2.VerifySignature(System.IO.File.ReadAllBytes(ModPaths.AquaMaiDllInstalledPath));
        }
        else if (muModInstalled)
        {
            sig = AquaMaiSignatureV2.VerifySignature(System.IO.File.ReadAllBytes(ModPaths.MuModDllInstalledPath));
        }
        var muModVersion = muModInstalled ? muModService.GetMuModVersion() : null;
        string? muModChannel = null;
        string? muModCacheVersion = null;
        if (muModInstalled)
        {
            try { muModChannel = muModService.ReadConfig().Channel; } catch { }
            muModCacheVersion = muModService.GetCacheInfo();
        }

        var (melonLoaderInstalled, melonLoaderVersion, isMelonLoaderRecommendedVersion, melonLoaderProxy, canRenameMelonLoaderToWinHttp) = GetMelonLoaderSnapshot();

        return new GameModInfo(
            melonLoaderInstalled,
            melonLoaderVersion,
            isMelonLoaderRecommendedVersion,
            melonLoaderProxy,
            canRenameMelonLoaderToWinHttp,
            aquaMaiInstalled,
            aquaMaiVersion,
            GetIsJudgeDisplay4BInstalled(),
            GetIsHidConflictExist(),
            sig,
            GetIsAdxHidIoModAbsent(),
            GetIsMmlLegacyLibsInstalled(),
            muModInstalled,
            muModVersion,
            muModChannel,
            muModCacheVersion,
            aquaMaiInstalled && muModInstalled
        );
    }

    [NonAction]
    private static bool GetIsJudgeDisplay4BInstalled()
    {
        if (!Directory.Exists(StaticSettings.SkinAssetsDir)) return false;

        var filesShouldBeInstalled = Directory.EnumerateFiles(judgeDisplay4BPath);
        return filesShouldBeInstalled.Select(file => Path.Combine(StaticSettings.SkinAssetsDir, Path.GetFileName(file))).All(System.IO.File.Exists);
    }

    #region ADX HID 冲突检测和删除

    private static readonly string[] HidModPaths = [Path.Combine("Mods", "Mai2InputMod.dll"), Path.Combine("Mods", "hid_input_lib.dll"), "hid_input_lib.dll", "mai2io.dll"];

    [NonAction]
    private static bool GetIsHidConflictExist()
    {
        foreach (var mod in HidModPaths)
        {
            if (System.IO.File.Exists(Path.Combine(StaticSettings.GamePath, mod)))
            {
                return true;
            }
        }

        return false;
    }

    [HttpPost]
    public void DeleteHidConflict()
    {
        foreach (var mod in HidModPaths)
        {
            if (System.IO.File.Exists(Path.Combine(StaticSettings.GamePath, mod)))
            {
                PlatformFile.DeleteFile(Path.Combine(StaticSettings.GamePath, mod));
            }
        }
    }

    #endregion

    [NonAction]
    private static bool GetIsAdxHidIoModAbsent()
    {
        return !System.IO.File.Exists(Path.Combine(StaticSettings.GamePath, "Mods", "ADXHIDIOMod.dll"));
    }

    [NonAction]
    private static bool GetIsMmlLegacyLibsInstalled()
    {
        if (!System.IO.File.Exists(Path.Combine(StaticSettings.GamePath, "Sinmai_Data", "Plugins", "hidapi.dll")))
        {
            return false;
        }
        if (!System.IO.File.Exists(Path.Combine(StaticSettings.GamePath, "Sinmai_Data", "Plugins", "libadxhid.dll")))
        {
            return false;
        }

        return true;
    }

    private static void CopyFile(string src, string dest)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        using var read = System.IO.File.OpenRead(src);
        using var write = System.IO.File.Open(dest, FileMode.Create);
        read.CopyTo(write);
    }

    public record InstallMmlLibsDto(bool UseLegacy);

    [HttpPost]
    public void InstallMmlLibs([FromBody] InstallMmlLibsDto req)
    {
        var isMaimollerLegacyModeEnabled = req.UseLegacy;
        if (System.IO.File.Exists(Path.Combine(StaticSettings.GamePath, "Mods", "ADXHIDIOMod.dll")))
        {
            System.IO.File.Delete(Path.Combine(StaticSettings.GamePath, "Mods", "ADXHIDIOMod.dll"));
        }
        if (!isMaimollerLegacyModeEnabled || GetIsMmlLegacyLibsInstalled()) return;
        if (!System.IO.File.Exists(Path.Combine(StaticSettings.GamePath, "Sinmai_Data", "Plugins", "hidapi.dll")))
        {
            CopyFile(Path.Combine(StaticSettings.exeDir, @"hidapi.dll"), Path.Combine(StaticSettings.GamePath, "Sinmai_Data", "Plugins", "hidapi.dll"));
        }
        if (!System.IO.File.Exists(Path.Combine(StaticSettings.GamePath, "Sinmai_Data", "Plugins", "libadxhid.dll")))
        {
            CopyFile(Path.Combine(StaticSettings.exeDir, @"libadxhid.dll"), Path.Combine(StaticSettings.GamePath, "Sinmai_Data", "Plugins", "libadxhid.dll"));
        }
    }

    [HttpPost]
    public void InstallJudgeDisplay4B()
    {
        Directory.CreateDirectory(StaticSettings.SkinAssetsDir);

        foreach (var file in Directory.EnumerateFiles(judgeDisplay4BPath))
        {
            CopyFile(file, Path.Combine(StaticSettings.SkinAssetsDir, Path.GetFileName(file)));
        }
    }

    [NonAction]
    private static void EnsureWinHttpPathAvailableForMelonLoader()
    {
        if (System.IO.File.Exists(ModPaths.MelonLoaderWinHttpDllPath)
            && !MelonLoaderProxyDetector.IsMelonLoaderMultiProxy(ModPaths.MelonLoaderWinHttpDllPath))
        {
            throw new InvalidOperationException("游戏目录已存在非 MelonLoader 的 winhttp.dll，无法覆盖");
        }
    }

    [NonAction]
    private static void ExtractMelonLoaderTo(string targetDir)
    {
        var zipPath = Path.Combine(StaticSettings.exeDir, "MelonLoader.x64.zip");
        if (!System.IO.File.Exists(zipPath))
        {
            throw new FileNotFoundException("未找到 MelonLoader 安装包", zipPath);
        }

        using var s = System.IO.File.OpenRead(zipPath);
        using var zip = new ZipArchive(s, ZipArchiveMode.Read);
        foreach (var entry in zip.Entries)
        {
            if (entry.Name == "NOTICE.txt" || string.IsNullOrEmpty(entry.Name))
                continue;

            // 默认使用 winhttp.dll 代理，避免开启独占全屏/禁用全屏优化时被系统抢占 version.dll 导致 Mod 不加载。
            var relativePath = entry.FullName.Equals("version.dll", StringComparison.OrdinalIgnoreCase)
                ? "winhttp.dll"
                : entry.FullName;
            var destPath = Path.Combine(targetDir, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
            entry.ExtractToFile(destPath, true);
        }
    }

    [HttpPost]
    public void InstallMelonLoader()
    {
        lock (MelonLoaderLock)
        {
            EnsureGamePathConfigured();
            if (IsMelonInstalledCore())
            {
                logger.LogInformation("MelonLoader 已安装，跳过。");
                return;
            }

            EnsureWinHttpPathAvailableForMelonLoader();
            ExtractMelonLoaderTo(StaticSettings.GamePath);
        }
    }

    [HttpPost]
    public void ReinstallMelonLoader()
    {
        lock (MelonLoaderLock)
        {
            EnsureGamePathConfigured();
            EnsureWinHttpPathAvailableForMelonLoader();

            // 同盘暂存目录：先完整解压校验 ZIP，再删除旧安装并移入，避免包缺失或损坏时误删旧安装
            var stagingDir = Path.Combine(StaticSettings.GamePath, $".melonloader-reinstall-{Guid.NewGuid():N}");
            try
            {
                ExtractMelonLoaderTo(stagingDir);

                // 先删 DLL 再删目录：若游戏正在运行占用 DLL，可在删除 MelonLoader 目录前尽早失败
                if (System.IO.File.Exists(ModPaths.MelonLoaderVersionDllPath))
                {
                    System.IO.File.Delete(ModPaths.MelonLoaderVersionDllPath);
                }
                if (System.IO.File.Exists(ModPaths.MelonLoaderWinHttpDllPath)
                    && MelonLoaderProxyDetector.IsMelonLoaderMultiProxy(ModPaths.MelonLoaderWinHttpDllPath))
                {
                    System.IO.File.Delete(ModPaths.MelonLoaderWinHttpDllPath);
                }
                if (System.IO.File.Exists(ModPaths.MelonLoaderDobbyDllPath))
                {
                    System.IO.File.Delete(ModPaths.MelonLoaderDobbyDllPath);
                }
                if (Directory.Exists(ModPaths.MelonLoaderDirPath))
                {
                    Directory.Delete(ModPaths.MelonLoaderDirPath, true);
                }

                foreach (var dir in Directory.EnumerateDirectories(stagingDir))
                {
                    Directory.Move(dir, Path.Combine(StaticSettings.GamePath, Path.GetFileName(dir)));
                }
                foreach (var file in Directory.EnumerateFiles(stagingDir))
                {
                    System.IO.File.Move(file, Path.Combine(StaticSettings.GamePath, Path.GetFileName(file)), true);
                }
            }
            finally
            {
                if (Directory.Exists(stagingDir))
                {
                    try
                    {
                        Directory.Delete(stagingDir, true);
                    }
                    catch (Exception e)
                    {
                        logger.LogWarning(e, "清理 MelonLoader 暂存目录失败：{Path}", stagingDir);
                    }
                }
            }
        }
    }

    [HttpPost]
    public void RenameMelonLoaderToWinHttp()
    {
        lock (MelonLoaderLock)
        {
            EnsureGamePathConfigured();

            if (!System.IO.File.Exists(ModPaths.MelonLoaderVersionDllPath))
            {
                if (System.IO.File.Exists(ModPaths.MelonLoaderWinHttpDllPath)
                    && MelonLoaderProxyDetector.IsMelonLoaderMultiProxy(ModPaths.MelonLoaderWinHttpDllPath))
                {
                    return;
                }

                throw new FileNotFoundException("未找到 MelonLoader 的 version.dll", ModPaths.MelonLoaderVersionDllPath);
            }

            if (!MelonLoaderProxyDetector.IsMelonLoaderMultiProxy(ModPaths.MelonLoaderVersionDllPath))
            {
                throw new InvalidOperationException("当前 version.dll 不支持直接重命名为 winhttp.dll，请重新安装 MelonLoader");
            }

            if (System.IO.File.Exists(ModPaths.MelonLoaderWinHttpDllPath))
            {
                if (MelonLoaderProxyDetector.IsMelonLoaderMultiProxy(ModPaths.MelonLoaderWinHttpDllPath))
                {
                    // 已存在合法的 MelonLoader winhttp.dll，删掉冗余的 version.dll 避免双份代理冲突。
                    System.IO.File.Delete(ModPaths.MelonLoaderVersionDllPath);
                    return;
                }

                throw new InvalidOperationException("游戏目录已存在非 MelonLoader 的 winhttp.dll，无法覆盖");
            }

            System.IO.File.Move(ModPaths.MelonLoaderVersionDllPath, ModPaths.MelonLoaderWinHttpDllPath);
        }
    }

    [HttpPost]
    public void OpenJudgeAccuracyInfoPdf()
    {
        Process.Start(new ProcessStartInfo
        {
            FileName = Path.Combine(StaticSettings.exeDir, "Judge Accuracy Info 功能简介.pdf"),
            UseShellExecute = true
        });
    }

    private const string CI_KEY =
        "MIGbMBAGByqGSM49AgEGBSuBBAAjA4GGAAQBmXJFYcg9YMi5i7tcPxc29Lxb/8OwGBUA5zi0cN4Apvp/J+zBaeY7EB9clDcRh8sjXRgSc7/JXYrUn8LDPHoCuuMB2W6HAxV+NtQamITaUNJD89LM0NpubbTUeKYjUThXpr/otDWq8kk5hvwkk62ByqG/2EXnH6WhlrI81I9H4l5adi4=";

    private const string RELEASE_KEY =
        "MIGbMBAGByqGSM49AgEGBSuBBAAjA4GGAAQBysJuWwvK1gK0Da9fnQgaiJpXH495QGEdGW/l3fj9g5X9v7TZCBPetUM7zDbMyMxLL+G4R1KQYvxcfKyvJz0h/woBkQ0nznNTCrkdBiB0xsNQrCBf8DDAJVw9w8X01rQeSxcnOZi2KBzixeMZZEqWnGtU/f3kDThWmRPaZ8Ptz8KynUU=";

    [NonAction]
    private static bool VerifyBinary(byte[] data, string sign, string key)
    {
        byte[] signature = Convert.FromBase64String(sign);
        byte[] publicKey = Convert.FromBase64String(key);

        using var ecdsa = ECDsa.Create();
        ecdsa.ImportSubjectPublicKeyInfo(publicKey, out _);
        return ecdsa.VerifyData(data, signature, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
    }

    public record InstallAquaMaiOnlineDto(string[] Urls, string Type, string Sign);

    [HttpPost]
    public async Task InstallAquaMaiOnline(InstallAquaMaiOnlineDto req)
    {
        var key = req.Type switch
        {
            "ci" => CI_KEY,
            "slow" => CI_KEY,
            "release" => RELEASE_KEY,
            _ => throw new ArgumentException("无效的类型", nameof(req.Type)),
        };
        // 从 URL 下载
        using var client = new HttpClient();
        client.Timeout = TimeSpan.FromSeconds(15);
        Exception? lastException = null;
        foreach (var url in req.Urls)
        {
            byte[] data;
            try
            {
                data = await client.GetByteArrayAsync(url);

                if (!VerifyBinary(data, req.Sign, key))
                {
                    throw new InvalidOperationException("签名无效");
                }
            }
            catch (Exception e)
            {
                logger.LogError(e, "从 {Url} 下载 AquaMai 失败", url);
                lastException = e;
                continue;
            }
            // 保存到 Mods 目录
            var dest = Path.Combine(StaticSettings.GamePath, "Mods", "AquaMai.dll");
            Directory.CreateDirectory(Path.GetDirectoryName(dest));
            await System.IO.File.WriteAllBytesAsync(dest, data);
            if (System.IO.File.Exists(ModPaths.MuModDllInstalledPath))
            {
                System.IO.File.Delete(ModPaths.MuModDllInstalledPath);
            }
            return;
        }
        throw new InvalidOperationException("从所有 URL 下载 AquaMai 均失败", lastException);
    }

    [HttpPost]
    public async Task InstallMuMod()
    {
        CopyFile(ModPaths.MuModDllBuiltinPath, ModPaths.MuModDllInstalledPath);

        if (System.IO.File.Exists(ModPaths.AquaMaiDllInstalledPath))
        {
            System.IO.File.Delete(ModPaths.AquaMaiDllInstalledPath);
        }

        if (!System.IO.File.Exists(ModPaths.MuModConfigPath))
        {
            System.IO.File.WriteAllText(ModPaths.MuModConfigPath, "Channel = \"slow\"\nCachePath = \"LocalAssets\\\\MuMod.cache\"\n");
        }

        try
        {
            await muModService.EnsureCache(CancellationToken.None);
        }
        catch (Exception e)
        {
            logger.LogError(e, "安装期间下载 MuMod 缓存失败，但 DLL 已成功安装");
        }
    }

    [HttpPost]
    public void DeleteAquaMai()
    {
        if (System.IO.File.Exists(ModPaths.AquaMaiDllInstalledPath))
        {
            PlatformFile.DeleteFile(ModPaths.AquaMaiDllInstalledPath);
        }
    }

    [HttpPost]
    public void DeleteMuMod()
    {
        if (System.IO.File.Exists(ModPaths.MuModDllInstalledPath))
        {
            PlatformFile.DeleteFile(ModPaths.MuModDllInstalledPath);
        }
    }

    [HttpPost]
    public IActionResult KillGameProcess()
    {
        var processes = Process.GetProcessesByName("Sinmai");
        try
        {
            foreach (var process in processes)
            {
                try
                {
                    process.Kill();
                    process.WaitForExit(3000);
                }
                catch (Exception e)
                {
                    logger.LogError(e, "Failed to kill Sinmai process with id {Id}", process.Id);
                }
            }
        }
        finally
        {
            foreach (var process in processes)
            {
                process.Dispose();
            }
        }

        var remaining = Process.GetProcessesByName("Sinmai");
        try
        {
            if (remaining.Length > 0)
            {
                return StatusCode(500, "Failed to kill Sinmai process");
            }
        }
        finally
        {
            foreach (var process in remaining)
            {
                process.Dispose();
            }
        }

        return Ok();
    }
}
