#if WINDOWS
using System.Windows.Forms;
using Windows.ApplicationModel;

namespace MaiChartManager.Platform.Windows;

/// <summary>
/// Windows 应用外壳，委托给 AppLifecycleManager / AppMain / Browser /
/// Application / UWP StartupTask，与原来各控制器的实现完全一致。
/// </summary>
public class WindowsAppShell : IAppShell
{
    public void ShowBrowser(string loopbackUrl) => AppLifecycleManager.ShowBrowser(loopbackUrl);

    public void GoToModeSwitch(string loopbackUrl, string hash = "/set-mode")
        => AppLifecycleManager.GoToModeSwitch(loopbackUrl, hash);

    public void CloseOobeBrowser()
    {
        AppMain.UiContext?.Post(_ =>
        {
            AppMain.OobeBrowser?.Dispose();
            AppMain.OobeBrowser = null;
        }, null);
    }

    public void InjectOobeBackendUrl(string loopbackUrl)
    {
        AppMain.UiContext?.Post(_ => AppMain.OobeBrowser?.InjectBackendUrl(loopbackUrl), null);
    }

    public void UpdateMainWindowTitle(string title)
    {
        AppMain.UiContext?.Post(_ =>
        {
            if (AppMain.BrowserWin is { IsDisposed: false })
                AppMain.BrowserWin.Text = title;
        }, null);
    }

    public void DisposeTrayIcon() => AppLifecycleManager.DisposeTrayIcon();

    public async Task<bool> SetStartupEnabledAsync(bool enabled)
    {
        try
        {
            var startupTask = await StartupTask.GetAsync("MaiChartManagerStartupId");
            if (enabled)
                await startupTask.RequestEnableAsync();
            else
                startupTask.Disable();
            return true;
        }
        catch
        {
            return false;
        }
    }

    public void ReloadLocale(string locale)
    {
        // 独立模式标题包含本地化的模式名，切换语言时同步刷新主窗口标题
        if (StaticSettings.IsStandaloneMode)
        {
            UpdateMainWindowTitle(StaticSettings.GetMainWindowTitle());
        }
    }

    public double GetTargetDpiScale() => Browser.TargetDpiScale;

    public void ExitApp() => Application.Exit();
}
#endif
