using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using MaiChartManager.Models;
using Microsoft.Win32;
using Vanara.PInvoke;

namespace MaiChartManager.Services.PresentMonitor;

internal sealed class WindowWatcherCallbacks
{
    public required Action<int> OnProcessStarted { get; init; }
    public required Action<int> OnProcessExited { get; init; }
    public required Action<WindowContextDto> OnWindowStateChanged { get; init; }
    public required Action<DisplayContextDto> OnDisplayChanged { get; init; }
}

/// <summary>
/// 在普通权限主进程内通过 out-of-context WinEventHook 监听前后台、窗口形态与显示器旋转/分辨率变化。
/// 不注入目标进程，无需管理员权限。
/// </summary>
internal sealed class WindowsWindowEventWatcher : IDisposable
{
    private const int ObjIdWindow = 0;
    private const uint ProcessQueryLimitedInformation = 0x1000;

    private readonly WindowWatcherCallbacks _callbacks;
    private readonly ManualResetEventSlim _startedEvent = new(false);
    private Thread? _thread;
    private ApplicationContext? _appContext;
    private SynchronizationContext? _threadSyncContext;
    private User32.WinEventProc? _winEventDelegate;
    private User32.HWINEVENTHOOK _hookForeground;
    private User32.HWINEVENTHOOK _hookMinimize;
    private User32.HWINEVENTHOOK _hookLocation;
    private System.Windows.Forms.Timer? _pollTimer;
    private bool _disposed;

    private int? _sinmaiPid;
    private HWND _sinmaiHwnd;
    private WindowContextDto? _lastWindowState;
    private DisplayContextDto? _lastDisplayState;
    private long _lastLocationEvalTick;

    public WindowsWindowEventWatcher(WindowWatcherCallbacks callbacks)
    {
        _callbacks = callbacks;
    }

    public void Start()
    {
        if (_thread != null) return;
        _thread = new Thread(ThreadEntry)
        {
            IsBackground = true,
            Name = "PresentMonitorWindowWatcher",
        };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        _startedEvent.Wait(TimeSpan.FromSeconds(3));
    }

    private void ThreadEntry()
    {
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        _threadSyncContext = SynchronizationContext.Current;
        _appContext = new ApplicationContext();
        _winEventDelegate = HandleWinEvent;

        _hookForeground = User32.SetWinEventHook(
            User32.EventConstants.EVENT_SYSTEM_FOREGROUND,
            User32.EventConstants.EVENT_SYSTEM_FOREGROUND,
            HINSTANCE.NULL,
            _winEventDelegate,
            0,
            0,
            User32.WINEVENT.WINEVENT_OUTOFCONTEXT);
        _hookMinimize = User32.SetWinEventHook(
            User32.EventConstants.EVENT_SYSTEM_MINIMIZESTART,
            User32.EventConstants.EVENT_SYSTEM_MINIMIZEEND,
            HINSTANCE.NULL,
            _winEventDelegate,
            0,
            0,
            User32.WINEVENT.WINEVENT_OUTOFCONTEXT);
        _hookLocation = User32.SetWinEventHook(
            User32.EventConstants.EVENT_OBJECT_LOCATIONCHANGE,
            User32.EventConstants.EVENT_OBJECT_LOCATIONCHANGE,
            HINSTANCE.NULL,
            _winEventDelegate,
            0,
            0,
            User32.WINEVENT.WINEVENT_OUTOFCONTEXT);

        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;

        _pollTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        _pollTimer.Tick += (_, _) => PollSinmaiAndState();
        _pollTimer.Start();

        PollSinmaiAndState();
        _startedEvent.Set();

        try
        {
            Application.Run(_appContext);
        }
        finally
        {
            _pollTimer.Stop();
            _pollTimer.Dispose();
            _pollTimer = null;

            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;

            if (!_hookForeground.IsNull) User32.UnhookWinEvent(_hookForeground);
            if (!_hookMinimize.IsNull) User32.UnhookWinEvent(_hookMinimize);
            if (!_hookLocation.IsNull) User32.UnhookWinEvent(_hookLocation);
            _hookForeground = User32.HWINEVENTHOOK.NULL;
            _hookMinimize = User32.HWINEVENTHOOK.NULL;
            _hookLocation = User32.HWINEVENTHOOK.NULL;
            _winEventDelegate = null;
        }
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        _threadSyncContext?.Post(_ => EvaluateState(forceEmitDisplay: true), null);
    }

