using MaiChartManager.Models;

namespace MaiChartManager.Services;

public record SerialPortSnapshot(
    string PortName,
    string FriendlyName,
    int? VendorId,
    int? ProductId);

public record HidDeviceSnapshot(
    string DeviceKind,
    string? PlayerSide,
    int VendorId,
    int ProductId,
    string ProductName);

public record UsbDeviceSnapshot(
    string DeviceKind,
    string? PlayerSide,
    int VendorId,
    int ProductId,
    string ProductName,
    string? SerialNumber,
    string? Location);

public record NonWinUsbPdxSnapshot(
    string? SerialNumber,
    string? Location);

public record AquaMaiHardwareConfig(
    string? TouchPort1p = null,
    string? TouchPort2p = null,
    string? LedPort1p = null,
    string? LedPort2p = null,
    bool AdxHidEnabled = false,
    bool MaimollerEnabled = false,
    bool PdxTouchEnabled = false,
    string? PdxPath1p = null,
    string? PdxPath2p = null,
    bool ModInstalled = true,
    bool AdxDisableButtons1p = false,
    bool AdxDisableButtons2p = false,
    bool MaimollerTouch1p = true,
    bool MaimollerButton1p = true,
    bool MaimollerLed1p = true,
    bool MaimollerTouch2p = true,
    bool MaimollerButton2p = true,
    bool MaimollerLed2p = true,
    bool DisableIo4_1p = false,
    bool DisableIo4_2p = false,
    bool SinglePlayerEnabled = false);

public record HardwareStatusSnapshot(
    SerialPortSnapshot[] SerialPorts,
    HidDeviceSnapshot[] HidDevices,
    UsbDeviceSnapshot[] UsbDevices,
    NonWinUsbPdxSnapshot[] NonWinUsbPdxDevices,
    AquaMaiHardwareConfig Config);

/// <summary>
/// 将枚举到的硬件快照与 AquaMai 配置解析为 1P/2P 的按键、触摸、灯光状态。
/// 独立于平台 API，方便跨平台编译与单元测试。
/// </summary>
public class HardwareStatusResolver
{
    public const string WarningPdxDriverNotWinUsb = "pdx_driver_not_winusb";

    public (PlayerHardwareStatusDto Player1, PlayerHardwareStatusDto? Player2) Resolve(HardwareStatusSnapshot snapshot)
    {
        var rawConfig = snapshot.Config;
        // 未安装 Mod 时忽略任何残留的 AquaMai 配置，按纯原版（IO4 + 默认串口）解析
        var config = rawConfig.ModInstalled ? rawConfig : new AquaMaiHardwareConfig(ModInstalled: false);

        var p1 = ResolvePlayer(snapshot, config, is1P: true);
        var p2 = ResolvePlayer(snapshot, config, is1P: false);
        // 单人模式下若 2P 未连接且无警告则隐藏，避免状态栏出现无意义的 2P 占位
        var effectiveP2 = config.SinglePlayerEnabled && !p2.Connected && p2.WarningCodes.Length == 0
            ? null
            : p2;
        return (p1, effectiveP2);
    }

