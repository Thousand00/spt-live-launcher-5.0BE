using System.Text;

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

    /// <summary>写入面向用户的错误日志，并在启动器日志里也记一条。任何写失败都被吞掉。</summary>
    public static void ErrorToUser(string message, Exception? ex = null)
    {
        var line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {message}";
        if (ex is not null) line += $"\n{ex}";
        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Settings.ErrorLogPath)!);
                File.AppendAllText(Settings.ErrorLogPath, line + Environment.NewLine, Encoding.UTF8);
            }
            catch
            {
                // 错误日志写失败也不能影响启动 / 主流程
            }
        }
        Write("ERROR", ex is null ? $"[user] {message}" : $"[user] {message} :: {ex}");
    }

    /// <summary>返回错误日志最后 maxLines 行文本；文件不存在或读不到时返回空串。</summary>
    public static string GetErrorLogTail(int maxLines = 30)
    {
        try
        {
            if (!File.Exists(Settings.ErrorLogPath)) return "";
            var lines = File.ReadLines(Settings.ErrorLogPath, Encoding.UTF8).ToList();
            return string.Join("\n", lines.Skip(Math.Max(0, lines.Count - maxLines)));
        }
        catch
        {
            return "";
        }
    }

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
