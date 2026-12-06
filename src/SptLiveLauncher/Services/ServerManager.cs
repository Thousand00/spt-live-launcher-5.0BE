using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using SptLauncher;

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
    private readonly Settings _settings = Settings.Load();

    /// <summary>最近一行服务端输出（界面上可以直接显示“它在忙什么”）。</summary>
    public string? LastLine { get; private set; }

    /// <summary>最近一次 ping 失败的信息（含进程与地址，供卡死诊断展示）。</summary>
    public string? LastPingError { get; private set; }

    /// <summary>
    /// true 表示服务端是我们拉起的，退出时需要由我们收尾。
    /// 除了本次进程内拉起的，还包括上次启动器被强杀后遗留、这次启动时认领回来的那个。
    /// </summary>
    public bool StartedByUs => _process is { HasExited: false } || _adoptedPid > 0;

    /// <summary>认领回来的服务端 pid（上次启动器遗留），0 表示没有。</summary>
    private int _adoptedPid;

    /// <summary>
    /// 启动器被强杀（任务管理器结束、构建时 taskkill）时收尾逻辑不会执行，
    /// 它拉起的服务端会变成孤儿一直占着端口。这里把 pid 落盘，下次启动就能认回来。
    /// </summary>
    private static void SavePid(int pid)
    {
        try { File.WriteAllText(Settings.ServerPidPath, pid.ToString()); }
        catch { /* 写不进去不影响主流程 */ }
    }

    private static void ClearPid()
    {
        try { if (File.Exists(Settings.ServerPidPath)) File.Delete(Settings.ServerPidPath); }
        catch { }
    }

    /// <summary>读回上次遗留的 pid；进程已不存在或不是同一个 exe 时返回 0。</summary>
    private static int LoadOrphanPid(string serverExe)
    {
        try
        {
            if (!File.Exists(Settings.ServerPidPath)) return 0;
            if (!int.TryParse(File.ReadAllText(Settings.ServerPidPath).Trim(), out var pid)) return 0;

            using var p = Process.GetProcessById(pid);
            if (p.HasExited) return 0;

            // 只认领确实是我们那个服务端 exe，避免 pid 被系统复用后误杀别的程序
            var path = p.MainModule?.FileName;
            if (path is null || !string.Equals(Path.GetFileName(path), Path.GetFileName(serverExe),
                    StringComparison.OrdinalIgnoreCase))
                return 0;

            return pid;
        }
        catch
        {
            return 0;
        }
    }

    public async Task EnsureRunningAsync(SptApi api, string serverExe, IProgress<string> progress,
        CancellationToken ct = default)
    {
        // 上次启动器被强杀时留下的服务端：先认回来，再判断能不能复用，
        // 否则「已就绪直接复用」的分支会把孤儿服务端当成别人拉起的，退出时不收尾
        if (_process is null)
        {
            var orphan = LoadOrphanPid(serverExe);
            if (orphan > 0)
            {
                try
                {
                    _process = Process.GetProcessById(orphan);
                    _adoptedPid = orphan;
                    Log.Info($"接管上次遗留的服务端 pid={orphan}");
                    ProcessJob.Assign(_process);
                }
                catch
                {
                    _adoptedPid = 0;
                }
            }
        }

        // 已就绪：直接复用，不另起一个
        if (await PingAsync(api, ct))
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
            {
                ClearPid();
                throw new InvalidOperationException(
                    Loc.F("errServerCrashed", _process.ExitCode, Settings.ServerLogPath));
            }

            if (await PingAsync(api, ct)) return;

            await Task.Delay(1000, ct);
        }

        var tail = ReadServerLogTail();

        // 已有服务端进程却始终 ping 不通：多半是上次残留进程占着端口，给出针对性诊断
        if (alreadyBooting)
            throw new TimeoutException(
                Loc.F("errServerStuck", processName, _settings.ServerAddress, Settings.ServerLogPath)
                + "\n" + Loc.F("serverLogTail", tail));

        throw new TimeoutException(
            Loc.F("errServerTimeout", (int)StartupTimeout.TotalMinutes, Settings.ServerLogPath)
            + "\n" + Loc.F("serverLogTail", tail));
    }

    /// <summary>包一层 ping：失败时把异常信息记到 LastPingError，便于卡死诊断。</summary>
    private async Task<bool> PingAsync(SptApi api, CancellationToken ct)
    {
        try
        {
            if (await api.PingAsync(ct)) return true;
            LastPingError = $"ping 无响应（地址 {_settings.ServerAddress}）";
            return false;
        }
        catch (Exception ex)
        {
            LastPingError = ex.ToString();
            return false;
        }
    }

    /// <summary>服务端日志尾部最后 25 行，读不到返回空串。</summary>
    private static string ReadServerLogTail()
    {
        try
        {
            if (!File.Exists(Settings.ServerLogPath)) return "";
            return string.Join("\n", File.ReadLines(Settings.ServerLogPath).TakeLast(25));
        }
        catch
        {
            return "";
        }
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
        SavePid(_process.Id);
        ProcessJob.Assign(_process);
        progress.Report(Loc.T("startingServer"));
    }

    public void Stop()
    {
        try
        {
            // 本次拉起的：连同子进程一起杀
            if (_process is { HasExited: false })
                _process.Kill(entireProcessTree: true);

            // 认领回来的：拿不到子进程树，直接结束
            if (_adoptedPid > 0)
            {
                try
                {
                    using var p = Process.GetProcessById(_adoptedPid);
                    if (!p.HasExited) p.Kill(entireProcessTree: true);
                }
                catch { }
            }
        }
        catch
        {
            // 进程自己先退出了，忽略
        }
        finally
        {
            _adoptedPid = 0;
            ClearPid();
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
