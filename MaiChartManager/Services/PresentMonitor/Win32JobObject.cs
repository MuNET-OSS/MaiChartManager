using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Vanara.PInvoke;
using static Vanara.PInvoke.Kernel32;

namespace MaiChartManager.Services.PresentMonitor;

/// <summary>
/// 基于 Vanara.PInvoke.Kernel32 封装 Windows Job Object 与跨权限父进程退出等待句柄，
/// 确保 MCM 或 worker 崩溃/被强杀时 PresentMon.exe 不会残留。
/// </summary>
internal sealed class Win32JobObject : IDisposable
{
    private readonly SafeHJOB _handle;
    private bool _disposed;

    public Win32JobObject()
    {
        _handle = CreateJobObject(null, null);
        if (_handle.IsInvalid)
            throw new Win32Exception(Marshal.GetLastWin32Error(), "创建 Job Object 失败");

        var info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION
        {
            BasicLimitInformation = new JOBOBJECT_BASIC_LIMIT_INFORMATION
            {
                LimitFlags = JOBOBJECT_LIMIT_FLAGS.JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE,
            },
        };

        if (!SetInformationJobObject(_handle, JOBOBJECTINFOCLASS.JobObjectExtendedLimitInformation, info))
        {
            var err = Marshal.GetLastWin32Error();
            _handle.Dispose();
            throw new Win32Exception(err, "配置 Job Object KILL_ON_JOB_CLOSE 失败");
        }
    }

    public void AssignProcess(Process process)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!AssignProcessToJobObject(_handle, new HPROCESS(process.Handle)))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "将进程绑定到 Job Object 失败");
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _handle.Dispose();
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
    public static SafeHPROCESS? OpenProcessForSynchronize(int pid)
    {
        var handle = OpenProcess(ACCESS_MASK.SYNCHRONIZE, false, (uint)pid);
        if (handle.IsInvalid)
        {
            handle.Dispose();
            return null;
        }
        return handle;
    }

    public static void WaitForProcessExit(SafeHPROCESS process)
    {
        WaitForSingleObject(process, INFINITE);
    }
}
