using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace SptLauncher.Services;

/// <summary>
/// 在后台拉起 SPT.Server.exe，并等它 ping 通。
///
/// 5.0 BE 适配：
///  · 启动窗口从 3 分钟放宽到 5 分钟（首启动要装配全套数据库，比 4.1 慢不少）；
///  · 用 SPT 自己的启动行（不改任何文件）；工作目录固定在服务端目录，避免相对路径找不到 SPT_Data；
///  · 服务器由别的进程（例如手动打开的控制台）拉起时，只等待、不抢占、退出时也不杀它。
/// </summary>
public sealed partial class ServerManager
{
    private static readonly TimeSpan StartupTimeout = TimeSpan.FromMinutes(5);

    private Process? _process;
    private StreamWriter? _log;

    /// <summary>最近一行服务端输出（界面上可以直接显示“它在忙什么”）。</summary>
    public string? LastLine { get; private set; }

    /// <summary>true 表示服务端是我们拉起的，退出时需要由我们收尾。</summary>
    public bool StartedByUs => _process is { HasExited: false };

    public async Task EnsureRunningAsync(SptApi api, string serverExe, IProgress<string> progress,
        CancellationToken ct = default)
    {
        // 已就绪：直接复用，不另起一个
        if (await api.PingAsync(ct))
        {
            progress.Report(Loc.T("serverAlreadyRunning"));
            return;
        }

        var processName = Path.GetFileNameWithoutExtension(serverExe);
        var alreadyBooting = Process.GetProcessesByName(processName).Length > 0;

        if (!alreadyBooting)
        {
            if (!File.Exists(serverExe))
                throw new FileNotFoundException(Loc.F("errServerNotFound", serverExe));

            Start(serverExe, progress);
        }
        else
        {
            progress.Report(Loc.T("serverBooting"));
        }

        var deadline = DateTime.UtcNow + StartupTimeout;
        while (DateTime.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();

            if (_process is { HasExited: true })
                throw new InvalidOperationException(
                    Loc.F("errServerCrashed", _process.ExitCode, Settings.ServerLogPath));

            if (await api.PingAsync(ct)) return;

            await Task.Delay(1000, ct);
        }

        throw new TimeoutException(Loc.F("errServerTimeout", (int)StartupTimeout.TotalMinutes, Settings.ServerLogPath));
    }

    private void Start(string serverExe, IProgress<string> progress)
    {
        var workDir = Path.GetDirectoryName(serverExe)!;
        _log = new StreamWriter(Settings.ServerLogPath, append: false, Encoding.UTF8) { AutoFlush = true };
        _log.WriteLine($"# {DateTime.Now:yyyy-MM-dd HH:mm:ss} 启动 {serverExe}");

        var psi = new ProcessStartInfo(serverExe)
        {
            WorkingDirectory = workDir,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        // 让服务端日志和游戏都用同一份环境（SPT 控制台需要 UTF-8 才能正确输出中文）
        psi.Environment["DOTNET_CONSOLE_ANSI_COLOR"] = "0";

        _process = new Process { StartInfo = psi, EnableRaisingEvents = true };

        void OnLine(object? _, DataReceivedEventArgs e)
        {
            if (e.Data is null) return;

            var line = AnsiRegex().Replace(e.Data, "");
            LastLine = line;
            lock (_log) _log.WriteLine(line);

            if (!string.IsNullOrWhiteSpace(line)) progress.Report(line);
        }

        _process.OutputDataReceived += OnLine;
        _process.ErrorDataReceived += OnLine;
        _process.Start();
        _process.BeginOutputReadLine();
        _process.BeginErrorReadLine();

        Log.Info($"服务端已启动 pid={_process.Id} exe={serverExe}");
        progress.Report(Loc.T("startingServer"));
    }

    public void Stop()
    {
        try
        {
            if (_process is { HasExited: false })
                _process.Kill(entireProcessTree: true);
        }
        catch
        {
            // 进程自己先退出了，忽略
        }
        finally
        {
            _process?.Dispose();
            _process = null;

            lock (_log ?? new object())
            {
                _log?.Dispose();
                _log = null;
            }
        }
    }

    [GeneratedRegex(@"\x1B\[[0-9;]*[A-Za-z]")]
    private static partial Regex AnsiRegex();
}