    private static PlayerHardwareStatusDto ResolvePlayer(
        HardwareStatusSnapshot snapshot,
        AquaMaiHardwareConfig config,
        bool is1P)
    {
        var side = is1P ? "1P" : "2P";
        var adxDisableButtons = is1P ? config.AdxDisableButtons1p : config.AdxDisableButtons2p;
        var mmlTouch = is1P ? config.MaimollerTouch1p : config.MaimollerTouch2p;
        var mmlButton = is1P ? config.MaimollerButton1p : config.MaimollerButton2p;
        var mmlLed = is1P ? config.MaimollerLed1p : config.MaimollerLed2p;
        var disableIo4 = is1P ? config.DisableIo4_1p : config.DisableIo4_2p;

        var npro = config.AdxHidEnabled
            ? snapshot.UsbDevices.FirstOrDefault(d => d.DeviceKind == "npro" && string.Equals(d.PlayerSide, side, StringComparison.OrdinalIgnoreCase))
            : null;
        var mml = config.MaimollerEnabled
            ? snapshot.HidDevices.FirstOrDefault(d => d.DeviceKind == "maimoller" && string.Equals(d.PlayerSide, side, StringComparison.OrdinalIgnoreCase))
            : null;
        // 0x5767 / 0x5768 仅用于扩展键，不作为主按键输入设备（与 AquaMai AdxHidInput.NeedsButtonInput 一致）
        var adx = config.AdxHidEnabled && !adxDisableButtons
            ? snapshot.HidDevices.FirstOrDefault(d =>
                d.DeviceKind == "adx"
                && string.Equals(d.PlayerSide, side, StringComparison.OrdinalIgnoreCase)
                && d.ProductId is not (0x5767 or 0x5768))
            : null;
        var io4 = !disableIo4
            ? snapshot.HidDevices.FirstOrDefault(d => d.DeviceKind == "io4")
            : null;

        var button = ResolveButton(config, npro, mml, adx, io4, adxDisableButtons, mmlButton);
        var touch = ResolveTouch(snapshot, config, is1P, npro, mml, mmlTouch);
        var led = ResolveLed(snapshot, config, is1P, npro, mml, mmlLed);

        // IO4 是双人共享的单一 HID 设备，避免单人 IO4 机台把 2P 误判为已连接而展开三项
        if (!is1P && button.Source == "io4" && !touch.Connected && !led.Connected)
        {
            button = DisconnectedSlot("none");
        }

        var merged = button.Connected && touch.Connected && led.Connected
                     && button.Source == touch.Source
                     && button.Source == led.Source
                     && button.Source is "npro" or "maimoller";

        var warnings = new[] { button.WarningCode, touch.WarningCode, led.WarningCode }
            .Where(w => !string.IsNullOrEmpty(w))
            .Select(w => w!)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        return new PlayerHardwareStatusDto(
            Connected: button.Connected || touch.Connected || led.Connected,
            Merged: merged,
            MergedSource: merged ? button.Source : null,
            MergedDeviceName: merged ? button.DeviceName : null,
            MergedVidPid: merged ? button.VidPid : null,
            Button: button,
            Touch: touch,
            Led: led,
            WarningCodes: warnings);
    }

    private static HardwareSlotStatusDto ResolveButton(
        AquaMaiHardwareConfig config,
        UsbDeviceSnapshot? npro,
        HidDeviceSnapshot? mml,
        HidDeviceSnapshot? adx,
        HidDeviceSnapshot? io4,
        bool adxDisableButtons,
        bool mmlButton)
    {
        if (config.AdxHidEnabled && !adxDisableButtons && npro != null)
        {
            return new HardwareSlotStatusDto(
                Connected: true,
                Warning: false,
                Source: "npro",
                PortOrId: npro.SerialNumber ?? npro.Location,
                DeviceName: npro.ProductName,
                VidPid: FormatVidPid(npro.VendorId, npro.ProductId),
                WarningCode: null);
        }

        if (config.MaimollerEnabled && mmlButton && mml != null)
        {
            return new HardwareSlotStatusDto(
                Connected: true,
                Warning: false,
                Source: "maimoller",
                PortOrId: null,
                DeviceName: mml.ProductName,
                VidPid: FormatVidPid(mml.VendorId, mml.ProductId),
                WarningCode: null);
        }

        if (config.AdxHidEnabled && !adxDisableButtons && adx != null)
        {
            return new HardwareSlotStatusDto(
                Connected: true,
                Warning: false,
                Source: "adx",
                PortOrId: null,
                DeviceName: adx.ProductName,
                VidPid: FormatVidPid(adx.VendorId, adx.ProductId),
                WarningCode: null);
        }

        if (io4 != null)
        {
            return new HardwareSlotStatusDto(
                Connected: true,
                Warning: false,
                Source: "io4",
                PortOrId: null,
                DeviceName: io4.ProductName,
                VidPid: FormatVidPid(io4.VendorId, io4.ProductId),
                WarningCode: null);
        }

        return DisconnectedSlot(config.MaimollerEnabled && mmlButton ? "maimoller" : "none");
    }

