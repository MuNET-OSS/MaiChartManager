namespace MaiChartManager.Models;

public enum PresentModeCategory
{
    Unknown,
    HardwareDirect,
    DwmComposed,
}

public enum PresentMonitorEventKind
{
    Monitor,
    Process,
    Window,
    Display,
    PresentMode,
}

public enum PresentMonitorEventLevel
{
    Neutral,
    Success,
    Warning,
    Info,
    Accent,
}

public enum PresentMonitorState
{
    Stopped,
    WaitingForGame,
    Background,
    HardwareDirect,
    DwmComposed,
}

public record DisplayContextDto(
    string DeviceName,
    int DisplayIndex,
    int Width,
    int Height,
    int RefreshRateHz,
    int OrientationDegrees,
    bool IsPortrait,
    bool IsPrimary
);

public record WindowContextDto(
    bool IsForeground,
    string WindowMode,
    int Width,
    int Height,
    string? ForegroundProcessName,
    DisplayContextDto? Display
);

public record PresentModeStatsDto(
    string Mode,
    PresentModeCategory Category,
    double DurationSeconds,
    double Percentage,
    long FrameCount,
    double? AvgDisplayLatencyMs
);

public record DisplayLatencyPointDto(
    long TimestampMs,
    double AvgMs,
    double P95Ms,
    PresentModeCategory Category
);

public record PresentMonitorEventDto(
    long Id,
    long TimestampMs,
    PresentMonitorEventKind Kind,
    PresentMonitorEventLevel Level,
    string Code,
    Dictionary<string, string>? Params
);

public record PresentMonitorSnapshotDto(
    bool Available,
    int? OsBuild,
    bool Running,
    bool Starting,
    PresentMonitorState State,
    bool SinmaiRunning,
    int? SinmaiPid,
    bool SinmaiForeground,
    string? CurrentPresentMode,
    PresentModeCategory CurrentCategory,
    string? PresentRuntime,
    bool? AllowsTearing,
    double? CurrentFps,
    double? AvgFrameTimeMs,
    double? AvgDisplayLatencyMs,
    double? P95DisplayLatencyMs,
    DisplayLatencyPointDto[] LatencyHistory,
    double ForegroundTotalSeconds,
    double ForegroundDirectRatio,
    PresentModeStatsDto[] ForegroundModeStats,
    WindowContextDto? Window,
    PresentMonitorEventDto[] RecentEvents,
    string? LastError
);

public record PresentMonitorStartResultDto(
    bool Started,
    bool AlreadyRunning,
    bool Cancelled,
    string? Error
);
