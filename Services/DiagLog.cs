namespace Novel.Services;

/// <summary>
/// 轻量诊断日志（排查启动假死用）：追加写入 %TEMP%\mojiang-diag.log，
/// 每次应用启动首次写入时重开新段。定位完成后可整体移除相关调用。
/// </summary>
public static class DiagLog
{
    private static readonly object _lock = new();
    private static bool _cleared;

    private static string FilePath => Path.Combine(Path.GetTempPath(), "mojiang-diag.log");

    public static void Log(string message)
    {
        try
        {
            lock (_lock)
            {
                if (!_cleared)
                {
                    _cleared = true;
                    File.WriteAllText(FilePath, $"---- 启动 {DateTime.Now:yyyy-MM-dd HH:mm:ss} ----\n");
                }
                File.AppendAllText(FilePath,
                    $"{DateTime.Now:HH:mm:ss.fff} [T{Environment.CurrentManagedThreadId}] {message}\n");
            }
        }
        catch
        {
            // 诊断日志绝不影响应用运行
        }
    }
}
