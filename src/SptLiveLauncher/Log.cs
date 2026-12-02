namespace SptLauncher;

/// <summary>
/// 极简文件日志（SptLiveLauncher.log 旁边是 exe）。
/// 5.0 出问题时需要在服务端日志和启动器日志之间对时间线，所以必须落盘。
/// </summary>
public static class Log
{
    private static readonly object Gate = new();
    private static readonly List<string> Pending = [];

    public static void Info(string message) => Write("INFO", message);
    public static void Warn(string message) => Write("WARN", message);
    public static void Error(string message, Exception? ex = null) =>
        Write("ERROR", ex is null ? message : $"{message} :: {ex.GetType().Name}: {ex.Message}");

    private static void Write(string level, string message)
    {
        var line = $"[{DateTime.Now:HH:mm:ss.fff}] [{level}] {message}";

        lock (Gate)
        {
            // 早期调用（界面还没起来）也要保留
            Pending.Add(line);
            try
            {
                File.AppendAllLines(Settings.LauncherLogPath, Pending);
                Pending.Clear();
            }
            catch
            {
                // 目录只读之类，放弃落盘，别影响启动
            }
        }
    }
}
