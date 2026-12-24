using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using MaiChartManager.Models;
using Microsoft.Win32;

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
    private const uint EventSystemForeground = 0x0003;
    private const uint EventSystemMinimizeStart = 0x0016;
    private const uint EventSystemMinimizeEnd = 0x0017;
    private const uint EventObjectLocationChange = 0x800B;
    private const uint WinEventOutOfContext = 0x0000;
    private const int ObjIdWindow = 0;

    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint MonitorDefaultToNearest = 2;
    private const uint MonitorInfoPrimary = 1;
    private const int EnumCurrentSettings = -1;

    private const int DmOrientation0 = 0;
    private const int DmOrientation90 = 1;
    private const int DmOrientation180 = 2;
    private const int DmOrientation270 = 3;

    private delegate void WinEventDelegate(
        IntPtr hWinEventHook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime);

    private delegate bool EnumMonitorsDelegate(IntPtr hMonitor, IntPtr hdcMonitor, ref RECT lprcMonitor, IntPtr dwData);

    private delegate bool EnumWindowsDelegate(IntPtr hWnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MONITORINFOEXW
    {
        public uint cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string szDevice;
    }

    // 使用显式偏移避免 DEVMODEW 联合体与对齐差异导致的尺寸/字段错位
    [StructLayout(LayoutKind.Explicit, CharSet = CharSet.Unicode, Size = 220)]
    private struct DEVMODEW
    {
        [FieldOffset(68)]
        public ushort dmSize;
        [FieldOffset(76)]
        public int dmPositionX;
        [FieldOffset(80)]
        public int dmPositionY;
        [FieldOffset(84)]
        public uint dmDisplayOrientation;
        [FieldOffset(172)]
        public uint dmPelsWidth;
        [FieldOffset(176)]
        public uint dmPelsHeight;
        [FieldOffset(184)]
        public uint dmDisplayFrequency;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(
        uint eventMin,
        uint eventMax,
        IntPtr hmodWinEventProc,
        WinEventDelegate lpfnWinEventProc,
        uint idProcess,
        uint idThread,
        uint dwFlags);

    [DllImport("user32.dll")]
    private static extern bool UnhookWinEvent(IntPtr hWinEventHook);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsDelegate lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFOEXW lpmi);

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, EnumMonitorsDelegate lpfnEnum, IntPtr dwData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettingsExW(string lpszDeviceName, int iModeNum, ref DEVMODEW lpDevMode, uint dwFlags);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, int dwProcessId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageNameW(IntPtr hProcess, int dwFlags, StringBuilder lpExeName, ref int lpdwSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    private readonly WindowWatcherCallbacks _callbacks;
    private readonly ManualResetEventSlim _startedEvent = new(false);
    private Thread? _thread;
    private ApplicationContext? _appContext;
    private SynchronizationContext? _threadSyncContext;
    private WinEventDelegate? _winEventDelegate;
    private IntPtr _hookForeground;
    private IntPtr _hookMinimize;
    private IntPtr _hookLocation;
    private System.Windows.Forms.Timer? _pollTimer;
    private bool _disposed;

    private int? _sinmaiPid;
    private IntPtr _sinmaiHwnd;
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

        _hookForeground = SetWinEventHook(EventSystemForeground, EventSystemForeground, IntPtr.Zero, _winEventDelegate, 0, 0, WinEventOutOfContext);
        _hookMinimize = SetWinEventHook(EventSystemMinimizeStart, EventSystemMinimizeEnd, IntPtr.Zero, _winEventDelegate, 0, 0, WinEventOutOfContext);
        _hookLocation = SetWinEventHook(EventObjectLocationChange, EventObjectLocationChange, IntPtr.Zero, _winEventDelegate, 0, 0, WinEventOutOfContext);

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

            if (_hookForeground != IntPtr.Zero) UnhookWinEvent(_hookForeground);
            if (_hookMinimize != IntPtr.Zero) UnhookWinEvent(_hookMinimize);
            if (_hookLocation != IntPtr.Zero) UnhookWinEvent(_hookLocation);
            _hookForeground = IntPtr.Zero;
            _hookMinimize = IntPtr.Zero;
            _hookLocation = IntPtr.Zero;
            _winEventDelegate = null;
        }
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        _threadSyncContext?.Post(_ => EvaluateState(forceEmitDisplay: true), null);
    }

    private void HandleWinEvent(
        IntPtr hWinEventHook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime)
    {
        if (eventType == EventObjectLocationChange)
        {
            if (idObject != ObjIdWindow || _sinmaiPid == null)
                return;

            GetWindowThreadProcessId(hwnd, out var pid);
            if ((int)pid != _sinmaiPid.Value || IsConsoleWindow(hwnd))
                return;

            var now = Environment.TickCount64;
            if (now - _lastLocationEvalTick < 250)
                return;
            _lastLocationEvalTick = now;

            if (_sinmaiHwnd == IntPtr.Zero)
                _sinmaiHwnd = hwnd;

            EvaluateState(forceEmitDisplay: false);
            return;
        }

        if (eventType == EventSystemForeground)
        {
            if (_sinmaiPid != null)
            {
                GetWindowThreadProcessId(hwnd, out var fgPid);
                if ((int)fgPid == _sinmaiPid.Value && !IsConsoleWindow(hwnd))
                    _sinmaiHwnd = hwnd;
            }
            EvaluateState(forceEmitDisplay: false);
            return;
        }

        if (eventType is EventSystemMinimizeStart or EventSystemMinimizeEnd)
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
            var detectedHwnd = detectedPid != null ? FindGameMainWindow(detectedPid.Value) : IntPtr.Zero;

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
            else if (detectedHwnd != IntPtr.Zero)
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
        var fgHwnd = GetForegroundWindow();
        uint fgPid = 0;
        if (fgHwnd != IntPtr.Zero)
            GetWindowThreadProcessId(fgHwnd, out fgPid);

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

        var fgIsSinmaiConsole = fgPid == (uint)_sinmaiPid.Value && fgHwnd != IntPtr.Zero && IsConsoleWindow(fgHwnd);
        if (fgIsSinmaiConsole)
            fgProcessName = "Sinmai.exe (Console)";

        var isForeground = fgPid == (uint)_sinmaiPid.Value && fgHwnd != IntPtr.Zero && !fgIsSinmaiConsole;
        var targetHwnd = isForeground ? fgHwnd : _sinmaiHwnd;

        var width = 0;
        var height = 0;
        var windowMode = "unknown";
        DisplayContextDto? display = null;

        if (targetHwnd != IntPtr.Zero)
        {
            var hMon = MonitorFromWindow(targetHwnd, MonitorDefaultToNearest);
            if (hMon != IntPtr.Zero)
            {
                display = QueryDisplayContext(hMon, out var monRect);
                if (IsIconic(targetHwnd))
                {
                    windowMode = "minimized";
                }
                else if (GetWindowRect(targetHwnd, out var winRect))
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
        else if (fgHwnd != IntPtr.Zero)
        {
            // Sinmai 尚未上报主窗口句柄时暂取当前显示器用于展示变化
            var hMon = MonitorFromWindow(fgHwnd, MonitorDefaultToNearest);
            if (hMon != IntPtr.Zero)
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
        a.Width == b.Width &&
        a.Height == b.Height &&
        a.RefreshRateHz == b.RefreshRateHz &&
        a.OrientationDegrees == b.OrientationDegrees;

    private static bool WindowStateChangedSignificantly(WindowContextDto prev, WindowContextDto next)
    {
        if (prev.IsForeground != next.IsForeground) return true;
        if (!string.Equals(prev.WindowMode, next.WindowMode, StringComparison.Ordinal)) return true;
        if (prev.Display != null && next.Display != null && !DisplayEquals(prev.Display, next.Display)) return true;
        if ((prev.Display == null) != (next.Display == null)) return true;
        return false;
    }

    private static DisplayContextDto? QueryDisplayContext(IntPtr targetMonitor, out RECT targetRect)
    {
        targetRect = default;
        var allMonitors = new List<(IntPtr Handle, MONITORINFOEXW Info)>();

        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMon, IntPtr _, ref RECT _, IntPtr _) =>
        {
            var mi = new MONITORINFOEXW { cbSize = (uint)Marshal.SizeOf<MONITORINFOEXW>() };
            if (GetMonitorInfoW(hMon, ref mi))
                allMonitors.Add((hMon, mi));
            return true;
        }, IntPtr.Zero);

        // 主屏优先、其次按设备名稳定排序，保证多屏索引前后一致
        allMonitors.Sort((a, b) =>
        {
            var aPrimary = (a.Info.dwFlags & MonitorInfoPrimary) != 0 ? 0 : 1;
            var bPrimary = (b.Info.dwFlags & MonitorInfoPrimary) != 0 ? 0 : 1;
            var cmp = aPrimary.CompareTo(bPrimary);
            return cmp != 0 ? cmp : string.Compare(a.Info.szDevice, b.Info.szDevice, StringComparison.OrdinalIgnoreCase);
        });

        for (var i = 0; i < allMonitors.Count; i++)
        {
            if (allMonitors[i].Handle != targetMonitor) continue;
            var info = allMonitors[i].Info;
            targetRect = info.rcMonitor;

            var devMode = new DEVMODEW { dmSize = 220 };
            if (!EnumDisplaySettingsExW(info.szDevice, EnumCurrentSettings, ref devMode, 0))
                return null;

            var degrees = devMode.dmDisplayOrientation switch
            {
                DmOrientation90 => 90,
                DmOrientation180 => 180,
                DmOrientation270 => 270,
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
                IsPrimary: (info.dwFlags & MonitorInfoPrimary) != 0);
        }

        return null;
    }

    private static string GetWindowClassName(IntPtr hwnd)
    {
        var sb = new StringBuilder(128);
        var len = GetClassNameW(hwnd, sb, sb.Capacity);
        return len > 0 ? sb.ToString(0, len) : "";
    }

    private static bool IsConsoleWindow(IntPtr hwnd)
    {
        var className = GetWindowClassName(hwnd);
        return string.Equals(className, "ConsoleWindowClass", StringComparison.OrdinalIgnoreCase)
            || string.Equals(className, "PseudoConsoleWindow", StringComparison.OrdinalIgnoreCase)
            || string.Equals(className, "CASCADIA_HOSTING_WINDOW_CLASS", StringComparison.OrdinalIgnoreCase);
    }

    private static IntPtr FindGameMainWindow(int sinmaiPid)
    {
        var unityHwnd = IntPtr.Zero;
        var fallbackHwnd = IntPtr.Zero;

        EnumWindows((hwnd, _) =>
        {
            GetWindowThreadProcessId(hwnd, out var pid);
            if ((int)pid != sinmaiPid || IsConsoleWindow(hwnd))
                return true;

            var className = GetWindowClassName(hwnd);
            if (string.Equals(className, "UnityWndClass", StringComparison.OrdinalIgnoreCase))
            {
                unityHwnd = hwnd;
                return false;
            }

            if (fallbackHwnd == IntPtr.Zero && IsWindowVisible(hwnd))
                fallbackHwnd = hwnd;

            return true;
        }, IntPtr.Zero);

        return unityHwnd != IntPtr.Zero ? unityHwnd : fallbackHwnd;
    }

    private static string? TryGetProcessFileName(int pid)
    {
        var handle = OpenProcess(ProcessQueryLimitedInformation, false, pid);
        if (handle == IntPtr.Zero) return null;
        try
        {
            var sb = new StringBuilder(512);
            var size = sb.Capacity;
            if (!QueryFullProcessImageNameW(handle, 0, sb, ref size))
                return null;
            return Path.GetFileName(sb.ToString(0, size));
        }
        finally
        {
            CloseHandle(handle);
        }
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
