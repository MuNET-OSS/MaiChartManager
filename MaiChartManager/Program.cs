using System.Runtime.InteropServices;
using SingleInstanceCore;

namespace MaiChartManager;

public static partial class Program
{
    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial void SetConsoleOutputCP(uint wCodePageID);

    /// <summary>
    ///  The main entry point for the application.
    /// </summary>
    [STAThread]
    public static int Main(string[] args)
    {
        if (Services.PresentMonitor.PresentMonitorWorker.TryRunIfRequested(args, out var workerExitCode))
            return workerExitCode;

        SetConsoleOutputCP(65001);

        var app = new AppMain();

        var isFirstInstance = app.InitializeAsFirstInstance("MaiChartManager");
        if (isFirstInstance)
        {
            try
            {
                app.Run();
            }
            finally
            {
                try
                {
                    // Application.Run() 返回后主线程仍挂着已停泵的 WinForms 同步上下文，
                    // 直接同步等待会把 await 延续投递回当前线程导致死锁，因此切到线程池并限制等待时间
                    Task.Run(ServerManager.StopAsync).Wait(TimeSpan.FromSeconds(5));
                }
                catch
                {
                    // 退出清理阶段避免覆盖原始异常
                }
                SingleInstance.Cleanup();
            }
        }

        return 0;
    }
}