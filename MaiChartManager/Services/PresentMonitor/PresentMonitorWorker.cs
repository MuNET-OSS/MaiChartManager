using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using System.Text;

namespace MaiChartManager.Services.PresentMonitor;

internal readonly record struct PresentFrameSample(
    int Pid,
    string PresentMode,
    string PresentRuntime,
    bool? AllowsTearing,
    double? MsBetweenPresents,
    double? MsUntilDisplayed
);

/// <summary>
/// 共享的 PresentMon.exe 启动、Job Object 绑定与 CSV stdout 解析逻辑，
/// 供免 UAC 直启模式和提权 worker 模式复用。
/// </summary>
internal static class PresentMonRunner
{
    public const string EtwSessionName = "MaiChartManagerPresentMon";

    public static async Task RunAsync(
        string presentMonExePath,
        Action onReady,
        Action<PresentFrameSample> onFrame,
        Action<string> onError,
        CancellationToken ct,
        Action<string>? onWarning = null)
    {
        var psi = new ProcessStartInfo
        {
            FileName = presentMonExePath,
            Arguments = $"--process_name Sinmai.exe --output_stdout --no_console_stats --no_track_gpu --no_track_input --session_name {EtwSessionName} --stop_existing_session",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        using var job = new Win32JobObject();
        using var proc = Process.Start(psi)
            ?? throw new InvalidOperationException("无法启动 PresentMon.exe");

        // 同权限绑定 Job Object：当前进程一旦退出，内核会立即终止 PresentMon.exe
        try
        {
            job.AssignProcess(proc);
        }
        catch
        {
            try
            {
                if (!proc.HasExited)
                    proc.Kill(entireProcessTree: true);
            }
            catch { }

            throw;
        }

        var stderrTask = Task.Run(async () =>
        {
            try
            {
                await ReadStderrAsync(proc.StandardError, onError, onWarning, ct);
            }
            catch (OperationCanceledException) { }
            catch { }
        }, CancellationToken.None);

        try
        {
            onReady();

            int idxPid = -1;
            int idxMode = -1;
            int idxRuntime = -1;
            int idxTearing = -1;
            int idxMsBetween = -1;
            int idxMsUntilDisplayed = -1;
            var headerParsed = false;

            while (!ct.IsCancellationRequested)
            {
                var line = await proc.StandardOutput.ReadLineAsync(ct);
                if (line == null)
                    break;

                if (string.IsNullOrWhiteSpace(line))
                    continue;

                var fields = SplitCsvLine(line);
                if (!headerParsed)
                {
                    // 按表头名称动态定位列索引，避免 PresentMon 小版本升级调整列顺序导致解析错位
                    var headerMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                    for (var i = 0; i < fields.Count; i++)
                        headerMap[fields[i].Trim()] = i;

                    if (!headerMap.TryGetValue("PresentMode", out idxMode))
                        continue;

                    headerMap.TryGetValue("ProcessID", out idxPid);
                    if (!headerMap.TryGetValue("PresentRuntime", out idxRuntime))
                        idxRuntime = -1;
                    if (!headerMap.TryGetValue("AllowsTearing", out idxTearing))
                        idxTearing = -1;
                    if (!headerMap.TryGetValue("MsBetweenPresents", out idxMsBetween) &&
                        !headerMap.TryGetValue("FrameTime", out idxMsBetween))
                    {
                        idxMsBetween = -1;
                    }
                    if (!headerMap.TryGetValue("MsUntilDisplayed", out idxMsUntilDisplayed))
                        idxMsUntilDisplayed = -1;

                    headerParsed = true;
                    continue;
                }

                if (idxMode < 0 || idxMode >= fields.Count)
                    continue;

                var mode = fields[idxMode].Trim();
                if (string.IsNullOrEmpty(mode))
                    continue;

                var pid = 0;
                if (idxPid >= 0 && idxPid < fields.Count)
                    int.TryParse(fields[idxPid].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out pid);

                var runtime = idxRuntime >= 0 && idxRuntime < fields.Count ? fields[idxRuntime].Trim() : "";

                bool? allowsTearing = null;
                if (idxTearing >= 0 && idxTearing < fields.Count)
                {
                    var t = fields[idxTearing].Trim();
                    if (t == "1") allowsTearing = true;
                    else if (t == "0") allowsTearing = false;
                }

                double? msBetween = null;
                if (idxMsBetween >= 0 && idxMsBetween < fields.Count &&
                    double.TryParse(fields[idxMsBetween].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var ms) &&
                    double.IsFinite(ms))
                {
                    msBetween = ms;
                }

                // 未上屏/丢弃帧在 PresentMon CSV 中为 NA，非有限值或 <= 0 视为无显示延迟数据
                double? msUntilDisplayed = null;
                if (idxMsUntilDisplayed >= 0 && idxMsUntilDisplayed < fields.Count &&
                    double.TryParse(fields[idxMsUntilDisplayed].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var displayedMs) &&
                    double.IsFinite(displayedMs) &&
                    displayedMs > 0)
                {
                    msUntilDisplayed = displayedMs;
                }

                onFrame(new PresentFrameSample(pid, mode, runtime, allowsTearing, msBetween, msUntilDisplayed));
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            // 通过 PresentMon 自身优雅停止 ETW session；即使进程已异常退出也需执行，避免残留会话
            try
            {
                TerminateSessionViaPresentMon(presentMonExePath);
                if (!proc.HasExited)
                    proc.WaitForExit(400);
            }
            catch { }

            // 若仍未退出，job.Dispose() 会触发内核强杀，确保零残留
            job.Dispose();

            try { await stderrTask.WaitAsync(TimeSpan.FromMilliseconds(300)); } catch { }
        }
    }

    /// <summary>
    /// 按 PresentMon 的 stderr 排版合并多行消息并区分 warning 与 error：
    /// 新消息顶格输出，折行续行以空白缩进开头；空闲超时或遇到新消息时刷出。
    /// </summary>
    internal static async Task ReadStderrAsync(
        TextReader reader,
        Action<string> onError,
        Action<string>? onWarning,
        CancellationToken ct,
        TimeSpan? flushDelay = null)
    {
        var delay = flushDelay ?? TimeSpan.FromMilliseconds(100);
        var pending = new StringBuilder();
        var pendingIsWarning = false;
        Task<string?>? pendingRead = null;

        void Flush()
        {
            if (pending.Length == 0)
                return;

            var message = pending.ToString();
            var isWarning = pendingIsWarning;
            pending.Clear();
            pendingIsWarning = false;

            if (isWarning)
                onWarning?.Invoke(message);
            else
                onError(message);
        }

        try
        {
            while (true)
            {
                string? line;
                if (pending.Length == 0)
                {
                    if (pendingRead != null)
                    {
                        var read = pendingRead;
                        pendingRead = null;
                        line = await read;
                    }
                    else
                    {
                        line = await reader.ReadLineAsync(ct);
                    }
                }
                else
                {
                    // 保留未完成的读取任务并在空闲超时后刷出当前消息，避免丢弃流读取状态
                    pendingRead ??= reader.ReadLineAsync(ct).AsTask();
                    using var delayCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    var delayTask = Task.Delay(delay, delayCts.Token);
                    var completed = await Task.WhenAny(pendingRead, delayTask);
                    if (completed == pendingRead)
                    {
                        delayCts.Cancel();
                        var read = pendingRead;
                        pendingRead = null;
                        line = await read;
                    }
                    else
                    {
                        ct.ThrowIfCancellationRequested();
                        Flush();
                        continue;
                    }
                }

                if (line == null)
                {
                    Flush();
                    break;
                }

                if (string.IsNullOrWhiteSpace(line))
                {
                    Flush();
                    continue;
                }

                if (pending.Length > 0 && char.IsWhiteSpace(line[0]))
                {
                    pending.Append(' ').Append(line.Trim());
                    continue;
                }

                Flush();
                var trimmed = line.Trim();
                pendingIsWarning = trimmed.StartsWith("warning:", StringComparison.OrdinalIgnoreCase);
                pending.Append(trimmed);
            }
        }
        finally
        {
            if (pendingRead != null)
                _ = pendingRead.ContinueWith(static t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
        }
    }

    private static void TerminateSessionViaPresentMon(string presentMonExePath)
    {
        try
        {
            var stopPsi = new ProcessStartInfo
            {
                FileName = presentMonExePath,
                Arguments = $"--terminate_existing_session --session_name {EtwSessionName}",
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using var stopProc = Process.Start(stopPsi);
            stopProc?.WaitForExit(1000);
        }
        catch
        {
            // 清理路径必须安全，失败时交给 Job Object 兜底终止
        }
    }

    private static List<string> SplitCsvLine(string line)
    {
        var result = new List<string>(24);
        var current = new StringBuilder(32);
        var inQuotes = false;

        for (var i = 0; i < line.Length; i++)
        {
            var ch = line[i];
            if (ch == '"')
            {
                if (inQuotes && i + 1 < line.Length && line[i + 1] == '"')
                {
                    current.Append('"');
                    i++;
                }
                else
                {
                    inQuotes = !inQuotes;
                }
            }
            else if (ch == ',' && !inQuotes)
            {
                result.Add(current.ToString());
                current.Clear();
            }
            else
            {
                current.Append(ch);
            }
        }

        result.Add(current.ToString());
        return result;
    }
}

/// <summary>
/// 提权 worker 入口：在 Main 极早期拦截 --present-monitor-worker，不启动 WinForms/Kestrel/单实例锁。
/// 通过连接普通权限 MCM 建好的 Named Pipe 规避高权限向低权限暴露 IPC 时的 ACL 阻力。
/// </summary>
public static class PresentMonitorWorker
{
    public const string WorkerArg = "--present-monitor-worker";

    public static bool TryRunIfRequested(string[] args, out int exitCode)
    {
        exitCode = 0;
        if (!args.Contains(WorkerArg, StringComparer.OrdinalIgnoreCase))
            return false;

        string? pipeName = null;
        int? parentPid = null;

        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], "--pipe", StringComparison.OrdinalIgnoreCase))
                pipeName = args[i + 1];
            else if (string.Equals(args[i], "--parent-pid", StringComparison.OrdinalIgnoreCase) &&
                     int.TryParse(args[i + 1], out var pid))
                parentPid = pid;
        }

        if (string.IsNullOrWhiteSpace(pipeName) || parentPid is null or <= 0)
        {
            exitCode = 2;
            return true;
        }

        try
        {
            RunAsync(pipeName, parentPid.Value).GetAwaiter().GetResult();
            exitCode = 0;
        }
        catch
        {
            exitCode = 1;
        }

        return true;
    }

