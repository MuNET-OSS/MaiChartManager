using System.Diagnostics;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Web.WebView2.Core;

namespace MaiChartManager;

public sealed partial class Browser : Form
{
    private Uri? loopbackUrl;
    private double _currentZoomFactor = 1.0;
    // 单实例工具窗口与缩放同步列表需跨主窗口重建共享，并记录绑定的后端地址以识别失效窗口
    private static readonly Dictionary<string, (Form Form, Uri? BackendUrl)> _singletonWindows = new(StringComparer.OrdinalIgnoreCase);
    private static readonly List<Microsoft.Web.WebView2.WinForms.WebView2> _zoomSyncedChildWebViews = [];
    private static ILogger logger = AppMain.GetLogger<Browser>();

    private static bool IsRunningAsUwp()
    {
        var helpers = new DesktopBridge.Helpers();
        return helpers.IsRunningAsUwp();
    }

    public Browser(string? loopbackUrl = null)
    {
        InitializeComponent();
        if (loopbackUrl != null)
        {
            this.loopbackUrl = new Uri(loopbackUrl);
            Text += $" ({StaticSettings.GamePath})";
            CloseStaleSingletonWindows(this.loopbackUrl);
        }
        webView21.Source = new Uri("https://mcm.invalid/index.html");
        webView21.DefaultBackgroundColor = Color.Transparent;
        IapManager.BindToForm(this);

        // 限制窗口高度
        var landscape = Screen.AllScreens.FirstOrDefault(s => s.WorkingArea.Width >= s.WorkingArea.Height);
        if (landscape == null)
        {
            // 竖屏显示器时，限制窗口高度不超过显示器宽度的 2/3
            var portrait = Screen.PrimaryScreen ?? Screen.AllScreens[0];
            var maxHeight = portrait.WorkingArea.Width * 2 / 3;
            if (Height > maxHeight)
                Height = maxHeight;
        }
        else
        {
            var maxHeight = landscape.WorkingArea.Height;
            if (Height > maxHeight)
                Height = maxHeight;
        }

        StartPosition = FormStartPosition.Manual;
        Location = WebViewHelper.CalculatePosition(Width, Height);
    }

    public static double TargetDpiScale { get; private set; }

    /// <summary>
    /// 根据配置和屏幕信息计算 WebView2 的 ZoomFactor。
    /// UiZoom=0 表示自动模式：等效宽度 < 1440 时，将目标缩放 clamp 到 100%~150%，
    /// 然后除以系统缩放得到 ZoomFactor。
    /// UiZoom>0 表示用户指定的百分比（相对于物理分辨率的缩放比例），
    /// ZoomFactor = UiZoom / 100.0 / dpiScale。
    /// </summary>
    private double CalculateZoomFactor()
    {
        var dpiScale = DeviceDpi / 96.0;
        var screen = Screen.FromControl(this);
        var physicalWidth = screen.Bounds.Width;
        var effectiveWidth = physicalWidth / dpiScale;

        // 始终计算 auto 模式下的目标缩放，供前端显示
        TargetDpiScale = effectiveWidth >= 1440
            ? dpiScale
            : Math.Clamp(physicalWidth / 1440.0, 1.0, 1.5);

        var uiZoom = StaticSettings.Config.UiZoom;
        if (uiZoom > 0)
        {
            // 用户指定的百分比是 Windows 缩放意义上的，需要除以当前系统缩放
            return uiZoom / 100.0 / dpiScale;
        }

        // auto 模式
        return TargetDpiScale / dpiScale;
    }

    private void ApplyZoomFactor()
    {
        _currentZoomFactor = CalculateZoomFactor();
        webView21.ZoomFactor = _currentZoomFactor;
        // 同步已打开普通子窗口的缩放比例，避免与主窗口不一致
        for (var i = _zoomSyncedChildWebViews.Count - 1; i >= 0; i--)
        {
            var child = _zoomSyncedChildWebViews[i];
            if (child.IsDisposed)
            {
                _zoomSyncedChildWebViews.RemoveAt(i);
                continue;
            }
            if (child.CoreWebView2 != null)
            {
                child.ZoomFactor = _currentZoomFactor;
            }
        }
    }

    private void webView21_CoreWebView2InitializationCompleted(object sender, CoreWebView2InitializationCompletedEventArgs e)
    {
        if (IsRunningAsUwp())
        {
            webView21.CoreWebView2.Settings.AreDevToolsEnabled = false;
            webView21.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
        }
        else
        {
            Text += " (Unsupported)";
        }

        WebViewHelper.SetupCoreWebView2(webView21.CoreWebView2, loopbackUrl);

        // 应用缩放
        ApplyZoomFactor();

        webView21.CoreWebView2.PermissionRequested += WebViewHelper.OnPermissionRequested;
        webView21.CoreWebView2.NewWindowRequested += CoreWebView2_NewWindowRequested;
        webView21.CoreWebView2.WebMessageReceived += OnWebMessageReceived;

#if DEBUG
        WindowState = FormWindowState.Minimized;
#endif
    }