    private void HandleWinEvent(
        User32.HWINEVENTHOOK hWinEventHook,
        uint eventType,
        HWND hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime)
    {
        if (eventType == User32.EventConstants.EVENT_OBJECT_LOCATIONCHANGE)
        {
            if (idObject != ObjIdWindow || _sinmaiPid == null)
                return;

            User32.GetWindowThreadProcessId(hwnd, out var pid);
            if ((int)pid != _sinmaiPid.Value || IsConsoleWindow(hwnd))
                return;

            var now = Environment.TickCount64;
            if (now - _lastLocationEvalTick < 250)
                return;
            _lastLocationEvalTick = now;

            if (_sinmaiHwnd.IsNull)
                _sinmaiHwnd = hwnd;

            EvaluateState(forceEmitDisplay: false);
            return;
        }

        if (eventType == User32.EventConstants.EVENT_SYSTEM_FOREGROUND)
        {
            if (_sinmaiPid != null)
            {
                User32.GetWindowThreadProcessId(hwnd, out var fgPid);
                if ((int)fgPid == _sinmaiPid.Value && !IsConsoleWindow(hwnd))
                    _sinmaiHwnd = hwnd;
            }
            EvaluateState(forceEmitDisplay: false);
            return;
        }

        if (eventType is User32.EventConstants.EVENT_SYSTEM_MINIMIZESTART or User32.EventConstants.EVENT_SYSTEM_MINIMIZEEND)
        {
            EvaluateState(forceEmitDisplay: false);
        }
    }

    private void PollSinmaiAndState()
    {
        try
        {
            var procs = Process.GetProcessesByName("Sinmai");
            int? detectedPid = null;
            try
            {
                if (procs.Length > 0)
                    detectedPid = procs[0].Id;
            }
            finally
            {
                foreach (var p in procs) p.Dispose();
            }

            // 不使用 Process.MainWindowHandle，以免指向 MelonLoader 的控制台窗口
            var detectedHwnd = detectedPid != null ? FindGameMainWindow(detectedPid.Value) : HWND.NULL;

            if (detectedPid != _sinmaiPid)
            {
                if (_sinmaiPid != null)
                    _callbacks.OnProcessExited(_sinmaiPid.Value);

                _sinmaiPid = detectedPid;
                _sinmaiHwnd = detectedHwnd;
                _lastWindowState = null;

                if (_sinmaiPid != null)
                    _callbacks.OnProcessStarted(_sinmaiPid.Value);
            }
            else if (!detectedHwnd.IsNull)
            {
                _sinmaiHwnd = detectedHwnd;
            }

            EvaluateState(forceEmitDisplay: false);
        }
        catch
        {
            // 轮询过程中进程可能随时退出
        }
    }

