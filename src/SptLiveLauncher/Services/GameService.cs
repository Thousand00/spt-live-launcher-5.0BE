using System.Diagnostics;
using Microsoft.Win32;

namespace SptLauncher.Services;

/// <summary>
/// 与游戏客户端有关的一切：正版校验、客户端版本一致性、启动、等待退出。
///
/// 5.0 BE 适配：
///  · 客户端核心 DLL 位置变了：4.1 是 BepInEx/plugins/spt/spt-core.dll，
///    5.0 BE 实际在 BepInEx/plugins/sptushonka/SPTushonka.Core.dll —— 两个都探测，优先 5.0 的；
///  · 版本比较改为"主次修三段相等"（原版是字符串前缀比较，遇到 "5.0.0-dev"、BLEEDING EDGE 之类会误报）；
///  · 只做检测与启动，**不碰游戏目录里的任何文件**（官方启动器会删 BattlEye/WinPixEventRuntime、打 delta 补丁，这些一律不做）。
/// </summary>
public static class GameService
{
    private const string GameExe = "EscapeFromTarkov.exe";

    // 与官方启动器 Paths.cs 相同的卸载注册表键。
    // 注意：不能再把 Wow6432Node 写进键路径 —— 那是 32 位视图的重定向目录，
    // 用 RegistryView.Registry32 打开时系统会自动重定向，写进去反而找不到。
    private const string BsgUninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\EscapeFromTarkov";
    private const string SteamUninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Steam App 3932890";

    /// <summary>依次尝试 32/64 位视图，找到第一个存在的卸载键。</summary>
    private static RegistryKey? OpenUninstallKey(string path)
    {
        foreach (var view in new[] { RegistryView.Registry32, RegistryView.Registry64 })
        {
            try
            {
                using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                var key = hklm.OpenSubKey(path);
                if (key is not null) return key;
            }
            catch { /* 某些视图不存在时忽略 */ }
        }

        return null;
    }

    /// <summary>5.0 BE 与 4.1 的客户端核心 DLL 候选位置（相对游戏根目录）。</summary>
    public static readonly string[] CoreDllCandidates =
    [
        Path.Combine("BepInEx", "plugins", "sptushonka", "SPTushonka.Core.dll"),
        Path.Combine("BepInEx", "plugins", "spt", "spt-core.dll"),
        Path.Combine("BepInEx", "plugins", "sptushonka", "SPTushonka.SinglePlayer.dll"),
    ];

    public static bool HasLegalCopy()
    {
        if (!OperatingSystem.IsWindows()) return true;

        return OpenUninstallKey(BsgUninstallKey) is not null
            || OpenUninstallKey(SteamUninstallKey) is not null;
    }

    public static string? GetGameExePath(string gamePath) => Path.Combine(gamePath, GameExe);

    /// <summary>游戏版本，如 1.3.5.48982；读不到返回 null。</summary>
    public static string? GetGameVersion(string gamePath)
    {
        var exe = GetGameExePath(gamePath);
        return File.Exists(exe) ? FileVersionInfo.GetVersionInfo(exe).FileVersion : null;
    }

    /// <summary>找客户端核心 DLL 的实际路径（找不到返回 null）。</summary>
    public static string? FindCoreDll(string gamePath, string? configured = null)
    {
        if (!string.IsNullOrWhiteSpace(configured))
        {
            var custom = Path.IsPathRooted(configured) ? configured : Path.Combine(gamePath, configured);
            if (File.Exists(custom)) return custom;
        }

        foreach (var relative in CoreDllCandidates)
        {
            var full = Path.Combine(gamePath, relative);
            if (File.Exists(full)) return full;
        }

        return null;
    }

    public static string? GetCoreDllVersion(string gamePath, string? configured = null)
    {
        var dll = FindCoreDll(gamePath, configured);
        return dll is null ? null : FileVersionInfo.GetVersionInfo(dll).FileVersion;
    }

    /// <summary>
    /// 取版本号的前三段（1.3.5 / 5.0.0），做归一化比较。
    /// 服务端 /launcher/v2/version 可能带 " - BLEEDINGEDGE" 之类的后缀，先切掉。
    /// </summary>
    public static string NormalizeTriple(string? version)
    {
        if (string.IsNullOrWhiteSpace(version)) return "";

        var head = version.Split(" - ", 2)[0].Trim();
        var cut = head.IndexOfAny(['-', '+', ' ']);
        if (cut > 0) head = head[..cut];

        var parts = head.Split('.');
        return parts.Length >= 3 ? $"{parts[0]}.{parts[1]}.{parts[2]}" : head;
    }

