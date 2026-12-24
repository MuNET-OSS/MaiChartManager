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
                    ServerManager.StopAsync().GetAwaiter().GetResult();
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