    private void EvaluateState(bool forceEmitDisplay)
    {
        var fgHwnd = User32.GetForegroundWindow();
        uint fgPid = 0;
        if (!fgHwnd.IsNull)
            User32.GetWindowThreadProcessId(fgHwnd, out fgPid);

        var fgProcessName = fgPid > 0 ? TryGetProcessFileName((int)fgPid) : null;

        if (_sinmaiPid == null)
        {
            var emptyCtx = new WindowContextDto(
                IsForeground: false,
                WindowMode: "unknown",
                Width: 0,
                Height: 0,
                ForegroundProcessName: fgProcessName,
                Display: null);

            if (_lastWindowState == null || _lastWindowState.IsForeground)
            {
                _lastWindowState = emptyCtx;
                _callbacks.OnWindowStateChanged(emptyCtx);
            }
            return;
        }

        var fgIsSinmaiConsole = fgPid == (uint)_sinmaiPid.Value && !fgHwnd.IsNull && IsConsoleWindow(fgHwnd);
        if (fgIsSinmaiConsole)
            fgProcessName = "Sinmai.exe (Console)";

        var isForeground = fgPid == (uint)_sinmaiPid.Value && !fgHwnd.IsNull && !fgIsSinmaiConsole;
        var targetHwnd = isForeground ? fgHwnd : _sinmaiHwnd;

        var width = 0;
        var height = 0;
        var windowMode = "unknown";
        DisplayContextDto? display = null;

        if (!targetHwnd.IsNull)
        {
            var hMon = User32.MonitorFromWindow(targetHwnd, User32.MonitorFlags.MONITOR_DEFAULTTONEAREST);
            if (!hMon.IsNull)
            {
                display = QueryDisplayContext(hMon, out var monRect);
                if (User32.IsIconic(targetHwnd))
                {
                    windowMode = "minimized";
                }
                else if (User32.GetWindowRect(targetHwnd, out var winRect))
                {
                    width = Math.Max(0, winRect.Right - winRect.Left);
                    height = Math.Max(0, winRect.Bottom - winRect.Top);

                    var coversMonitor =
                        Math.Abs(winRect.Left - monRect.Left) <= 2 &&
                        Math.Abs(winRect.Top - monRect.Top) <= 2 &&
                        Math.Abs(winRect.Right - monRect.Right) <= 2 &&
                        Math.Abs(winRect.Bottom - monRect.Bottom) <= 2;
                    windowMode = coversMonitor ? "fullscreen_borderless" : "windowed";
                }
            }
        }
        else if (!fgHwnd.IsNull)
        {
            // Sinmai 尚未上报主窗口句柄时暂取当前显示器用于展示变化
            var hMon = User32.MonitorFromWindow(fgHwnd, User32.MonitorFlags.MONITOR_DEFAULTTONEAREST);
            if (!hMon.IsNull)
                display = QueryDisplayContext(hMon, out _);
        }

        if (display != null && (_lastDisplayState == null || forceEmitDisplay || !DisplayEquals(_lastDisplayState, display)))
        {
            var shouldEmit = _lastDisplayState != null && !DisplayEquals(_lastDisplayState, display);
            _lastDisplayState = display;
            if (shouldEmit)
                _callbacks.OnDisplayChanged(display);
        }

        var nextWindow = new WindowContextDto(
            IsForeground: isForeground,
            WindowMode: windowMode,
            Width: width,
            Height: height,
            ForegroundProcessName: fgProcessName,
            Display: display);

        if (_lastWindowState == null || !WindowStateChangedSignificantly(_lastWindowState, nextWindow))
        {
            var isFirst = _lastWindowState == null;
            _lastWindowState = nextWindow;
            if (isFirst)
                _callbacks.OnWindowStateChanged(nextWindow);
            return;
        }

        _lastWindowState = nextWindow;
        _callbacks.OnWindowStateChanged(nextWindow);
    }

    private static bool DisplayEquals(DisplayContextDto a, DisplayContextDto b) =>
        string.Equals(a.DeviceName, b.DeviceName, StringComparison.OrdinalIgnoreCase) &&
        a.DisplayIndex == b.DisplayIndex &&
        a.Width == b.Width &&
        a.Height == b.Height &&
        a.RefreshRateHz == b.RefreshRateHz &&
        a.OrientationDegrees == b.OrientationDegrees &&
        a.IsPortrait == b.IsPortrait &&
        a.IsPrimary == b.IsPrimary;

    private static bool WindowStateChangedSignificantly(WindowContextDto prev, WindowContextDto next)
    {
        if (prev.IsForeground != next.IsForeground) return true;
        if (!string.Equals(prev.WindowMode, next.WindowMode, StringComparison.Ordinal)) return true;
        if (prev.Width != next.Width || prev.Height != next.Height) return true;
        if (prev.Display != null && next.Display != null && !DisplayEquals(prev.Display, next.Display)) return true;
        if ((prev.Display == null) != (next.Display == null)) return true;
        return false;
    }

