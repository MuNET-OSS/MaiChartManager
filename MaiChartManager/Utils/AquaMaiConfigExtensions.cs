using AquaMai.Config.Interfaces;

namespace MaiChartManager.Utils;

public static class AquaMaiConfigExtensions
{
    public static IConfig.IEntryState? GetEntryState(this IConfig config, string path)
    {
        // 配置升级后旧键可能已删除，按“不存在”处理，不打印异常日志。
        if (!config.ReflectionManager.TryGetEntry(path, out var entry)) return null;
        return config.GetEntryState(entry);
    }
}