    private async void CoreWebView2_NewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        var targetUri = new Uri(e.Uri);
        if (targetUri.Host != "mcm.invalid")
        {
            e.Handled = true;
            Process.Start(new ProcessStartInfo(e.Uri) { UseShellExecute = true });
            return;
        }
        var query = QueryHelpers.ParseQuery(targetUri.Query);
        var singletonKey = query.TryGetValue("_mcmSingleton", out var singletonVal) && !string.IsNullOrWhiteSpace(singletonVal.ToString())
            ? singletonVal.ToString()
            : null;
        if (singletonKey != null && _singletonWindows.TryGetValue(singletonKey, out var existing))
        {
            if (!existing.Form.IsDisposed && Equals(existing.BackendUrl, loopbackUrl))
            {
                // 同类工具窗口保持单实例，重复打开时直接恢复并置顶已有窗口
                e.Handled = true;
                if (existing.Form.WindowState == FormWindowState.Minimized)
                    existing.Form.WindowState = FormWindowState.Normal;
                existing.Form.Activate();
                return;
            }

            // 后端重启/切换模式后旧子窗口仍指向已停止的服务，先关闭再重建
            _singletonWindows.Remove(singletonKey);
            if (!existing.Form.IsDisposed)
                existing.Form.Close();
        }

        var deferral = e.GetDeferral();
        Form? form = null;
        Microsoft.Web.WebView2.WinForms.WebView2? webView = null;
        try
        {
            var customTitle = query.TryGetValue("_mcmTitle", out var titleVal) && !string.IsNullOrWhiteSpace(titleVal.ToString())
                ? titleVal.ToString()
                : null;
            var isTouchTest = targetUri.AbsolutePath.StartsWith("/touch-test", StringComparison.OrdinalIgnoreCase);
            var startMaximized = isTouchTest || (query.TryGetValue("_mcmMaximized", out var maxVal) && maxVal.ToString() == "1");

            var features = e.WindowFeatures;
            var dpiScale = DeviceDpi / 96.0;
            var width = (int)((features.HasSize ? features.Width : 960) * dpiScale);
            var height = (int)((features.HasSize ? features.Height : 640) * dpiScale);
            form = new Form
            {
                Text = customTitle ?? "MaiChartManager",
                Icon = Icon,
                Width = width,
                Height = height,
                StartPosition = FormStartPosition.Manual,
                Location = WebViewHelper.CalculatePosition(width, height),
                WindowState = startMaximized ? FormWindowState.Maximized : FormWindowState.Normal,
            };
            webView = new Microsoft.Web.WebView2.WinForms.WebView2 { Dock = DockStyle.Fill };
            form.Controls.Add(webView);

            var trackedForm = form;
            var trackedWebView = webView;
            // 在异步初始化 WebView2 前先登记占位，防止快速重复点击创建多个单实例窗口
            if (singletonKey != null)
            {
                _singletonWindows[singletonKey] = (trackedForm, loopbackUrl);
            }
            trackedForm.FormClosed += (_, _) =>
            {
                if (singletonKey != null && _singletonWindows.TryGetValue(singletonKey, out var tracked) && ReferenceEquals(tracked.Form, trackedForm))
                {
                    _singletonWindows.Remove(singletonKey);
                }
                _zoomSyncedChildWebViews.Remove(trackedWebView);
                trackedWebView.Dispose();
            };

            trackedForm.Show();
            await trackedWebView.EnsureCoreWebView2Async(webView21.CoreWebView2.Environment);
            if (trackedForm.IsDisposed || trackedWebView.IsDisposed)
                return;

            if (IsRunningAsUwp())
            {
                trackedWebView.CoreWebView2.Settings.AreDevToolsEnabled = false;
                trackedWebView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
            }
            if (isTouchTest)
            {
                trackedWebView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
            }
            WebViewHelper.SetupCoreWebView2(trackedWebView.CoreWebView2, loopbackUrl);
            trackedWebView.CoreWebView2.PermissionRequested += WebViewHelper.OnPermissionRequested;
            e.NewWindow = trackedWebView.CoreWebView2;
            if (customTitle == null)
            {
                trackedWebView.CoreWebView2.DocumentTitleChanged += (_, _) => trackedForm.Text = trackedWebView.CoreWebView2.DocumentTitle;
            }

            var prevBorderStyle = trackedForm.FormBorderStyle;
            var prevWindowState = trackedForm.WindowState;
            var prevBounds = trackedForm.Bounds;
            trackedWebView.CoreWebView2.ContainsFullScreenElementChanged += (_, _) =>
            {
                if (trackedWebView.CoreWebView2.ContainsFullScreenElement)
                {
                    prevBorderStyle = trackedForm.FormBorderStyle;
                    prevWindowState = trackedForm.WindowState;
                    prevBounds = trackedForm.Bounds;
                    if (trackedForm.WindowState == FormWindowState.Maximized)
                        trackedForm.WindowState = FormWindowState.Normal;
                    trackedForm.FormBorderStyle = FormBorderStyle.None;
                    trackedForm.WindowState = FormWindowState.Maximized;
                }
                else
                {
                    trackedForm.FormBorderStyle = prevBorderStyle;
                    trackedForm.WindowState = prevWindowState;
                    if (prevWindowState == FormWindowState.Normal)
                        trackedForm.Bounds = prevBounds;
                }
            };

            trackedWebView.ZoomFactor = isTouchTest
                ? 1.0
                : _currentZoomFactor;
            if (!isTouchTest)
            {
                _zoomSyncedChildWebViews.Add(trackedWebView);
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "打开子窗口失败");
            if (singletonKey != null && form != null && _singletonWindows.TryGetValue(singletonKey, out var tracked) && ReferenceEquals(tracked.Form, form))
            {
                _singletonWindows.Remove(singletonKey);
            }
            if (webView != null)
            {
                _zoomSyncedChildWebViews.Remove(webView);
            }
            if (form != null && !form.IsDisposed)
            {
                form.Close();
            }
        }
        finally
        {
            deferral.Complete();
        }
    }

    private void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            var message = e.WebMessageAsJson;
            using var doc = JsonDocument.Parse(message);
            var root = doc.RootElement;

            if (root.GetProperty("type").GetString() != "setZoom") return;

            var value = root.GetProperty("value").GetInt32();
            StaticSettings.Config.UiZoom = value;
            StaticSettings.Config.Save();
            ApplyZoomFactor();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "处理 WebMessage 失败");
        }
    }


    private async void OnWebResourceRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs args)
    {
        logger.LogInformation("Handle request: {uri}", args.Request.Uri);
        var uri = new UriBuilder(args.Request.Uri)
        {
            Host = loopbackUrl.Host
        };
        using var client = new HttpClient();
        var req = new HttpRequestMessage
        {
            Method = HttpMethod.Parse(args.Request.Method),
            RequestUri = uri.Uri,
            Content = args.Request.Content != null ? new StreamContent(args.Request.Content) : null,
        };
        foreach (var header in args.Request.Headers)
        {
            req.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }

        var response = await client.SendAsync(req);
        args.Response = webView21.CoreWebView2.Environment.CreateWebResourceResponse(await response.Content.ReadAsStreamAsync(), (int)response.StatusCode, response.ReasonPhrase,
            response.Headers.ToString());
    }


    private void Browser_FormClosed(object sender, FormClosedEventArgs e)
    {
        webView21.Dispose();
        AppMain.BrowserWin = null;
        AppLifecycleManager.CheckShouldExit();
    }

    private static void CloseStaleSingletonWindows(Uri? currentBackendUrl)
    {
        List<(string Key, Form Form)>? stale = null;
        foreach (var (key, entry) in _singletonWindows)
        {
            if (!Equals(entry.BackendUrl, currentBackendUrl))
            {
                stale ??= [];
                stale.Add((key, entry.Form));
            }
        }
        if (stale == null) return;

        foreach (var (key, form) in stale)
        {
            _singletonWindows.Remove(key);
            if (!form.IsDisposed)
                form.Close();
        }
    }

    public async void InjectBackendUrl(string url)
    {
        var newUri = new Uri(url);
        loopbackUrl = newUri;
        CloseStaleSingletonWindows(newUri);
        Text = $"MaiChartManager ({StaticSettings.GamePath})";
        await webView21.EnsureCoreWebView2Async();
        // 为后续文档创建注入 backendUrl（导航刷新时生效）
        await webView21.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync($"globalThis.backendUrl = `{url}`");
        // 直接在当前页面设置 backendUrl，防止 PostWebMessageAsString 在 listener 注册前发送导致丢失
        await webView21.CoreWebView2.ExecuteScriptAsync($"globalThis.backendUrl = `{url}`");
        // PostWebMessage 仍然发送，用于通知已挂载的 listener 更新 apiClient.baseUrl
        webView21.CoreWebView2.PostWebMessageAsString(url);
    }
}