    /// <summary>
    /// 版本一致性检查：客户端核心 DLL 的主次修三段必须和服务端三段完全相等。
    /// 返回 null 表示通过，否则返回给玩家看的问题描述。
    /// </summary>
    public static string? CheckVersionMismatch(string gamePath, string? serverVersion, string? configuredDll = null)
    {
        var dll = FindCoreDll(gamePath, configuredDll);
        if (dll is null) return Loc.F("errNoSptCore", string.Join(" / ", CoreDllCandidates));

        var client = FileVersionInfo.GetVersionInfo(dll).FileVersion ?? "";
        if (string.IsNullOrWhiteSpace(serverVersion)) return null;

        var server = NormalizeTriple(serverVersion);
        var clientTriple = NormalizeTriple(client);

        return string.Equals(server, clientTriple, StringComparison.OrdinalIgnoreCase)
            ? null
            : Loc.F("errVersionMismatch", server, client);
    }

    /// <summary>
    /// 游戏版本与服务器兼容版本是否对得上（仅当两边都能解析时检查）。
    ///
    /// 两边段数不一样，必须按语义对齐：
    ///   · 服务端 core.json 的 compatibleTarkovVersion 是五段，形如 1.3.5.1.48982
    ///     （主.次.补丁.热修.构建号）；
    ///   · 游戏 EscapeFromTarkov.exe 的 FileVersion 是四段，形如 1.3.5.48982
    ///     （主.次.补丁.构建号），没有"热修"那一段。
    /// 所以能真正对齐的是：前三段全等 + 最后一段（构建号）全等，中间的热修段不参与比较。
    ///
    /// 反例（曾经放行过的错误）：exe 1.3.4.48982 对服务端 1.3.5.1.48982，
    /// 补丁号 4 ≠ 5 必须拦截，不能因为主次相同就放过。
    /// </summary>
    public static bool GameMatchesServer(string? gameVersion, string? serverEftVersion)
    {
        if (string.IsNullOrWhiteSpace(gameVersion) || string.IsNullOrWhiteSpace(serverEftVersion)) return true;

        var sParts = serverEftVersion.Trim().Split('.');
        var gParts = gameVersion.Trim().Split('.');

        // 段数不足 4 时没有构建号可比，退化成整串相等（4.1 若给出四段/三段版本号也能正确处理）
        if (sParts.Length < 4 || gParts.Length < 4)
            return string.Equals(NormalizeTriple(serverEftVersion), NormalizeTriple(gameVersion),
                                  StringComparison.OrdinalIgnoreCase);

        var sameTriple = gParts[0] == sParts[0] && gParts[1] == sParts[1] && gParts[2] == sParts[2];
        var sameBuild = string.Equals(gParts[^1], sParts[^1], StringComparison.OrdinalIgnoreCase);

        return sameTriple && sameBuild;
    }

    /// <summary>用官方启动器完全相同的参数启动游戏。</summary>
    public static Process Launch(string gamePath, string profileId, string serverAddress)
    {
        var exe = GetGameExePath(gamePath);
        if (!File.Exists(exe))
            throw new FileNotFoundException(Loc.F("errGameExe", exe));

        // 参数格式与 BSG/SPT 官方启动器一致（单引号是必须的，服务端按这个格式解析 JSON）
        var args = $"-force-gfx-jobs native -token={profileId} " +
                   $"-config={{'BackendUrl':'https://{SptHttp.Normalize(serverAddress)}','Version':'live','MatchingVersion':'live'}}";

        var process = Process.Start(new ProcessStartInfo(exe, args)
        {
            UseShellExecute = false,
            WorkingDirectory = gamePath,
        }) ?? throw new InvalidOperationException(Loc.F("errGameExe", exe));

        Log.Info($"已启动游戏 pid={process.Id} 参数={args}");
        return process;
    }

    /// <summary>
    /// 等游戏退出。5.0 的启动器打包成 SPTushonka.Launcher.exe，游戏本体进程名仍是 EscapeFromTarkov。
    /// 先给一段冷启动时间（原版 12s），之后每 3 秒查一次。
    /// </summary>
    public static async Task WaitForExitAsync(TimeSpan startDelay, CancellationToken ct = default)
    {
        await Task.Delay(startDelay, ct);

        while (!ct.IsCancellationRequested)
        {
            var procs = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(GameExe));
            var running = procs.Length > 0;
            foreach (var p in procs) p.Dispose();

            if (!running) return;
            await Task.Delay(TimeSpan.FromSeconds(3), ct);
        }
    }

    /// <summary>游戏是否正在运行（用于界面上显示"游戏运行中"）。</summary>
    public static bool IsGameRunning()
    {
        var procs = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(GameExe));
        var running = procs.Length > 0;
        foreach (var p in procs) p.Dispose();
        return running;
    }
}
