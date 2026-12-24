using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace MaiChartManager.Services.PresentMonitor;

/// <summary>
/// 封装 Windows Job Object、ETW Session 清理与跨权限父进程退出等待句柄，
/// 确保 MCM 或 worker 崩溃/被强杀时 PresentMon.exe 与 ETW session 不会残留。
/// </summary>
internal sealed class Win32JobObject : IDisposable
{
    private const int JobObjectExtendedLimitInformation = 9;
    private const uint JobObjectLimitKillOnJobClose = 0x00002000;
    private const uint SynchronizeAccess = 0x00100000;
    private const uint EventTraceControlStop = 1;
    private const uint WnodeFlagTracedGuid = 0x00020000;
    private const int ErrorWmiInstanceNotFound = 4201;

    private IntPtr _handle;
    private bool _disposed;

    [StructLayout(LayoutKind.Sequential)]
    private struct JOBOBJECT_BASIC_LIMIT_INFORMATION
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize;
        public UIntPtr MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IO_COUNTERS
    {
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
    {
        public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
        public IO_COUNTERS IoInfo;
        public UIntPtr ProcessMemoryLimit;
        public UIntPtr JobMemoryLimit;
        public UIntPtr PeakProcessMemoryUsed;
        public UIntPtr PeakJobMemoryUsed;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateJobObjectW(IntPtr lpJobAttributes, string? lpName);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetInformationJobObject(
        IntPtr hJob,
        int jobObjectInformationClass,
        ref JOBOBJECT_EXTENDED_LIMIT_INFORMATION lpJobObjectInformation,
        uint cbJobObjectInformationLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AssignProcessToJobObject(IntPtr hJob, IntPtr hProcess);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, int dwProcessId);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int ControlTraceW(
        ulong traceHandle,
        string instanceName,
        byte[] properties,
        uint controlCode);

    public Win32JobObject()
    {
        _handle = CreateJobObjectW(IntPtr.Zero, null);
        if (_handle == IntPtr.Zero)
            throw new Win32Exception(Marshal.GetLastWin32Error(), "创建 Job Object 失败");

        var info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION
        {
            BasicLimitInformation = new JOBOBJECT_BASIC_LIMIT_INFORMATION
            {
                LimitFlags = JobObjectLimitKillOnJobClose,
            },
        };

        var size = (uint)Marshal.SizeOf<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>();
        if (!SetInformationJobObject(_handle, JobObjectExtendedLimitInformation, ref info, size))
        {
            var err = Marshal.GetLastWin32Error();
            CloseHandle(_handle);
            _handle = IntPtr.Zero;
            throw new Win32Exception(err, "配置 Job Object KILL_ON_JOB_CLOSE 失败");
        }
    }

    public void AssignProcess(Process process)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!AssignProcessToJobObject(_handle, process.Handle))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "将进程绑定到 Job Object 失败");
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_handle != IntPtr.Zero)
        {
            CloseHandle(_handle);
            _handle = IntPtr.Zero;
        }
    }

    /// <summary>
    /// 主动停止指定名称的 ETW 会话；会话不存在或无权限时静默忽略。
    /// </summary>
    public static void StopEtwSession(string sessionName)
    {
        try
        {
            // x64 EVENT_TRACE_PROPERTIES 头部固定 120 字节，后面预留 1024 字节存放 session 名称
            const int headerSize = 120;
            var buffer = new byte[headerSize + 1024];
            BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(0, 4), (uint)buffer.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(44, 4), WnodeFlagTracedGuid);
            BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(112, 4), headerSize); // LoggerNameOffset
            BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(116, 4), 0);          // LogFileNameOffset

            var result = ControlTraceW(0, sessionName, buffer, EventTraceControlStop);
            if (result != 0 && result != ErrorWmiInstanceNotFound)
            {
                // 权限不足等情况由上层重试或日志处理，这里不抛异常避免阻断退出流程
            }
        }
        catch
        {
            // 清理路径必须安全
        }
    }

    /// <summary>
    /// 判断当前进程是否具备直接启动 ETW 实时会话的权限（管理员或 Performance Log Users 组）。
    /// </summary>
    public static bool HasEtwPrivilege()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            if (principal.IsInRole(WindowsBuiltInRole.Administrator))
                return true;

            var perfLogUsersSid = new SecurityIdentifier(WellKnownSidType.BuiltinPerformanceLoggingUsersSid, null);
            return principal.IsInRole(perfLogUsersSid);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 以最小 SYNCHRONIZE 权限打开父进程句柄，用于提权 worker 跨权限等待普通权限父进程退出。
    /// </summary>
    public static SafeWaitHandle? OpenProcessForSynchronize(int pid)
    {
        var raw = OpenProcess(SynchronizeAccess, false, pid);
        if (raw == IntPtr.Zero)
            return null;
        return new SafeWaitHandle(raw, ownsHandle: true);
    }
}
