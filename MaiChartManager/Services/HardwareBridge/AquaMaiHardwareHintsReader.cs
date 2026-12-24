using MaiChartManager.Controllers.Mod;
using Tomlyn;
using Tomlyn.Model;

namespace MaiChartManager.Services.HardwareBridge;

public class AquaMaiHardwareHintsReader(ILogger<AquaMaiHardwareHintsReader> logger)
{
    public AquaMaiHints? ReadHints()
    {
        try
        {
            if (string.IsNullOrWhiteSpace(StaticSettings.GamePath))
                return null;

            var modInstalled = File.Exists(ModPaths.AquaMaiDllInstalledPath)
                               || File.Exists(ModPaths.MuModDllInstalledPath);
            if (!modInstalled)
            {
                // 未安装 Mod 时按纯原版运行，忽略残留的 AquaMai.toml
                return new AquaMaiHints(
                    TouchPort1p: null,
                    TouchPort2p: null,
                    TouchBaudRate: null,
                    LedPort1p: null,
                    LedPort2p: null,
                    AdxHidEnabled: false,
                    MaimollerEnabled: false,
                    PdxTouchEnabled: false,
                    PdxPath1p: null,
                    PdxPath2p: null,
                    ModInstalled: false);
            }

            var configPath = ModPaths.AquaMaiConfigPath;
            if (!File.Exists(configPath))
            {
                // 已安装 Mod 但尚无配置文件时，遵循 AquaMai 默认值（AdxHidInput defaultOn: true）
                return new AquaMaiHints(
                    TouchPort1p: null,
                    TouchPort2p: null,
                    TouchBaudRate: null,
                    LedPort1p: null,
                    LedPort2p: null,
                    AdxHidEnabled: true,
                    MaimollerEnabled: false,
                    PdxTouchEnabled: false,
                    PdxPath1p: null,
                    PdxPath2p: null,
                    ModInstalled: true);
            }

            var tomlText = File.ReadAllText(configPath);
            var root = Toml.ToModel(tomlText);
            if (!TryGetTable(root, "GameSystem", out var gameSystem) || gameSystem == null)
            {
                return new AquaMaiHints(
                    TouchPort1p: null,
                    TouchPort2p: null,
                    TouchBaudRate: null,
                    LedPort1p: null,
                    LedPort2p: null,
                    AdxHidEnabled: true,
                    MaimollerEnabled: false,
                    PdxTouchEnabled: false,
                    PdxPath1p: null,
                    PdxPath2p: null,
                    ModInstalled: true);
            }

            string? touchPort1p = null;
            string? touchPort2p = null;
            if (IsSectionEnabled(gameSystem, "TouchPanelPort", out var touchSection) == true && touchSection != null)
            {
                touchPort1p = GetString(touchSection, "portName_1P") ?? "COM3";
                touchPort2p = GetString(touchSection, "portName_2P") ?? "COM4";
            }

            int? touchBaudRate = null;
            if (IsSectionEnabled(gameSystem, "TouchPanelBaudRate", out var baudSection) == true && baudSection != null)
            {
                touchBaudRate = GetInt(baudSection, "baudRate");
            }

            string? ledPort1p = null;
            string? ledPort2p = null;
            if (IsSectionEnabled(gameSystem, "LightBoardPort", out var ledSection) == true && ledSection != null)
            {
                ledPort1p = GetString(ledSection, "portName_1PLED") ?? "COM21";
                ledPort2p = GetString(ledSection, "portName_2PLED") ?? "COM23";
            }

            // AdxHidInput 在 AquaMai 中为 defaultOn: true
            var adxSectionEnabled = IsSectionEnabled(gameSystem, "AdxHidInput", out var adxSection);
            var adxEnabled = adxSectionEnabled ?? true;
            var adxDisableButtons1p = adxSection != null && GetBool(adxSection, "p1DisableButtons", false);
            var adxDisableButtons2p = adxSection != null && GetBool(adxSection, "p2DisableButtons", false);

            var mmlEnabled = IsSectionEnabled(gameSystem, "MaimollerIO", out var mmlSection) ?? false;
            var mmlTouch1p = mmlSection == null || GetBool(mmlSection, "touch1p", true);
            var mmlButton1p = mmlSection == null || GetBool(mmlSection, "button1p", true);
            var mmlLed1p = mmlSection == null || GetBool(mmlSection, "led1p", true);
            var mmlTouch2p = mmlSection == null || GetBool(mmlSection, "touch2p", true);
            var mmlButton2p = mmlSection == null || GetBool(mmlSection, "button2p", true);
            var mmlLed2p = mmlSection == null || GetBool(mmlSection, "led2p", true);

            string? pdxPath1p = null;
            string? pdxPath2p = null;
            var pdxEnabled = IsSectionEnabled(gameSystem, "PdxTouch", out var pdxSection) ?? false;
            if (pdxEnabled && pdxSection != null)
            {
                pdxPath1p = GetString(pdxSection, "path1p");
                pdxPath2p = GetString(pdxSection, "path2p");
            }

            // KeyMap 在 AquaMai 中为 defaultOn: true
            var keyMapEnabled = IsSectionEnabled(gameSystem, "KeyMap", out var keyMapSection) ?? true;
            var disableIo4_1p = keyMapEnabled && keyMapSection != null && GetBool(keyMapSection, "disableIO4_1P", false);
            var disableIo4_2p = keyMapEnabled && keyMapSection != null && GetBool(keyMapSection, "disableIO4_2P", false);

            var singlePlayerEnabled = IsSectionEnabled(gameSystem, "SinglePlayer", out _) == true;

            return new AquaMaiHints(
                TouchPort1p: touchPort1p,
                TouchPort2p: touchPort2p,
                TouchBaudRate: touchBaudRate,
                LedPort1p: ledPort1p,
                LedPort2p: ledPort2p,
                AdxHidEnabled: adxEnabled,
                MaimollerEnabled: mmlEnabled,
                PdxTouchEnabled: pdxEnabled,
                PdxPath1p: pdxPath1p,
                PdxPath2p: pdxPath2p,
                ModInstalled: true,
                AdxDisableButtons1p: adxDisableButtons1p,
                AdxDisableButtons2p: adxDisableButtons2p,
                MaimollerTouch1p: mmlTouch1p,
                MaimollerButton1p: mmlButton1p,
                MaimollerLed1p: mmlLed1p,
                MaimollerTouch2p: mmlTouch2p,
                MaimollerButton2p: mmlButton2p,
                MaimollerLed2p: mmlLed2p,
                DisableIo4_1p: disableIo4_1p,
                DisableIo4_2p: disableIo4_2p,
                SinglePlayerEnabled: singlePlayerEnabled);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "读取 AquaMai.toml 硬件配置提示失败");
            return null;
        }
    }

    private static bool TryGetValue(TomlTable table, string key, out object? value)
    {
        foreach (var kv in table)
        {
            if (string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase))
            {
                value = kv.Value;
                return true;
            }
        }
        value = null;
        return false;
    }

    private static bool TryGetTable(TomlTable table, string key, out TomlTable? subTable)
    {
        if (TryGetValue(table, key, out var value) && value is TomlTable t)
        {
            subTable = t;
            return true;
        }
        subTable = null;
        return false;
    }

    private static bool? IsSectionEnabled(TomlTable parent, string sectionKey, out TomlTable? sectionTable)
    {
        sectionTable = null;
        if (!TryGetValue(parent, sectionKey, out var value) || value == null)
            return null;

        if (value is TomlTable table)
        {
            sectionTable = table;
            if (TryGetValue(table, "Disabled", out var disabledVal) && TryParseBool(disabledVal, out var disabled))
            {
                return !disabled;
            }
            return true;
        }

        if (TryParseBool(value, out var enabled))
            return enabled;

        return null;
    }

    private static bool TryParseBool(object? value, out bool result)
    {
        switch (value)
        {
            case bool b:
                result = b;
                return true;
            case string s when bool.TryParse(s, out var parsed):
                result = parsed;
                return true;
            case long l:
                result = l != 0;
                return true;
            default:
                result = false;
                return false;
        }
    }

    private static string? GetString(TomlTable table, string key)
    {
        if (TryGetValue(table, key, out var val) && val is string s && !string.IsNullOrWhiteSpace(s))
            return s.Trim();
        return null;
    }

    private static int? GetInt(TomlTable table, string key)
    {
        if (!TryGetValue(table, key, out var val) || val == null) return null;
        return val switch
        {
            long l when l is > 0 and <= int.MaxValue => (int)l,
            int i when i > 0 => i,
            string s when int.TryParse(s, out var parsed) && parsed > 0 => parsed,
            _ => null,
        };
    }

    private static bool GetBool(TomlTable table, string key, bool defaultValue)
    {
        if (TryGetValue(table, key, out var val) && TryParseBool(val, out var parsed))
            return parsed;
        return defaultValue;
    }
}
