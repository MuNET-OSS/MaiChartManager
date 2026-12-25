using System.Globalization;
using System.Text.Json;
using AquaMai.Config.Dto;
using AquaMai.Config.HeadlessLoader;
using AquaMai.Config.Interfaces;
using MaiChartManager.Utils;

namespace MaiChartManager.Controllers.Mod;

public record AquaMaiConfigBackupDto(
    string FileName,
    DateTimeOffset Timestamp,
    IReadOnlyDictionary<string, bool>? SectionOverrides,
    IReadOnlyDictionary<string, JsonElement>? EntryOverrides,
    string? ParseError
);

public record AquaMaiConfigBackupPageDto(
    IReadOnlyList<AquaMaiConfigBackupDto> Items,
    int TotalCount,
    bool HasMore
);

public class ModConfigService
{
    private readonly MuModService _muModService;

    public ModConfigService(MuModService muModService)
    {
        _muModService = muModService;
    }

    public class UnsupportedConfigApiVersionException() : Exception(Locale.UnsupportedConfigVersion);

    public class ConfigCorruptedException() : Exception(Locale.AquaMaiConfigCorrupted);

    public class AquaMaiNotInstalledException() : Exception(Locale.AquaMaiNotInstalled);

    public class AquaMaiSignatureVerificationFailedException() : Exception("AquaMaiSignatureVerificationFailed");

    public void CheckConfigApiVersion(HeadlessConfigInterface configInterface)
    {
        var currentSupportedApiVersion = new Version(1, 1);
        var configApiVersion = new Version(configInterface.ApiVersion);
        if (currentSupportedApiVersion.Major != configApiVersion.Major)
        {
            throw new UnsupportedConfigApiVersionException();
        }

        if (currentSupportedApiVersion.Minor > configApiVersion.Minor)
        {
            throw new UnsupportedConfigApiVersionException();
        }
    }

    public async Task<string> GetAquaMaiDllPath(CancellationToken ct = default)
    {
        var muModInstalled = _muModService.IsMuModInstalled();
        var aquaMaiInstalled = File.Exists(ModPaths.AquaMaiDllInstalledPath);

        if (muModInstalled && !aquaMaiInstalled)
        {
            var cachePath = _muModService.GetResolvedCachePath();
            if (!File.Exists(cachePath))
            {
                // 缓存不存在，下载（DLL 不大，卡一下没事）
                await _muModService.EnsureCache(ct);
            }
            if (!File.Exists(cachePath))
            {
                throw new AquaMaiNotInstalledException();
            }

            return cachePath;
        }

        if (aquaMaiInstalled)
        {
            return ModPaths.AquaMaiDllInstalledPath;
        }

        throw new AquaMaiNotInstalledException();
    }

    private async Task<HeadlessConfigInterface> LoadConfigInterface(bool skipSignatureCheck, CancellationToken ct)
    {
        var dllPath = await GetAquaMaiDllPath(ct);
        var binary = await File.ReadAllBytesAsync(dllPath, ct);
        var shouldSkipSignatureCheck = skipSignatureCheck || !string.Equals(dllPath, ModPaths.AquaMaiDllInstalledPath, StringComparison.OrdinalIgnoreCase);
        if (!shouldSkipSignatureCheck)
        {
            var sigResult = AquaMaiSignatureV2.VerifySignature(binary);
            if (sigResult.Status != AquaMaiSignatureV2.VerifyStatus.Valid)
            {
                throw new AquaMaiSignatureVerificationFailedException();
            }
        }
        var configInterface = HeadlessConfigLoader.LoadFromPacked(binary);
        CheckConfigApiVersion(configInterface);
        return configInterface;
    }

    public async Task<IConfig> GetCurrentAquaMaiConfig(bool forceDefault = false, bool skipSignatureCheck = false, CancellationToken ct = default)
    {
        var configInterface = await LoadConfigInterface(skipSignatureCheck, ct);
        var config = configInterface.CreateConfig();
        if (File.Exists(ModPaths.AquaMaiConfigPath) && !forceDefault)
        {
            try
            {
                var view = configInterface.CreateConfigView(await File.ReadAllTextAsync(ModPaths.AquaMaiConfigPath, ct));
                var migrationManager = configInterface.GetConfigMigrationManager();

                if (migrationManager.GetVersion(view) != migrationManager.LatestVersion)
                {
                    Console.WriteLine("Migrating AquaMai config from {0} to {1}", migrationManager.GetVersion(view), migrationManager.LatestVersion);
                    view = migrationManager.Migrate(view);
                }

                var parser = configInterface.GetConfigParser();
                parser.Parse(config, view);
            }
            catch (Exception ex)
            {
                Console.WriteLine("无法加载 AquaMai 配置");
                Console.WriteLine(ex);
                if (ex.Message.Contains("Could not migrate the config"))
                {
                    // 这个应该是，AquaMai 未安装或需要更新
                    throw;
                }
                // 这个的提示是 AquaMai 配置文件损坏
                throw new ConfigCorruptedException();
            }
        }

        return config;
    }

