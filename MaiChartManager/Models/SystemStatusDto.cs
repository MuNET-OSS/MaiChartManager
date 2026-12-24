namespace MaiChartManager.Models;

public record HardwareSlotStatusDto(
    bool Connected,
    bool Warning,
    string Source,        // "npro" | "maimoller" | "adx" | "io4" | "pdx" | "serial" | "none"
    string? PortOrId,     // 串口号如 "COM3"/"COM21"，或 PDX 序列号/端口链
    string? DeviceName,   // 友好设备名
    string? VidPid,       // 例如 "2E3C:5750"
    string? WarningCode   // 例如 "pdx_driver_not_winusb"
);

public record PlayerHardwareStatusDto(
    bool Connected,
    bool Merged,
    string? MergedSource,     // "npro" | "maimoller"
    string? MergedDeviceName,
    string? MergedVidPid,
    HardwareSlotStatusDto Button,
    HardwareSlotStatusDto Touch,
    HardwareSlotStatusDto Led,
    string[] WarningCodes
);

public record SystemStatusDto(
    bool SinmaiRunning,
    int? SinmaiPid,
    bool? SinmaiPathMatchesCurrent,
    string GamePath,
    bool HardwareAvailable,
    PlayerHardwareStatusDto? Player1,
    PlayerHardwareStatusDto? Player2
);