    private static HardwareSlotStatusDto ResolveTouch(
        HardwareStatusSnapshot snapshot,
        AquaMaiHardwareConfig config,
        bool is1P,
        UsbDeviceSnapshot? npro,
        HidDeviceSnapshot? mml,
        bool mmlTouch)
    {
        if (config.AdxHidEnabled && npro != null)
        {
            return new HardwareSlotStatusDto(
                Connected: true,
                Warning: false,
                Source: "npro",
                PortOrId: npro.SerialNumber ?? npro.Location,
                DeviceName: npro.ProductName,
                VidPid: FormatVidPid(npro.VendorId, npro.ProductId),
                WarningCode: null);
        }

        if (config.MaimollerEnabled && mmlTouch && mml != null)
        {
            return new HardwareSlotStatusDto(
                Connected: true,
                Warning: false,
                Source: "maimoller",
                PortOrId: null,
                DeviceName: mml.ProductName,
                VidPid: FormatVidPid(mml.VendorId, mml.ProductId),
                WarningCode: null);
        }

        if (TryGetPdxExpectation(config, is1P, out var expectedPdxPath))
        {
            var pdx = FindMatchingPdx(snapshot.UsbDevices, expectedPdxPath);
            if (pdx != null)
            {
                return new HardwareSlotStatusDto(
                    Connected: true,
                    Warning: false,
                    Source: "pdx",
                    PortOrId: pdx.SerialNumber ?? pdx.Location ?? expectedPdxPath,
                    DeviceName: pdx.ProductName,
                    VidPid: FormatVidPid(pdx.VendorId, pdx.ProductId),
                    WarningCode: null);
            }

            var nonWinUsbPdx = FindMatchingNonWinUsbPdx(snapshot.NonWinUsbPdxDevices, expectedPdxPath);
            if (nonWinUsbPdx != null)
            {
                return new HardwareSlotStatusDto(
                    Connected: false,
                    Warning: true,
                    Source: "pdx",
                    PortOrId: nonWinUsbPdx.SerialNumber ?? nonWinUsbPdx.Location ?? expectedPdxPath,
                    DeviceName: "PDX Touch",
                    VidPid: null,
                    WarningCode: WarningPdxDriverNotWinUsb);
            }

            return new HardwareSlotStatusDto(
                Connected: false,
                Warning: false,
                Source: "pdx",
                PortOrId: expectedPdxPath,
                DeviceName: null,
                VidPid: null,
                WarningCode: null);
        }

        var expectedPort = (is1P ? config.TouchPort1p : config.TouchPort2p) ?? (is1P ? "COM3" : "COM4");
        return ResolveSerialSlot(snapshot.SerialPorts, expectedPort);
    }

    private static HardwareSlotStatusDto ResolveLed(
        HardwareStatusSnapshot snapshot,
        AquaMaiHardwareConfig config,
        bool is1P,
        UsbDeviceSnapshot? npro,
        HidDeviceSnapshot? mml,
        bool mmlLed)
    {
        if (config.AdxHidEnabled && npro != null)
        {
            return new HardwareSlotStatusDto(
                Connected: true,
                Warning: false,
                Source: "npro",
                PortOrId: npro.SerialNumber ?? npro.Location,
                DeviceName: npro.ProductName,
                VidPid: FormatVidPid(npro.VendorId, npro.ProductId),
                WarningCode: null);
        }

        if (config.MaimollerEnabled && mmlLed && mml != null)
        {
            return new HardwareSlotStatusDto(
                Connected: true,
                Warning: false,
                Source: "maimoller",
                PortOrId: null,
                DeviceName: mml.ProductName,
                VidPid: FormatVidPid(mml.VendorId, mml.ProductId),
                WarningCode: null);
        }

        var expectedPort = (is1P ? config.LedPort1p : config.LedPort2p) ?? (is1P ? "COM21" : "COM23");
        return ResolveSerialSlot(snapshot.SerialPorts, expectedPort);
    }

