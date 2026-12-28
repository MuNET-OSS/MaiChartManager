using Microsoft.Win32;

namespace MaiChartManager.Utils;

/// <summary>
/// 给程序加 Windows 兼容性标记（HKCU\Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers），
/// 也就是 Explorer 里兼容性选项卡改的那个地方。值名是 exe 的完整路径，数据是一串空格分隔的标记，
/// 形如 "~ DISABLEDXMAXIMIZEDWINDOWEDMODE HIGHDPIAWARE"，所以这里只加上自己的标记，其他标记原样保留。
/// 改完立即对新启动的进程生效。
/// </summary>
public static class AppCompatFlags
{
    private const string LayersKeyPath = @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers";
    private static readonly char[] FlagSeparators = [' ', '\t', '\r', '\n'];

    /// <summary>“禁用全屏优化”对应的标记</summary>
    public const string DisableFullscreenOptimizations = "DISABLEDXMAXIMIZEDWINDOWEDMODE";

    public static bool ContainsFlag(string? raw, string flag)
        => ParseFlags(raw).Contains(flag, StringComparer.OrdinalIgnoreCase);

    public static string AddFlagToValue(string? raw, string flag)
    {
        if (ContainsFlag(raw, flag)) return raw!;
        var flags = ParseFlags(raw).ToList();
        flags.Add(flag);

        // 手动写进注册表的值可能没有 "~" 前缀，保持它原来的写法
        var tilde = raw is null || raw.Contains('~') ? "~ " : "";
        return tilde + string.Join(' ', flags);
    }

    public static string? RemoveFlagFromValue(string? raw, string flag)
    {
        if (raw is null) return null;
        var flags = ParseFlags(raw)
            .Where(it => !string.Equals(it, flag, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (flags.Count == 0) return null;

        var tilde = raw.Contains('~') ? "~ " : "";
        return tilde + string.Join(' ', flags);
    }

    public static bool HasFlag(string exePath, string flag)
    {
        if (!OperatingSystem.IsWindows()) return false;
        using var key = Registry.CurrentUser.OpenSubKey(LayersKeyPath);
        if (key is null) return false;

        var fullPath = Path.GetFullPath(exePath);
        // 值名就是 exe 路径，注册表本身不区分大小写，这里也按不区分来找
        var valueName = key.GetValueNames().FirstOrDefault(it => string.Equals(it, fullPath, StringComparison.OrdinalIgnoreCase));
        var raw = valueName is null ? null : key.GetValue(valueName) as string;
        return ContainsFlag(raw, flag);
    }

    public static void AddFlag(string exePath, string flag)
    {
        if (!OperatingSystem.IsWindows()) return;
        using var key = Registry.CurrentUser.CreateSubKey(LayersKeyPath);
        if (key is null) return;

        var fullPath = Path.GetFullPath(exePath);
        // 值名就是 exe 路径，注册表本身不区分大小写，这里也按不区分来找，避免同一个 exe 写出两条
        var valueName = key.GetValueNames().FirstOrDefault(it => string.Equals(it, fullPath, StringComparison.OrdinalIgnoreCase));
        var raw = valueName is null ? null : key.GetValue(valueName) as string;
        if (ContainsFlag(raw, flag)) return;

        key.SetValue(valueName ?? fullPath, AddFlagToValue(raw, flag), RegistryValueKind.String);
    }

    public static void RemoveFlag(string exePath, string flag)
    {
        if (!OperatingSystem.IsWindows()) return;
        using var key = Registry.CurrentUser.OpenSubKey(LayersKeyPath, writable: true);
        if (key is null) return;

        var fullPath = Path.GetFullPath(exePath);
        var valueName = key.GetValueNames().FirstOrDefault(it => string.Equals(it, fullPath, StringComparison.OrdinalIgnoreCase));
        if (valueName is null) return;
        var raw = key.GetValue(valueName) as string;
        if (!ContainsFlag(raw, flag)) return;

        var next = RemoveFlagFromValue(raw, flag);
        if (next is null)
        {
            key.DeleteValue(valueName, throwOnMissingValue: false);
        }
        else
        {
            key.SetValue(valueName, next, RegistryValueKind.String);
        }
    }

    public static void SetFlag(string exePath, string flag, bool enabled)
    {
        if (enabled) AddFlag(exePath, flag);
        else RemoveFlag(exePath, flag);
    }

    private static IEnumerable<string> ParseFlags(string? raw)
        => (raw ?? "").Split(FlagSeparators, StringSplitOptions.RemoveEmptyEntries).Where(it => it != "~");
}
