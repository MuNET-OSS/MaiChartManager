using MaiChartManager.Models;

namespace MaiChartManager.Services.HardwareBridge;

public class HardwareStatusCollector(
    AquaMaiHardwareHintsReader hintsReader,
    HardwareStatusResolver resolver,
    ILogger<HardwareStatusCollector> logger)
{
    public (PlayerHardwareStatusDto Player1, PlayerHardwareStatusDto? Player2) Collect()
    {
        var hints = hintsReader.ReadHints();
        var ports = SerialPortEnumerator.EnumeratePorts(logger);
        // 轮询状态栏时复用 Maimoller 的 1P/2P 探测缓存，避免在游戏运行时反复打开设备
        var hidDevices = HidEnumerator.EnumerateKnownDevices(logger, useCache: true);
        var usbDevices = WinUsbBridge.EnumerateKnownDevices(hints, logger);
        var nonWinUsbPdx = hints is { ModInstalled: true, PdxTouchEnabled: true }
            ? WinUsbBridge.EnumerateNonWinUsbPdxDevices(logger)
            : [];

        var config = hints == null
            ? new AquaMaiHardwareConfig(ModInstalled: false)
            : new AquaMaiHardwareConfig(
                TouchPort1p: hints.TouchPort1p,
                TouchPort2p: hints.TouchPort2p,
                LedPort1p: hints.LedPort1p,
                LedPort2p: hints.LedPort2p,
                AdxHidEnabled: hints.AdxHidEnabled ?? false,
                MaimollerEnabled: hints.MaimollerEnabled ?? false,
                PdxTouchEnabled: hints.PdxTouchEnabled ?? false,
                PdxPath1p: hints.PdxPath1p,
                PdxPath2p: hints.PdxPath2p,
                ModInstalled: hints.ModInstalled,
                AdxDisableButtons1p: hints.AdxDisableButtons1p,
                AdxDisableButtons2p: hints.AdxDisableButtons2p,
                MaimollerTouch1p: hints.MaimollerTouch1p,
                MaimollerButton1p: hints.MaimollerButton1p,
                MaimollerLed1p: hints.MaimollerLed1p,
                MaimollerTouch2p: hints.MaimollerTouch2p,
                MaimollerButton2p: hints.MaimollerButton2p,
                MaimollerLed2p: hints.MaimollerLed2p,
                DisableIo4_1p: hints.DisableIo4_1p,
                DisableIo4_2p: hints.DisableIo4_2p,
                SinglePlayerEnabled: hints.SinglePlayerEnabled);

        var snapshot = new HardwareStatusSnapshot(
            SerialPorts: ports.Select(p => new SerialPortSnapshot(p.PortName, p.FriendlyName, p.VendorId, p.ProductId)).ToArray(),
            HidDevices: hidDevices.Select(d => new HidDeviceSnapshot(d.DeviceKind ?? "", d.PlayerSide, d.VendorId, d.ProductId, d.ProductName)).ToArray(),
            UsbDevices: usbDevices.Select(d => new UsbDeviceSnapshot(d.DeviceKind ?? "", d.PlayerSide, d.VendorId, d.ProductId, d.ProductName, d.SerialNumber, d.Location)).ToArray(),
            NonWinUsbPdxDevices: nonWinUsbPdx.Select(d => new NonWinUsbPdxSnapshot(d.SerialNumber, d.Location)).ToArray(),
            Config: config);

        return resolver.Resolve(snapshot);
    }
}