    private static DisplayContextDto? QueryDisplayContext(HMONITOR targetMonitor, out RECT targetRect)
    {
        targetRect = default;
        var allMonitors = new List<(HMONITOR Handle, User32.MONITORINFOEX Info)>();

        User32.EnumDisplayMonitors(HDC.NULL, null, (hMon, _, _, _) =>
        {
            var mi = new User32.MONITORINFOEX { cbSize = (uint)Marshal.SizeOf<User32.MONITORINFOEX>() };
            if (User32.GetMonitorInfo(hMon, ref mi))
                allMonitors.Add((hMon, mi));
            return true;
        }, IntPtr.Zero);

        // 主屏优先、其次按设备名稳定排序，保证多屏索引前后一致
        allMonitors.Sort((a, b) =>
        {
            var aPrimary = a.Info.dwFlags.HasFlag(User32.MonitorInfoFlags.MONITORINFOF_PRIMARY) ? 0 : 1;
            var bPrimary = b.Info.dwFlags.HasFlag(User32.MonitorInfoFlags.MONITORINFOF_PRIMARY) ? 0 : 1;
            var cmp = aPrimary.CompareTo(bPrimary);
            return cmp != 0 ? cmp : string.Compare(a.Info.szDevice, b.Info.szDevice, StringComparison.OrdinalIgnoreCase);
        });

        for (var i = 0; i < allMonitors.Count; i++)
        {
            if (allMonitors[i].Handle != targetMonitor) continue;
            var info = allMonitors[i].Info;
            targetRect = info.rcMonitor;

            var devMode = new DEVMODE { dmSize = (ushort)Marshal.SizeOf<DEVMODE>() };
            if (!User32.EnumDisplaySettingsEx(info.szDevice, User32.ENUM_CURRENT_SETTINGS, ref devMode, 0))
                return null;

            var degrees = devMode.dmDisplayOrientation switch
            {
                DMDO.DMDO_90 => 90,
                DMDO.DMDO_180 => 180,
                DMDO.DMDO_270 => 270,
                _ => 0,
            };
            var width = (int)devMode.dmPelsWidth;
            var height = (int)devMode.dmPelsHeight;
            var isPortrait = degrees is 90 or 270 || height > width;

            return new DisplayContextDto(
                DeviceName: info.szDevice,
                DisplayIndex: i + 1,
                Width: width,
                Height: height,
                RefreshRateHz: (int)devMode.dmDisplayFrequency,
                OrientationDegrees: degrees,
                IsPortrait: isPortrait,
                IsPrimary: info.dwFlags.HasFlag(User32.MonitorInfoFlags.MONITORINFOF_PRIMARY));
        }

        return null;
    }

    private static string GetWindowClassName(HWND hwnd)
    {
        var sb = new StringBuilder(128);
        var len = User32.GetClassName(hwnd, sb, sb.Capacity);
        return len > 0 ? sb.ToString(0, len) : "";
    }

    private static bool IsConsoleWindow(HWND hwnd)
    {
        var className = GetWindowClassName(hwnd);
        return string.Equals(className, "ConsoleWindowClass", StringComparison.OrdinalIgnoreCase)
            || string.Equals(className, "PseudoConsoleWindow", StringComparison.OrdinalIgnoreCase)
            || string.Equals(className, "CASCADIA_HOSTING_WINDOW_CLASS", StringComparison.OrdinalIgnoreCase);
    }

    private static HWND FindGameMainWindow(int sinmaiPid)
    {
        var unityHwnd = HWND.NULL;
        var fallbackHwnd = HWND.NULL;

        User32.EnumWindows((hwnd, _) =>
        {
            User32.GetWindowThreadProcessId(hwnd, out var pid);
            if ((int)pid != sinmaiPid || IsConsoleWindow(hwnd))
                return true;

            var className = GetWindowClassName(hwnd);
            if (string.Equals(className, "UnityWndClass", StringComparison.OrdinalIgnoreCase))
            {
                unityHwnd = hwnd;
                return false;
            }

            if (fallbackHwnd.IsNull && User32.IsWindowVisible(hwnd))
                fallbackHwnd = hwnd;

            return true;
        }, IntPtr.Zero);

        return !unityHwnd.IsNull ? unityHwnd : fallbackHwnd;
    }

    private static string? TryGetProcessFileName(int pid)
    {
        using var handle = Kernel32.OpenProcess(new ACCESS_MASK(ProcessQueryLimitedInformation), false, (uint)pid);
        if (handle.IsInvalid) return null;

        var sb = new StringBuilder(512);
        var size = (uint)sb.Capacity;
        if (!Kernel32.QueryFullProcessImageName(handle, Kernel32.PROCESS_NAME.PROCESS_NAME_WIN32, sb, ref size))
            return null;

        return Path.GetFileName(sb.ToString(0, (int)size));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        var ctx = _threadSyncContext;
        if (ctx != null)
        {
            ctx.Post(_ => _appContext?.ExitThread(), null);
        }

        if (_thread != null && _thread.IsAlive)
        {
            _thread.Join(1500);
        }
        _thread = null;
        _startedEvent.Dispose();
    }
}