    private static async Task RunAsync(string pipeName, int parentPid)
    {
        using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        await pipe.ConnectAsync(5000);

        using var writer = new StreamWriter(pipe, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = false };
        using var reader = new StreamReader(pipe, new UTF8Encoding(false), leaveOpen: true);
        var writeLock = new object();

        using var cts = new CancellationTokenSource();

        // 监视 1：普通权限父进程退出（高权限打开 SYNCHRONIZE 句柄一定成功）
        using var parentProc = Win32JobObject.OpenProcessForSynchronize(parentPid);
        if (parentProc == null)
        {
            // 打开失败意味着父进程大概率已经退出
            return;
        }

        var parentWatchTask = Task.Run(() =>
        {
            try
            {
                Win32JobObject.WaitForProcessExit(parentProc);
            }
            catch { }
            finally
            {
                cts.Cancel();
            }
        });

        // 监视 2：管道收到 STOP 指令或断连（MCM 崩溃/强杀时内核会立刻关闭管道）
        var pipeReadTask = Task.Run(async () =>
        {
            try
            {
                while (!cts.IsCancellationRequested)
                {
                    var cmd = await reader.ReadLineAsync();
                    if (cmd == null || string.Equals(cmd.Trim(), "STOP", StringComparison.OrdinalIgnoreCase))
                        break;
                }
            }
            catch { }
            finally
            {
                cts.Cancel();
            }
        });

        var presentMonExe = Path.Combine(AppContext.BaseDirectory, "PresentMon.exe");
        if (!File.Exists(presentMonExe))
        {
            WritePipeLine(writer, writeLock, "ERROR\tPresentMon.exe not found", forceFlush: true);
            return;
        }

        string? lastMode = null;
        var lastFlushTick = Environment.TickCount64;

        await PresentMonRunner.RunAsync(
            presentMonExe,
            onReady: () => WritePipeLine(writer, writeLock, "READY", forceFlush: true),
            onFrame: sample =>
            {
                var tearing = sample.AllowsTearing switch { true => "1", false => "0", _ => "" };
                var ms = sample.MsBetweenPresents?.ToString("F3", CultureInfo.InvariantCulture) ?? "";
                var displayedMs = sample.MsUntilDisplayed?.ToString("F3", CultureInfo.InvariantCulture) ?? "";
                var line = string.Create(CultureInfo.InvariantCulture,
                    $"FRAME\t{sample.Pid}\t{Sanitize(sample.PresentMode)}\t{Sanitize(sample.PresentRuntime)}\t{tearing}\t{ms}\t{displayedMs}");

                var now = Environment.TickCount64;
                var modeChanged = !string.Equals(lastMode, sample.PresentMode, StringComparison.Ordinal);
                lastMode = sample.PresentMode;
                var flush = modeChanged || now - lastFlushTick >= 50;
                if (flush) lastFlushTick = now;

                if (!WritePipeLine(writer, writeLock, line, flush))
                    cts.Cancel();
            },
            onError: err =>
            {
                if (!WritePipeLine(writer, writeLock, $"ERROR\t{Sanitize(err)}", forceFlush: true))
                    cts.Cancel();
            },
            ct: cts.Token);

        cts.Cancel();
        try { await Task.WhenAll(parentWatchTask, pipeReadTask).WaitAsync(TimeSpan.FromMilliseconds(300)); } catch { }
    }

    private static string Sanitize(string text) => text.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');

    private static bool WritePipeLine(StreamWriter writer, object writeLock, string line, bool forceFlush)
    {
        try
        {
            lock (writeLock)
            {
                writer.WriteLine(line);
                if (forceFlush)
                    writer.Flush();
            }
            return true;
        }
        catch
        {
            return false;
        }
    }
}
