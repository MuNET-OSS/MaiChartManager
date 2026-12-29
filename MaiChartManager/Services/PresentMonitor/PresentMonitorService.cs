using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Channels;
using MaiChartManager.Models;

namespace MaiChartManager.Services.PresentMonitor;

/// <summary>
/// Windows 性能监控服务：管理 PresentMon 采集生命周期（免 UAC 直启或提权 worker）、
/// 窗口/显示事件监听、呈现模式去抖与毛刺合并、前台占比统计以及 SSE 广播。
/// </summary>
public sealed class PresentMonitorService(ILogger<PresentMonitorService> logger) : IPresentMonitorService, IAsyncDisposable
{
    private const int MaxEvents = 500;
    private const double DebounceMinMs = 200.0;
    private const int DebounceMinFrames = 10;
    private const long GlitchThrottleMs = 3000;
    private const long FpsStaleTimeoutMs = 2000;

    private static readonly int? CurrentWindowsBuild = OperatingSystem.IsWindows()
        ? Environment.OSVersion.Version.Build
        : null;

    private readonly object _stateLock = new();
    private readonly SemaphoreSlim _lifecycleLock = new(1, 1);
    private readonly List<Channel<PresentMonitorSnapshotDto>> _subscribers = [];
    private readonly Queue<PresentMonitorEventDto> _events = new(MaxEvents);
    private readonly Dictionary<string, ModeAccumulator> _foregroundStats = new(StringComparer.Ordinal);
    private readonly Queue<(long TickMs, double FrameMs)> _fpsWindow = new();
    private readonly PresentLatencyTracker _latencyTracker = new();

    private long _nextEventId = 1;
    private bool _running;
    private bool _starting;
    private bool _stopRequested;
    private string? _lastError;

    private bool _sinmaiRunning;
    private int? _sinmaiPid;
    private WindowContextDto? _windowContext;

    private string? _committedMode;
    private PresentModeCategory _committedCategory = PresentModeCategory.Unknown;
    private string? _presentRuntime;
    private bool? _allowsTearing;

    // 去抖状态：防止切屏/启动瞬间的 1~3 帧回退刷屏
    private string? _pendingMode;
    private PresentModeCategory _pendingCategory = PresentModeCategory.Unknown;
    private long _pendingStartTickMs;
    private int _pendingFrames;
    private long _lastGlitchEventTickMs;

    private long _lastFrameTickMs;
    private double _foregroundTotalSeconds;

    private CancellationTokenSource? _sessionCts;
    private Task? _directRunnerTask;
    private Task? _pipeReaderTask;
    private Task? _tickTask;
    private NamedPipeServerStream? _pipeServer;
    private StreamWriter? _pipeWriter;
    private Process? _workerProcess;
    private WindowsWindowEventWatcher? _windowWatcher;

    private sealed class ModeAccumulator
    {
        public required PresentModeCategory Category { get; init; }
        public double DurationSeconds { get; set; }
        public long FrameCount { get; set; }
        public double DisplayLatencySumMs { get; set; }
        public long DisplayLatencyFrameCount { get; set; }
    }

    public PresentMonitorSnapshotDto GetSnapshot()
    {
        lock (_stateLock)
        {
            return BuildSnapshotLocked();
        }
    }

