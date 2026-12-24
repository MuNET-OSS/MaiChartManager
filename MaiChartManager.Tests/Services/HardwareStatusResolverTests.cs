using MaiChartManager.Services;

namespace MaiChartManager.Tests.Services;

public class HardwareStatusResolverTests
{
    private readonly HardwareStatusResolver _resolver = new();

    [Fact]
    public void NProWinUsb_1PAnd2P_MergesAllThreeSlots()
    {
        var snapshot = new HardwareStatusSnapshot(
            SerialPorts: [],
            HidDevices: [],
            UsbDevices:
            [
                new("npro", "1P", 0x2E3C, 0x5751, "NoronDX GAME (1P)", "SN001", "1.2"),
                new("npro", "2P", 0x2E3C, 0x5752, "NoronDX GAME (2P)", "SN002", "1.3"),
            ],
            NonWinUsbPdxDevices: [],
            Config: new AquaMaiHardwareConfig(ModInstalled: true, AdxHidEnabled: true));

        var (p1, p2) = _resolver.Resolve(snapshot);

        Assert.True(p1.Connected);
        Assert.True(p1.Merged);
        Assert.Equal("npro", p1.MergedSource);
        Assert.Equal("2E3C:5751", p1.MergedVidPid);

        Assert.NotNull(p2);
        Assert.True(p2.Connected);
        Assert.True(p2.Merged);
        Assert.Equal("npro", p2.MergedSource);
        Assert.Equal("2E3C:5752", p2.MergedVidPid);
    }

    [Fact]
    public void NPro_WithDisableButtons_DoesNotMergeAndFallsBackButtonToIo4()
    {
        var snapshot = new HardwareStatusSnapshot(
            SerialPorts: [],
            HidDevices: [new("io4", null, 0x0CA3, 0x0021, "SEGA IO4")],
            UsbDevices: [new("npro", "1P", 0x2E3C, 0x5751, "NoronDX GAME (1P)", "SN001", "1.2")],
            NonWinUsbPdxDevices: [],
            Config: new AquaMaiHardwareConfig(ModInstalled: true, AdxHidEnabled: true, AdxDisableButtons1p: true));

        var (p1, p2) = _resolver.Resolve(snapshot);

        Assert.False(p1.Merged);
        Assert.Equal("io4", p1.Button.Source);
        Assert.True(p1.Button.Connected);
        Assert.Equal("npro", p1.Touch.Source);
        Assert.Equal("npro", p1.Led.Source);

        // 2P 没有独立触摸/灯光设备，不应被共享 IO4 展开
        Assert.NotNull(p2);
        Assert.False(p2.Connected);
        Assert.False(p2.Button.Connected);
    }

    [Fact]
    public void Maimoller_AllEnabled_Merges()
    {
        var snapshot = new HardwareStatusSnapshot(
            SerialPorts: [],
            HidDevices: [new("maimoller", "1P", 0x0E8F, 0x1224, "Maimoller")],
            UsbDevices: [],
            NonWinUsbPdxDevices: [],
            Config: new AquaMaiHardwareConfig(ModInstalled: true, MaimollerEnabled: true));

        var (p1, p2) = _resolver.Resolve(snapshot);

        Assert.True(p1.Connected);
        Assert.True(p1.Merged);
        Assert.Equal("maimoller", p1.MergedSource);
        Assert.NotNull(p2);
        Assert.False(p2.Connected);
    }

    [Fact]
    public void Maimoller_PartialEnabled_FallsBackDisabledSlotToSerial()
    {
        var snapshot = new HardwareStatusSnapshot(
            SerialPorts: [new("COM3", "USB-SERIAL CH340", 0x1A86, 0x7523)],
            HidDevices: [new("maimoller", "1P", 0x0E8F, 0x1224, "Maimoller")],
            UsbDevices: [],
            NonWinUsbPdxDevices: [],
            Config: new AquaMaiHardwareConfig(
                ModInstalled: true,
                MaimollerEnabled: true,
                MaimollerTouch1p: false,
                MaimollerButton1p: true,
                MaimollerLed1p: true));

        var (p1, _) = _resolver.Resolve(snapshot);

        Assert.True(p1.Connected);
        Assert.False(p1.Merged);
        Assert.Equal("maimoller", p1.Button.Source);
        Assert.True(p1.Button.Connected);
        Assert.Equal("serial", p1.Touch.Source);
        Assert.Equal("COM3", p1.Touch.PortOrId);
        Assert.True(p1.Touch.Connected);
        Assert.Equal("maimoller", p1.Led.Source);
        Assert.True(p1.Led.Connected);
    }

