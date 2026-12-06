using System.Text.Json;
using SptLauncher.Services;

namespace SptLauncher;

/// <summary>
/// 启动器设置，存放在 exe 旁边的 SptLiveLauncher.json。
/// 与原版（SPT 4.1）的字段兼容，可直接沿用旧配置文件。
/// </summary>
public sealed class Settings
{
    /// <summary>服务器地址（含端口），与官方启动器一致。</summary>
    public string ServerAddress { get; set; } = DefaultServerAddress;

    /// <summary>服务端可执行文件路径：绝对路径，或相对启动器目录。</summary>
    public string ServerExe { get; set; } = DefaultServerExe;

    /// <summary>游戏目录。留空 = 启动器所在目录的上一级（安装在 SPT_Runtime 里时即游戏根目录）。</summary>
    public string? GamePath { get; set; }

    /// <summary>关闭启动器时，是否结束由启动器自己拉起的服务端。</summary>
    public bool StopServerOnExit { get; set; } = true;

    /// <summary>启动游戏时最小化启动器。</summary>
    public bool MinimizeOnLaunch { get; set; } = true;

    /// <summary>上次使用的账号名。</summary>
    public string? LastProfile { get; set; }

    /// <summary>"ru" / "en"。留空 = 跟随 Windows 语言。</summary>
    public string? Language { get; set; }

    /// <summary>配色主题："teal" / "classic" / "midnight"。</summary>
    public string Theme { get; set; } = "teal";

    // ---------------------------------------------------------------- 5.0 BE 适配项

    /// <summary>
    /// 服务端 exe 名。5.0 BE 用 SPT.Server.exe；Tushonka 首发版与官方相同，保留字段便于换发行包。
    /// </summary>
    public static string DefaultServerExe => "SPT.Server.exe";

    public const string DefaultServerAddress = "127.0.0.1:6969";

    /// <summary>
    /// 客户端核心插件的相对路径（用于版本一致性校验）。
    /// 4.1: BepInEx/plugins/spt/spt-core.dll；5.0: BepInEx/plugins/sptushonka/SPTushonka.Core.dll。
    /// 留空则自动探测。
    /// </summary>
    public string? ClientCoreDll { get; set; }

    /// <summary>
    /// 跳过"已安装正版 EFT"检查（仅在你确定装的是正版、但注册表里查不到时使用）。
    /// </summary>
    public bool SkipLicenseCheck { get; set; }

    /// <summary>启动游戏后等待进程出现的超时秒数（Tushonka 首次 patching 会比 4.1 慢）。</summary>
    public int GameStartTimeoutSeconds { get; set; } = 180;

    public bool ShowForgeCard { get; set; } = true;
    public bool ShowProfileCard { get; set; } = true;
    public bool ShowGithubCard { get; set; } = true;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static string BaseDir => AppContext.BaseDirectory;
    public static string FilePath => Path.Combine(BaseDir, "SptLiveLauncher.json");
    public static string ServerLogPath => Path.Combine(BaseDir, "SptLiveLauncher-server.log");

    /// <summary>记录"由启动器拉起的服务端"的 pid，启动器被强杀后下次仍能认领并收尾。</summary>
    public static string ServerPidPath => Path.Combine(BaseDir, "SptLiveLauncher-server.pid");
    public static string LauncherLogPath => Path.Combine(BaseDir, "SptLiveLauncher.log");
    public static string ErrorLogPath => Path.Combine(BaseDir, "SptLiveLauncher.errors.log");

    /// <summary>游戏根目录的标志文件；有它才认为这一层就是游戏根目录。</summary>
    private const string GameMarker = "EscapeFromTarkov.exe";

    public string ResolveGamePath()
    {
        if (!string.IsNullOrWhiteSpace(GamePath)) return Path.GetFullPath(GamePath);

        // 只做一次零成本的推断：装在 <游戏>\SPT.LiveLauncher 时，上一级就是游戏根目录。
        // 刻意不做任何盘符遍历 / 注册表查找 —— 扫盘会让人怀疑，找不到就让用户在设置里自己指定。
        var parent = Directory.GetParent(BaseDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        return parent?.FullName ?? BaseDir;
    }

    /// <summary>当前解析出的游戏目录是否真的可用（用来提示用户去设置里指定）。</summary>
    public bool GamePathLooksValid() =>
        File.Exists(Path.Combine(ResolveGamePath(), GameMarker));

    public string ResolveServerExe()
    {
        if (Path.IsPathRooted(ServerExe)) return ServerExe;

        var local = Path.Combine(BaseDir, ServerExe);
        if (File.Exists(local)) return local;

        // 兜底：<游戏>/SPT_Runtime/ 或 <游戏>/SPT/
        foreach (var folder in new[] { "SPT_Runtime", "SPT" })
        {
            var inGame = Path.Combine(ResolveGamePath(), folder, ServerExe);
            if (File.Exists(inGame)) return inGame;
        }

        return local;
    }

    public static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var loaded = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath));
                if (loaded is not null) return loaded;
            }
        }
        catch (Exception ex)
        {
            // 配置损坏：保留坏文件，写一份新的，避免玩家设置悄悄丢掉
            try { File.Copy(FilePath, FilePath + ".bak", overwrite: true); } catch { /* 尽力而为 */ }
            Log.Warn($"配置读取失败，已重置：{ex.Message}");
        }

        var settings = new Settings();
        settings.Save();
        return settings;
    }

    public void Save()
    {
        try { File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json)); }
        catch (Exception ex) { Log.Warn($"配置保存失败：{ex.Message}"); }
    }
}