    private static HardwareSlotStatusDto ResolveSerialSlot(SerialPortSnapshot[] serialPorts, string expectedPort)
    {
        var port = serialPorts.FirstOrDefault(p =>
            string.Equals(p.PortName, expectedPort, StringComparison.OrdinalIgnoreCase));
        if (port != null)
        {
            return new HardwareSlotStatusDto(
                Connected: true,
                Warning: false,
                Source: "serial",
                PortOrId: port.PortName,
                DeviceName: port.FriendlyName,
                VidPid: FormatVidPid(port.VendorId, port.ProductId),
                WarningCode: null);
        }

        return new HardwareSlotStatusDto(
            Connected: false,
            Warning: false,
            Source: "serial",
            PortOrId: expectedPort,
            DeviceName: null,
            VidPid: null,
            WarningCode: null);
    }

    /// <summary>
    /// 与 AquaMai ExclusiveTouchHost.StartDevices 对齐：
    /// path1p 和 path2p 都留空时仅 1P 抢占首个设备；任一填写时仅填写的一侧启用 PDX。
    /// </summary>
    private static bool TryGetPdxExpectation(AquaMaiHardwareConfig config, bool is1P, out string? expectedPath)
    {
        expectedPath = null;
        if (!config.PdxTouchEnabled) return false;

        var has1p = !string.IsNullOrWhiteSpace(config.PdxPath1p);
        var has2p = !string.IsNullOrWhiteSpace(config.PdxPath2p);

        if (!has1p && !has2p)
        {
            if (is1P)
            {
                expectedPath = null;
                return true;
            }
            return false;
        }

        if (is1P && has1p)
        {
            expectedPath = config.PdxPath1p!.Trim();
            return true;
        }

        if (!is1P && has2p)
        {
            expectedPath = config.PdxPath2p!.Trim();
            return true;
        }

        return false;
    }

    private static UsbDeviceSnapshot? FindMatchingPdx(UsbDeviceSnapshot[] usbDevices, string? expectedPath)
    {
        var candidates = usbDevices.Where(d => d.DeviceKind == "pdx");
        if (string.IsNullOrWhiteSpace(expectedPath))
            return candidates.FirstOrDefault();

        return candidates.FirstOrDefault(d => MatchesIdentifier(expectedPath, d.SerialNumber, d.Location));
    }

    private static NonWinUsbPdxSnapshot? FindMatchingNonWinUsbPdx(NonWinUsbPdxSnapshot[] nonWinUsb, string? expectedPath)
    {
        if (string.IsNullOrWhiteSpace(expectedPath))
            return nonWinUsb.FirstOrDefault();

        return nonWinUsb.FirstOrDefault(d => MatchesIdentifier(expectedPath, d.SerialNumber, d.Location));
    }

    private static bool MatchesIdentifier(string expected, string? serial, string? location)
        => string.Equals(serial, expected, StringComparison.OrdinalIgnoreCase)
           || string.Equals(location, expected, StringComparison.OrdinalIgnoreCase);

    private static HardwareSlotStatusDto DisconnectedSlot(string source) =>
        new(Connected: false, Warning: false, Source: source, PortOrId: null, DeviceName: null, VidPid: null, WarningCode: null);

    private static string? FormatVidPid(int? vid, int? pid)
        => vid.HasValue && pid.HasValue ? $"{vid.Value:X4}:{pid.Value:X4}" : null;
}