    [Fact]
    public void AdxAndSerial_ShowsSeparateSlotsAndIgnoresExtButtonOnlyPid()
    {
        var snapshot = new HardwareStatusSnapshot(
            SerialPorts:
            [
                new("COM3", "Touch 1P", 0x1A86, 0x7523),
                new("COM21", "LED 1P", 0x1A86, 0x7523),
            ],
            HidDevices:
            [
                new("adx", "1P", 0x2E3C, 0x5750, "ADX HID"),
                new("adx", "2P", 0x2E3C, 0x5768, "ADX Ext Only"),
            ],
            UsbDevices: [],
            NonWinUsbPdxDevices: [],
            Config: new AquaMaiHardwareConfig(ModInstalled: true, AdxHidEnabled: true));

        var (p1, p2) = _resolver.Resolve(snapshot);

        Assert.False(p1.Merged);
        Assert.True(p1.Button.Connected);
        Assert.Equal("adx", p1.Button.Source);
        Assert.True(p1.Touch.Connected);
        Assert.Equal("COM3", p1.Touch.PortOrId);
        Assert.True(p1.Led.Connected);
        Assert.Equal("COM21", p1.Led.PortOrId);

        // 0x5768 仅扩展键，不当作主按键
        Assert.NotNull(p2);
        Assert.False(p2.Connected);
        Assert.False(p2.Button.Connected);
    }

    [Fact]
    public void PdxTouch_EmptyPaths_AssignsOnly1PAndKeeps2PSerial()
    {
        var snapshot = new HardwareStatusSnapshot(
            SerialPorts: [new("COM4", "Touch 2P", null, null)],
            HidDevices: [],
            UsbDevices: [new("pdx", null, 0x3356, 0x3003, "PDX Touch", "PDX-SN", "2.2")],
            NonWinUsbPdxDevices: [],
            Config: new AquaMaiHardwareConfig(ModInstalled: true, PdxTouchEnabled: true));

        var (p1, p2) = _resolver.Resolve(snapshot);

        Assert.True(p1.Touch.Connected);
        Assert.Equal("pdx", p1.Touch.Source);
        Assert.Equal("PDX-SN", p1.Touch.PortOrId);

        Assert.NotNull(p2);
        Assert.True(p2.Touch.Connected);
        Assert.Equal("serial", p2.Touch.Source);
        Assert.Equal("COM4", p2.Touch.PortOrId);
    }

    [Fact]
    public void PdxTouch_ExplicitPaths_MatchesBySerialOrLocationAndWarnsWhenNotWinUsb()
    {
        var snapshot = new HardwareStatusSnapshot(
            SerialPorts: [],
            HidDevices: [],
            UsbDevices: [new("pdx", null, 0x3356, 0x3003, "PDX Touch", "SN-1P", "2.1")],
            NonWinUsbPdxDevices: [new("SN-2P", "2.2")],
            Config: new AquaMaiHardwareConfig(
                ModInstalled: true,
                PdxTouchEnabled: true,
                PdxPath1p: "SN-1P",
                PdxPath2p: "2.2"));

        var (p1, p2) = _resolver.Resolve(snapshot);

        Assert.True(p1.Touch.Connected);
        Assert.Equal("pdx", p1.Touch.Source);
        Assert.Empty(p1.WarningCodes);

        Assert.NotNull(p2);
        Assert.False(p2.Touch.Connected);
        Assert.True(p2.Touch.Warning);
        Assert.Equal("pdx", p2.Touch.Source);
        Assert.Equal(HardwareStatusResolver.WarningPdxDriverNotWinUsb, p2.Touch.WarningCode);
        Assert.Contains(HardwareStatusResolver.WarningPdxDriverNotWinUsb, p2.WarningCodes);
    }

    [Fact]
    public void SinglePlayerIo4_Collapses2PWhen2PHasNoOwnDevices()
    {
        var snapshot = new HardwareStatusSnapshot(
            SerialPorts:
            [
                new("COM3", "Touch 1P", null, null),
                new("COM21", "LED 1P", null, null),
            ],
            HidDevices: [new("io4", null, 0x0CA3, 0x0021, "SEGA IO4")],
            UsbDevices: [],
            NonWinUsbPdxDevices: [],
            Config: new AquaMaiHardwareConfig(ModInstalled: true));

        var (p1, p2) = _resolver.Resolve(snapshot);

        Assert.True(p1.Connected);
        Assert.True(p1.Button.Connected);
        Assert.Equal("io4", p1.Button.Source);
        Assert.NotNull(p2);
        Assert.False(p2.Connected);
        Assert.False(p2.Button.Connected);
    }