    public async Task<AquaMaiConfigBackupPageDto> GetAquaMaiConfigBackups(
        bool skipSignatureCheck = false,
        int offset = 0,
        int limit = 30,
        CancellationToken ct = default)
    {
        offset = Math.Max(0, offset);
        limit = Math.Clamp(limit, 1, 100);

        if (string.IsNullOrEmpty(StaticSettings.GamePath) || !Directory.Exists(ModPaths.AquaMaiConfigBackupDirPath))
        {
            return new AquaMaiConfigBackupPageDto([], 0, false);
        }

        var files = Directory.GetFiles(ModPaths.AquaMaiConfigBackupDirPath, "*.toml");
        if (files.Length == 0)
        {
            return new AquaMaiConfigBackupPageDto([], 0, false);
        }

        var backupFiles = files
            .Select(filePath =>
            {
                var fileName = Path.GetFileName(filePath);
                var stem = Path.GetFileNameWithoutExtension(filePath);
                var timestamp = DateTime.TryParseExact(
                    stem,
                    "yyyy-MM-dd_HH-mm-ss",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeLocal,
                    out var parsed)
                    ? new DateTimeOffset(parsed)
                    : new DateTimeOffset(File.GetLastWriteTime(filePath));
                return (filePath, fileName, timestamp);
            })
            .OrderByDescending(x => x.timestamp)
            .ThenByDescending(x => x.fileName, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (offset >= backupFiles.Length)
        {
            return new AquaMaiConfigBackupPageDto([], backupFiles.Length, false);
        }

        var pageFiles = backupFiles.Skip(offset).Take(limit).ToArray();
        var hasMore = offset + pageFiles.Length < backupFiles.Length;

        var configInterface = await LoadConfigInterface(skipSignatureCheck, ct);
        // SetEntryValue 会写回 ReflectionField.Value，复用同一个 ReflectionManager 时每次解析前必须恢复默认值
        var defaultFieldValues = configInterface.ReflectionManager.Entries
            .Select(entry => (entry, value: entry.Field.GetValue(null)))
            .ToArray();

        var results = new List<AquaMaiConfigBackupDto>(pageFiles.Length);
        foreach (var (filePath, fileName, timestamp) in pageFiles)
        {
            foreach (var (entry, defaultValue) in defaultFieldValues)
            {
                entry.Field.SetValue(null, defaultValue);
            }

            try
            {
                var toml = await File.ReadAllTextAsync(filePath, ct);
                var config = configInterface.CreateConfig();
                var view = configInterface.CreateConfigView(toml);
                var migrationManager = configInterface.GetConfigMigrationManager();

                if (migrationManager.GetVersion(view) != migrationManager.LatestVersion)
                {
                    view = migrationManager.Migrate(view);
                }

                configInterface.GetConfigParser().Parse(config, view);

                var sectionOverrides = new Dictionary<string, bool>();
                var entryOverrides = new Dictionary<string, JsonElement>();
                foreach (var section in config.ReflectionManager.Sections)
                {
                    var sectionState = config.GetSectionState(section);
                    var effectiveEnabled = section.Attribute.AlwaysEnabled || sectionState.Enabled;
                    if (!section.Attribute.AlwaysEnabled && sectionState.Enabled != sectionState.DefaultEnabled)
                    {
                        sectionOverrides[section.Path] = sectionState.Enabled;
                    }

                    // 禁用栏目下的条目不会生效，保存时也会跳过
                    if (!effectiveEnabled)
                    {
                        continue;
                    }

                    foreach (var entry in section.Entries)
                    {
                        var entryState = config.GetEntryState(entry);
                        if (!Equals(entryState.Value, entryState.DefaultValue))
                        {
                            entryOverrides[entry.Path] = AquaMaiConfigDto.SerializeValue(entryState.Value);
                        }
                    }
                }

                results.Add(new AquaMaiConfigBackupDto(fileName, timestamp, sectionOverrides, entryOverrides, null));
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                results.Add(new AquaMaiConfigBackupDto(fileName, timestamp, null, null, ex.Message));
            }
        }

        return new AquaMaiConfigBackupPageDto(results, backupFiles.Length, hasMore);
    }
}