    public async Task<PresentMonitorStartResultDto> StartAsync(CancellationToken ct = default)
    {
        await _lifecycleLock.WaitAsync(ct);
        try
        {
            lock (_stateLock)
            {
                if (_running)
                    return new PresentMonitorStartResultDto(Started: false, AlreadyRunning: true, Cancelled: false, Error: null);

                _starting = true;
                _lastError = null;
                BroadcastLocked();
            }

            var presentMonExe = Path.Combine(StaticSettings.exeDir, "PresentMon.exe");
            if (!File.Exists(presentMonExe))
            {
                var err = "PresentMon.exe not found";
                FailStart(err);
                return new PresentMonitorStartResultDto(false, false, false, err);
            }

            ResetRuntimeState();
            CancellationToken sessionCt;
            lock (_stateLock)
            {
                _stopRequested = false;
                _sessionCts = new CancellationTokenSource();
                sessionCt = _sessionCts.Token;
            }

            try
            {
                if (Win32JobObject.HasEtwPrivilege())
                {
                    await StartDirectAsync(presentMonExe, sessionCt);
                }
                else
                {
                    var startResult = await StartElevatedWorkerAsync(sessionCt);
                    if (!startResult.Started)
                    {
                        await CleanupSessionInternalAsync();
                        if (!startResult.Cancelled && startResult.Error != null)
                        {
                            lock (_stateLock)
                            {
                                _lastError = startResult.Error;
                                AppendEventLocked(PresentMonitorEventKind.Monitor, PresentMonitorEventLevel.Warning,
                                    "monitor_error", new Dictionary<string, string> { ["message"] = startResult.Error });
                                BroadcastLocked();
                            }
                        }
                        return startResult;
                    }
                }
            }
            catch (OperationCanceledException) when (IsStopRequested())
            {
                // 主动调用 StopAsync 取消启动时静默结束，不写入误导性的采集错误
                await CleanupSessionInternalAsync();
                return new PresentMonitorStartResultDto(Started: false, AlreadyRunning: false, Cancelled: true, Error: null);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "启动性能监控失败");
                await CleanupSessionInternalAsync();
                FailStart(ex.Message);
                return new PresentMonitorStartResultDto(false, false, false, ex.Message);
            }

            lock (_stateLock)
            {
                _running = true;
                _starting = false;
                _lastError = null;
                AppendEventLocked(PresentMonitorEventKind.Monitor, PresentMonitorEventLevel.Neutral, "monitor_started");
                BroadcastLocked();
            }

            StartWindowWatcher();
            _tickTask = Task.Run(() => PeriodicBroadcastLoopAsync(sessionCt), CancellationToken.None);
            return new PresentMonitorStartResultDto(Started: true, AlreadyRunning: false, Cancelled: false, Error: null);
        }
        finally
        {
            lock (_stateLock)
            {
                var wasStarting = _starting;
                _starting = false;
                if (wasStarting)
                    BroadcastLocked();
            }
            _lifecycleLock.Release();
        }
    }

    private async Task StartDirectAsync(string presentMonExe, CancellationToken sessionCt)
    {
        var readyTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var ready = false;

        _directRunnerTask = Task.Run(async () =>
        {
            try
            {
                await PresentMonRunner.RunAsync(
                    presentMonExe,
                    onReady: () =>
                    {
                        ready = true;
                        readyTcs.TrySetResult();
                    },
                    onFrame: HandleFrameSample,
                    onError: HandleCollectorError,
                    ct: sessionCt,
                    onWarning: msg => logger.LogWarning("PresentMon: {Message}", msg));
            }
            catch (Exception ex)
            {
                readyTcs.TrySetException(ex);
                HandleCollectorError(ex.Message);
            }
            finally
            {
                // 未达成 ready 前的失败由 readyTcs 回传给 StartAsync 统一清理，避免误触发取消标记
                if (ready && !sessionCt.IsCancellationRequested)
                {
                    _ = Task.Run(StopAfterUnexpectedExitAsync);
                }
            }
        }, CancellationToken.None);

        await readyTcs.Task.WaitAsync(TimeSpan.FromSeconds(5), sessionCt);
    }

    private async Task<PresentMonitorStartResultDto> StartElevatedWorkerAsync(CancellationToken sessionCt)
    {
        var exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath))
            return new PresentMonitorStartResultDto(false, false, false, "Unable to determine executable path");

        var pipeName = $"mcm-presentmon-{Guid.NewGuid():N}";
        _pipeServer = new NamedPipeServerStream(
            pipeName,
            PipeDirection.InOut,
            maxNumberOfServerInstances: 1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous);

        var parentPid = Environment.ProcessId;
        var psi = new ProcessStartInfo
        {
            FileName = exePath,
            Arguments = $"{PresentMonitorWorker.WorkerArg} --pipe {pipeName} --parent-pid {parentPid}",
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden,
        };

        try
        {
            _workerProcess = Process.Start(psi);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            // 用户取消 UAC 弹窗
            return new PresentMonitorStartResultDto(Started: false, AlreadyRunning: false, Cancelled: true, Error: null);
        }

        if (_workerProcess == null)
            return new PresentMonitorStartResultDto(false, false, false, "Failed to start elevated worker");

        var waitReadyTcs = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var ready = false;

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(sessionCt);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(8));

        try
        {
            await _pipeServer.WaitForConnectionAsync(timeoutCts.Token);
        }
        catch (OperationCanceledException)
        {
            if (IsStopRequested())
                return new PresentMonitorStartResultDto(Started: false, AlreadyRunning: false, Cancelled: true, Error: null);
            return new PresentMonitorStartResultDto(false, false, false, "Timed out waiting for elevated worker connection");
        }

        _pipeWriter = new StreamWriter(_pipeServer, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };

        _pipeReaderTask = Task.Run(async () =>
        {
            try
            {
                using var reader = new StreamReader(_pipeServer, new UTF8Encoding(false), leaveOpen: true);
                while (!sessionCt.IsCancellationRequested)
                {
                    var line = await reader.ReadLineAsync(sessionCt);
                    if (line == null)
                        break;

                    if (string.Equals(line, "READY", StringComparison.Ordinal))
                    {
                        ready = true;
                        waitReadyTcs.TrySetResult(null);
                        continue;
                    }

                    if (line.StartsWith("FRAME\t", StringComparison.Ordinal))
                    {
                        if (TryParseWorkerFrame(line, out var sample))
                            HandleFrameSample(sample);
                        continue;
                    }

                    if (line.StartsWith("ERROR\t", StringComparison.Ordinal))
                    {
                        var err = line[6..].Trim();
                        if (!waitReadyTcs.Task.IsCompleted)
                            waitReadyTcs.TrySetResult(err);
                        HandleCollectorError(err);
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                if (!waitReadyTcs.Task.IsCompleted)
                    waitReadyTcs.TrySetResult(ex.Message);
            }
            finally
            {
                waitReadyTcs.TrySetResult("Worker pipe closed before ready");
                // 未达成 ready 前的断连交由 waitReadyTcs 回传错误，避免触发内部停机误标为用户取消
                if (ready && !sessionCt.IsCancellationRequested)
                {
                    _ = Task.Run(StopAfterUnexpectedExitAsync);
                }
            }
        }, CancellationToken.None);

        try
        {
            var err = await waitReadyTcs.Task.WaitAsync(timeoutCts.Token);
            if (IsStopRequested())
                return new PresentMonitorStartResultDto(Started: false, AlreadyRunning: false, Cancelled: true, Error: null);
            if (err != null)
                return new PresentMonitorStartResultDto(false, false, false, err);
        }
        catch (OperationCanceledException)
        {
            if (IsStopRequested())
                return new PresentMonitorStartResultDto(Started: false, AlreadyRunning: false, Cancelled: true, Error: null);
            return new PresentMonitorStartResultDto(false, false, false, "Timed out waiting for PresentMon initialization");
        }

        return new PresentMonitorStartResultDto(Started: true, AlreadyRunning: false, Cancelled: false, Error: null);
    }

    private static bool TryParseWorkerFrame(string line, out PresentFrameSample sample)
    {
        sample = default;
        var parts = line.Split('\t');
        if (parts.Length < 6) return false;

        int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var pid);
        var mode = parts[2];
        var runtime = parts[3];
        bool? tearing = parts[4] switch { "1" => true, "0" => false, _ => null };
        double? msBetween = double.TryParse(parts[5], NumberStyles.Float, CultureInfo.InvariantCulture, out var ms) && double.IsFinite(ms)
            ? ms
            : null;
        double? msUntilDisplayed = parts.Length > 6 &&
            double.TryParse(parts[6], NumberStyles.Float, CultureInfo.InvariantCulture, out var displayedMs) &&
            double.IsFinite(displayedMs) &&
            displayedMs > 0
                ? displayedMs
                : null;

        if (string.IsNullOrEmpty(mode))
            return false;

        sample = new PresentFrameSample(pid, mode, runtime, tearing, msBetween, msUntilDisplayed);
        return true;
    }

    public async Task StopAsync()
    {
        lock (_stateLock)
        {
            _stopRequested = true;
        }
        // 先取消活跃会话令牌，让处于管道连接/就绪等待中的 StartAsync 尽快释放生命周期锁
        CancelActiveSession();
        await _lifecycleLock.WaitAsync().ConfigureAwait(false);
        try
        {
            await StopCoreLockedAsync().ConfigureAwait(false);
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    private async Task StopAfterUnexpectedExitAsync()
    {
        // 采集器异常退出触发的内部停机不设置 _stopRequested，也不提前取消启动阶段的令牌
        await _lifecycleLock.WaitAsync().ConfigureAwait(false);
        try
        {
            bool shouldStop;
            lock (_stateLock)
            {
                shouldStop = _running;
            }
            if (!shouldStop)
                return;
            await StopCoreLockedAsync().ConfigureAwait(false);
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    private bool IsStopRequested()
    {
        lock (_stateLock)
        {
            return _stopRequested;
        }
    }

    private async Task StopCoreLockedAsync()
    {
        var wasRunning = false;
        lock (_stateLock)
        {
            wasRunning = _running;
            _running = false;
            _starting = false;
        }

        await CleanupSessionInternalAsync().ConfigureAwait(false);

        lock (_stateLock)
        {
            _sinmaiRunning = false;
            _sinmaiPid = null;
            _windowContext = null;
            _committedMode = null;
            _committedCategory = PresentModeCategory.Unknown;
            _presentRuntime = null;
            _allowsTearing = null;
            _pendingMode = null;
            _pendingFrames = 0;
            _fpsWindow.Clear();
            _latencyTracker.ResetRealtime();
            _lastFrameTickMs = 0;

            if (wasRunning)
                AppendEventLocked(PresentMonitorEventKind.Monitor, PresentMonitorEventLevel.Neutral, "monitor_stopped");
            BroadcastLocked();
        }
    }

    private void CancelActiveSession()
    {
        CancellationTokenSource? cts;
        lock (_stateLock)
        {
            cts = _sessionCts;
        }

        try
        {
            cts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // 并发清理可能已释放令牌源
        }
    }

    private async Task CleanupSessionInternalAsync()
    {
        try
        {
            if (_pipeWriter != null)
            {
                await _pipeWriter.WriteLineAsync("STOP");
                await _pipeWriter.FlushAsync();
            }
        }
        catch { }

        CancellationTokenSource? cts;
        lock (_stateLock)
        {
            cts = _sessionCts;
            _sessionCts = null;
        }
        if (cts != null)
        {
            try { await cts.CancelAsync(); } catch { }
            cts.Dispose();
        }

        _pipeWriter?.Dispose();
        _pipeWriter = null;
        _pipeServer?.Dispose();
        _pipeServer = null;

        _windowWatcher?.Dispose();
        _windowWatcher = null;

        if (_directRunnerTask != null)
        {
            try { await _directRunnerTask.WaitAsync(TimeSpan.FromSeconds(1)); } catch { }
            _directRunnerTask = null;
        }
        if (_pipeReaderTask != null)
        {
            try { await _pipeReaderTask.WaitAsync(TimeSpan.FromSeconds(1)); } catch { }
            _pipeReaderTask = null;
        }
        if (_tickTask != null)
        {
            try { await _tickTask.WaitAsync(TimeSpan.FromSeconds(1)); } catch { }
            _tickTask = null;
        }

        if (_workerProcess != null)
        {
            try
            {
                // 提权 worker 无法被普通权限进程跨权限 Kill，仅放宽等待时间以匹配其优雅清理耗时
                if (!_workerProcess.HasExited)
                    _workerProcess.WaitForExit(1500);
            }
            catch { }
            _workerProcess.Dispose();
            _workerProcess = null;
        }
    }

    public void ClearEvents()
    {
        lock (_stateLock)
        {
            _events.Clear();
            _foregroundStats.Clear();
            _foregroundTotalSeconds = 0;
            _latencyTracker.ClearAll();
            BroadcastLocked();
        }
    }

    public async IAsyncEnumerable<PresentMonitorSnapshotDto> SubscribeAsync(
        [EnumeratorCancellation] CancellationToken ct)
    {
        var channel = Channel.CreateBounded<PresentMonitorSnapshotDto>(new BoundedChannelOptions(4)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false,
        });

        PresentMonitorSnapshotDto initial;
        lock (_stateLock)
        {
            _subscribers.Add(channel);
            initial = BuildSnapshotLocked();
        }

        try
        {
            yield return initial;
            await foreach (var snapshot in channel.Reader.ReadAllAsync(ct))
            {
                yield return snapshot;
            }
        }
        finally
        {
            lock (_stateLock)
            {
                _subscribers.Remove(channel);
            }
        }
    }

    private void StartWindowWatcher()
    {
        _windowWatcher?.Dispose();
        _windowWatcher = new WindowsWindowEventWatcher(new WindowWatcherCallbacks
        {
            OnProcessStarted = pid =>
            {
                lock (_stateLock)
                {
                    _sinmaiRunning = true;
                    _sinmaiPid = pid;
                    AppendEventLocked(PresentMonitorEventKind.Process, PresentMonitorEventLevel.Neutral,
                        "process_started", new Dictionary<string, string> { ["pid"] = pid.ToString(CultureInfo.InvariantCulture) });
                    BroadcastLocked();
                }
            },
            OnProcessExited = pid =>
            {
                lock (_stateLock)
                {
                    _sinmaiRunning = false;
                    _sinmaiPid = null;
                    _windowContext = null;
                    _committedMode = null;
                    _committedCategory = PresentModeCategory.Unknown;
                    _presentRuntime = null;
                    _allowsTearing = null;
                    _pendingMode = null;
                    _pendingFrames = 0;
                    _fpsWindow.Clear();
                    _latencyTracker.ResetRealtime();
                    _lastFrameTickMs = 0;

                    AppendEventLocked(PresentMonitorEventKind.Process, PresentMonitorEventLevel.Neutral,
                        "process_exited", new Dictionary<string, string> { ["pid"] = pid.ToString(CultureInfo.InvariantCulture) });
                    BroadcastLocked();
                }
            },
            OnWindowStateChanged = ctx =>
            {
                lock (_stateLock)
                {
                    var prevFg = _windowContext?.IsForeground ?? false;
                    var prevDisplay = _windowContext?.Display;
                    _windowContext = ctx;

                    if (_sinmaiRunning && ctx.IsForeground != prevFg)
                    {
                        if (ctx.IsForeground)
                        {
                            AppendEventLocked(PresentMonitorEventKind.Window, PresentMonitorEventLevel.Info,
                                "window_foreground", new Dictionary<string, string>
                                {
                                    ["display"] = FormatDisplaySummary(ctx.Display),
                                    ["windowMode"] = ctx.WindowMode,
                                });
                        }
                        else
                        {
                            AppendEventLocked(PresentMonitorEventKind.Window, PresentMonitorEventLevel.Info,
                                "window_background", new Dictionary<string, string>
                                {
                                    ["foregroundProcess"] = ctx.ForegroundProcessName ?? "",
                                });
                        }
                    }
                    else if (_sinmaiRunning && prevDisplay != null && ctx.Display != null &&
                             !string.Equals(prevDisplay.DeviceName, ctx.Display.DeviceName, StringComparison.OrdinalIgnoreCase))
                    {
                        AppendEventLocked(PresentMonitorEventKind.Display, PresentMonitorEventLevel.Accent,
                            "display_changed", new Dictionary<string, string>
                            {
                                ["display"] = FormatDisplaySummary(ctx.Display),
                            });
                    }

                    BroadcastLocked();
                }
            },
            OnDisplayChanged = display =>
            {
                lock (_stateLock)
                {
                    if (_windowContext != null)
                        _windowContext = _windowContext with { Display = display };

                    AppendEventLocked(PresentMonitorEventKind.Display, PresentMonitorEventLevel.Accent,
                        "display_changed", new Dictionary<string, string>
                        {
                            ["display"] = FormatDisplaySummary(display),
                        });
                    BroadcastLocked();
                }
            },
        });
        _windowWatcher.Start();
    }

    private void HandleFrameSample(PresentFrameSample sample)
    {
        var nowTick = Environment.TickCount64;
        var category = ClassifyPresentMode(sample.PresentMode);
        var stateChanged = false;

        lock (_stateLock)
        {
            if (!_running) return;

            if (sample.Pid > 0 && !_sinmaiRunning)
            {
                _sinmaiRunning = true;
                _sinmaiPid = sample.Pid;
                stateChanged = true;
            }

            if (!string.IsNullOrEmpty(sample.PresentRuntime))
                _presentRuntime = sample.PresentRuntime;
            if (sample.AllowsTearing.HasValue)
                _allowsTearing = sample.AllowsTearing;

            var nowUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            _latencyTracker.RecordSample(nowTick, nowUnixMs, sample.MsUntilDisplayed, category);

            // 滑动窗口计算 FPS 与平均帧时间
            if (sample.MsBetweenPresents is > 0 and <= 1000)
            {
                var frameMs = sample.MsBetweenPresents.Value;
                _fpsWindow.Enqueue((nowTick, frameMs));
                while (_fpsWindow.Count > 0 && nowTick - _fpsWindow.Peek().TickMs > 1000)
                    _fpsWindow.Dequeue();

                // 仅在 Sinmai 处于前台期间累计各呈现模式耗时与占比，避免切回 MCM 污染结果
                if (_windowContext?.IsForeground == true)
                {
                    var dtSeconds = frameMs / 1000.0;
                    _foregroundTotalSeconds += dtSeconds;
                    if (!_foregroundStats.TryGetValue(sample.PresentMode, out var acc))
                    {
                        acc = new ModeAccumulator { Category = category };
                        _foregroundStats[sample.PresentMode] = acc;
                    }
                    acc.DurationSeconds += dtSeconds;
                    acc.FrameCount++;
                    if (sample.MsUntilDisplayed is > 0 and <= PresentLatencyTracker.MaxValidLatencyMs)
                    {
                        acc.DisplayLatencySumMs += sample.MsUntilDisplayed.Value;
                        acc.DisplayLatencyFrameCount++;
                    }
                }
                _lastFrameTickMs = nowTick;
            }

            // 呈现模式去抖与瞬时毛刺合并
            if (_committedMode == null)
            {
                _committedMode = sample.PresentMode;
                _committedCategory = category;
                AppendEventLocked(
                    PresentMonitorEventKind.PresentMode,
                    category == PresentModeCategory.HardwareDirect ? PresentMonitorEventLevel.Success : PresentMonitorEventLevel.Warning,
                    "present_mode_changed",
                    new Dictionary<string, string>
                    {
                        ["mode"] = sample.PresentMode,
                        ["category"] = category.ToString(),
                        ["prevMode"] = "",
                    });
                stateChanged = true;
            }
            else if (string.Equals(sample.PresentMode, _committedMode, StringComparison.Ordinal))
            {
                if (_pendingMode != null)
                {
                    var durationMs = Math.Max(0, nowTick - _pendingStartTickMs);
                    if (_pendingFrames >= 2 && nowTick - _lastGlitchEventTickMs >= GlitchThrottleMs)
                    {
                        _lastGlitchEventTickMs = nowTick;
                        AppendEventLocked(
                            PresentMonitorEventKind.PresentMode,
                            PresentMonitorEventLevel.Warning,
                            "present_mode_glitch",
                            new Dictionary<string, string>
                            {
                                ["mode"] = _pendingMode,
                                ["frames"] = _pendingFrames.ToString(CultureInfo.InvariantCulture),
                                ["durationMs"] = durationMs.ToString(CultureInfo.InvariantCulture),
                            });
                        stateChanged = true;
                    }
                    _pendingMode = null;
                    _pendingFrames = 0;
                }
            }
            else
            {
                if (string.Equals(sample.PresentMode, _pendingMode, StringComparison.Ordinal))
                {
                    _pendingFrames++;
                }
                else
                {
                    _pendingMode = sample.PresentMode;
                    _pendingCategory = category;
                    _pendingStartTickMs = nowTick;
                    _pendingFrames = 1;
                }

                if (_pendingFrames >= DebounceMinFrames || nowTick - _pendingStartTickMs >= DebounceMinMs)
                {
                    var prevMode = _committedMode;
                    var nextMode = _pendingMode ?? sample.PresentMode;
                    _committedMode = nextMode;
                    _committedCategory = _pendingCategory;
                    _pendingMode = null;
                    _pendingFrames = 0;

                    AppendEventLocked(
                        PresentMonitorEventKind.PresentMode,
                        _committedCategory == PresentModeCategory.HardwareDirect ? PresentMonitorEventLevel.Success : PresentMonitorEventLevel.Warning,
                        "present_mode_changed",
                        new Dictionary<string, string>
                        {
                            ["mode"] = nextMode,
                            ["category"] = _committedCategory.ToString(),
                            ["prevMode"] = prevMode,
                        });
                    stateChanged = true;
                }
            }

            if (stateChanged)
                BroadcastLocked();
        }
    }

    private void HandleCollectorError(string message)
    {
        if (string.IsNullOrWhiteSpace(message)) return;
        logger.LogWarning("PresentMon: {Message}", message);
        lock (_stateLock)
        {
            _lastError = message;
            AppendEventLocked(PresentMonitorEventKind.Monitor, PresentMonitorEventLevel.Warning,
                "monitor_error", new Dictionary<string, string> { ["message"] = message });
            BroadcastLocked();
        }
    }

    private void FailStart(string message)
    {
        lock (_stateLock)
        {
            _running = false;
            _starting = false;
            _lastError = message;
            BroadcastLocked();
        }
    }

    private void ResetRuntimeState()
    {
        lock (_stateLock)
        {
            _sinmaiRunning = false;
            _sinmaiPid = null;
            _windowContext = null;
            _committedMode = null;
            _committedCategory = PresentModeCategory.Unknown;
            _presentRuntime = null;
            _allowsTearing = null;
            _pendingMode = null;
            _pendingFrames = 0;
            _fpsWindow.Clear();
            _latencyTracker.ResetRealtime();
            _lastFrameTickMs = 0;
            _lastGlitchEventTickMs = 0;
        }
    }

    private async Task PeriodicBroadcastLoopAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(500));
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                lock (_stateLock)
                {
                    if (_subscribers.Count == 0) continue;
                    BroadcastLocked();
                }
            }
        }
        catch (OperationCanceledException) { }
    }

    private void AppendEventLocked(
        PresentMonitorEventKind kind,
        PresentMonitorEventLevel level,
        string code,
        Dictionary<string, string>? @params = null)
    {
        if (_events.Count >= MaxEvents)
            _events.Dequeue();

        _events.Enqueue(new PresentMonitorEventDto(
            Id: _nextEventId++,
            TimestampMs: DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            Kind: kind,
            Level: level,
            Code: code,
            Params: @params));
    }

    private void BroadcastLocked()
    {
        if (_subscribers.Count == 0) return;
        var snapshot = BuildSnapshotLocked();
        foreach (var ch in _subscribers)
        {
            ch.Writer.TryWrite(snapshot);
        }
    }

    private PresentMonitorSnapshotDto BuildSnapshotLocked()
    {
        var nowTick = Environment.TickCount64;
        var isForeground = _windowContext?.IsForeground ?? false;

        var state = !_running
            ? PresentMonitorState.Stopped
            : !_sinmaiRunning
                ? PresentMonitorState.WaitingForGame
                : !isForeground
                    ? PresentMonitorState.Background
                    : _committedCategory switch
                    {
                        PresentModeCategory.HardwareDirect => PresentMonitorState.HardwareDirect,
                        PresentModeCategory.DwmComposed => PresentMonitorState.DwmComposed,
                        _ => PresentMonitorState.WaitingForGame,
                    };

        double? avgFrameMs = null;
        double? fps = null;
        if (_lastFrameTickMs > 0 && nowTick - _lastFrameTickMs <= FpsStaleTimeoutMs && _fpsWindow.Count > 0)
        {
            double sum = 0;
            foreach (var item in _fpsWindow)
                sum += item.FrameMs;
            avgFrameMs = Math.Round(sum / _fpsWindow.Count, 2);
            if (avgFrameMs > 0)
                fps = Math.Round(1000.0 / avgFrameMs.Value, 1);
        }

        var (avgDisplayLatencyMs, p95DisplayLatencyMs) = _latencyTracker.GetRealtimeStats(nowTick);
        var latencyHistory = _latencyTracker.GetHistorySnapshot(nowTick);

        double directSeconds = 0;
        var statsList = new List<PresentModeStatsDto>(_foregroundStats.Count);
        foreach (var (mode, acc) in _foregroundStats)
        {
            if (acc.Category == PresentModeCategory.HardwareDirect)
                directSeconds += acc.DurationSeconds;

            var pct = _foregroundTotalSeconds > 0
                ? Math.Round(acc.DurationSeconds / _foregroundTotalSeconds * 100.0, 1)
                : 0;
            double? modeAvgLatency = acc.DisplayLatencyFrameCount > 0
                ? Math.Round(acc.DisplayLatencySumMs / acc.DisplayLatencyFrameCount, 2)
                : null;
            statsList.Add(new PresentModeStatsDto(
                Mode: mode,
                Category: acc.Category,
                DurationSeconds: Math.Round(acc.DurationSeconds, 1),
                Percentage: pct,
                FrameCount: acc.FrameCount,
                AvgDisplayLatencyMs: modeAvgLatency));
        }
        statsList.Sort((a, b) => b.DurationSeconds.CompareTo(a.DurationSeconds));

        var directRatio = _foregroundTotalSeconds > 0
            ? Math.Round(directSeconds / _foregroundTotalSeconds * 100.0, 1)
            : 0;

        // 返回最新在前的事件列表，前端可直接渲染
        var eventsArray = _events.ToArray();
        Array.Reverse(eventsArray);

        return new PresentMonitorSnapshotDto(
            Available: true,
            OsBuild: CurrentWindowsBuild,
            Running: _running,
            Starting: _starting,
            State: state,
            SinmaiRunning: _sinmaiRunning,
            SinmaiPid: _sinmaiPid,
            SinmaiForeground: isForeground,
            CurrentPresentMode: _committedMode,
            CurrentCategory: _committedCategory,
            PresentRuntime: _presentRuntime,
            AllowsTearing: _allowsTearing,
            CurrentFps: fps,
            AvgFrameTimeMs: avgFrameMs,
            AvgDisplayLatencyMs: avgDisplayLatencyMs,
            P95DisplayLatencyMs: p95DisplayLatencyMs,
            LatencyHistory: latencyHistory,
            ForegroundTotalSeconds: Math.Round(_foregroundTotalSeconds, 1),
            ForegroundDirectRatio: directRatio,
            ForegroundModeStats: [.. statsList],
            Window: _windowContext,
            RecentEvents: eventsArray,
            LastError: _lastError);
    }

    private static PresentModeCategory ClassifyPresentMode(string mode)
    {
        if (mode.StartsWith("Hardware", StringComparison.OrdinalIgnoreCase))
            return PresentModeCategory.HardwareDirect;
        if (mode.StartsWith("Composed", StringComparison.OrdinalIgnoreCase))
            return PresentModeCategory.DwmComposed;
        return PresentModeCategory.Unknown;
    }

    private static string FormatDisplaySummary(DisplayContextDto? d)
    {
        if (d == null) return "";
        return $"#{d.DisplayIndex} {d.Width}x{d.Height}@{d.RefreshRateHz}Hz {d.OrientationDegrees}";
    }

    public async ValueTask DisposeAsync()
    {
        lock (_stateLock)
        {
            _stopRequested = true;
        }
        CancelActiveSession();
        // 若 StartAsync 正阻塞在 UAC 弹窗上无法及时放锁，直接放弃清理且不释放锁，
        // 避免停机卡死以及 StartAsync 后续 Release 抛出 ObjectDisposedException
        if (!await _lifecycleLock.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false))
            return;

        try
        {
            await StopCoreLockedAsync().ConfigureAwait(false);
        }
        finally
        {
            _lifecycleLock.Release();
        }
        _lifecycleLock.Dispose();
    }
}