    [Fact]
    public void DualPlayerIo4_Shows2PWhen2PHasOwnTouchPort()
    {
        var snapshot = new HardwareStatusSnapshot(
            SerialPorts:
            [
                new("COM3", "Touch 1P", null, null),
                new("COM4", "Touch 2P", null, null),
                new("COM21", "LED 1P", null, null),
                new("COM23", "LED 2P", null, null),
            ],
            HidDevices: [new("io4", null, 0x0CA3, 0x0021, "SEGA IO4")],
            UsbDevices: [],
            NonWinUsbPdxDevices: [],
            Config: new AquaMaiHardwareConfig(ModInstalled: true));

        var (_, p2) = _resolver.Resolve(snapshot);

        Assert.NotNull(p2);
        Assert.True(p2.Connected);
        Assert.True(p2.Button.Connected);
        Assert.Equal("io4", p2.Button.Source);
        Assert.True(p2.Touch.Connected);
        Assert.Equal("COM4", p2.Touch.PortOrId);
        Assert.True(p2.Led.Connected);
        Assert.Equal("COM23", p2.Led.PortOrId);
    }

    [Fact]
    public void ModNotInstalled_IgnoresStaleCustomDeviceConfig()
    {
        var snapshot = new HardwareStatusSnapshot(
            SerialPorts: [new("COM3", "Touch 1P", null, null)],
            HidDevices: [new("io4", null, 0x0CA3, 0x0021, "SEGA IO4")],
            UsbDevices: [new("npro", "1P", 0x2E3C, 0x5751, "NoronDX GAME (1P)", "SN001", "1.2")],
            NonWinUsbPdxDevices: [],
            Config: new AquaMaiHardwareConfig(
                ModInstalled: false,
                AdxHidEnabled: true,
                TouchPort1p: "COM99",
                LedPort1p: "COM88",
                DisableIo4_1p: true));

        var (p1, p2) = _resolver.Resolve(snapshot);

        Assert.True(p1.Connected);
        Assert.False(p1.Merged);
        Assert.Equal("io4", p1.Button.Source);
        Assert.Equal("COM3", p1.Touch.PortOrId);
        Assert.Equal("COM21", p1.Led.PortOrId);
        Assert.False(p1.Led.Connected);
        Assert.NotNull(p2);
        Assert.False(p2.Connected);
    }

    [Fact]
    public void NoDevicesConnected_ReportsDisconnectedForBothPlayers()
    {
        var snapshot = new HardwareStatusSnapshot(
            SerialPorts: [],
            HidDevices: [],
            UsbDevices: [],
            NonWinUsbPdxDevices: [],
            Config: new AquaMaiHardwareConfig(ModInstalled: true));

        var (p1, p2) = _resolver.Resolve(snapshot);

        Assert.False(p1.Connected);
        Assert.NotNull(p2);
        Assert.False(p2.Connected);
        Assert.Empty(p1.WarningCodes);
        Assert.Empty(p2.WarningCodes);
    }

    [Fact]
    public void SinglePlayerEnabled_Hides2PWhenDisconnected()
    {
        var snapshot = new HardwareStatusSnapshot(
            SerialPorts: [new("COM3", "Touch 1P", null, null)],
            HidDevices: [new("io4", null, 0x0CA3, 0x0021, "SEGA IO4")],
            UsbDevices: [],
            NonWinUsbPdxDevices: [],
            Config: new AquaMaiHardwareConfig(ModInstalled: true, SinglePlayerEnabled: true));

        var (p1, p2) = _resolver.Resolve(snapshot);

        Assert.True(p1.Connected);
        Assert.Null(p2);
    }

    [Fact]
    public void SinglePlayerEnabled_Shows2PWhenConnected()
    {
        var snapshot = new HardwareStatusSnapshot(
            SerialPorts: [new("COM4", "Touch 2P", null, null)],
            HidDevices: [],
            UsbDevices: [],
            NonWinUsbPdxDevices: [],
            Config: new AquaMaiHardwareConfig(ModInstalled: true, SinglePlayerEnabled: true));

        var (_, p2) = _resolver.Resolve(snapshot);

        Assert.NotNull(p2);
        Assert.True(p2.Connected);
    }

    [Fact]
    public void SinglePlayerEnabled_Shows2PWhenHasWarning()
    {
        var snapshot = new HardwareStatusSnapshot(
            SerialPorts: [],
            HidDevices: [],
            UsbDevices: [],
            NonWinUsbPdxDevices: [new("SN-2P", "2.2")],
            Config: new AquaMaiHardwareConfig(
                ModInstalled: true,
                SinglePlayerEnabled: true,
                PdxTouchEnabled: true,
                PdxPath1p: "SN-1P",
                PdxPath2p: "2.2"));

        var (_, p2) = _resolver.Resolve(snapshot);

        Assert.NotNull(p2);
        Assert.False(p2.Connected);
        Assert.Contains(HardwareStatusResolver.WarningPdxDriverNotWinUsb, p2.WarningCodes);
    }
}
