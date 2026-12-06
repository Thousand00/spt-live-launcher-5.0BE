using System.Globalization;
using Avalonia;

namespace SptLauncher;

/// <summary>
/// 简易本地化：字符串放进应用资源 "L.键名"，XAML 里用 {DynamicResource L.键名}，切语言即时生效。
/// 代码里用 Loc.T("键名") / Loc.F("键名", 参数)。
///
/// 5.0 移植改动：
///  · 加入 zh（简体中文）——本移植版作者与用户都是中文环境，默认探测里必须有它；
///  · 版本相关文案改为通用措辞（客户端核心 DLL 在 5.0 叫 SPTushonka.Core.dll，不再是 spt-core.dll）；
///  · 补上 5.0 新增的隐藏档案（hideProfiles）与 EFT 版本号相关文案。
/// </summary>
public static class Loc
{
    public static readonly (string Code, string Name)[] Languages =
    [
        ("zh", "简体中文"),
        ("en", "English"),
        ("ru", "Русский"),
    ];

    public static string Language { get; private set; } = "zh";

    public static string DetectDefault() =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName switch
        {
            "zh" => "zh",
            "ru" or "uk" or "be" => "ru",
            _ => "en",
        };

    public static void Apply(string? language)
    {
        var candidate = string.IsNullOrWhiteSpace(language) ? DetectDefault() : language!;

        // 允许 "zh-CN" 之类的写法
        foreach (var (code, _) in Languages)
        {
            if (candidate.StartsWith(code, StringComparison.OrdinalIgnoreCase))
            {
                candidate = code;
                break;
            }
        }

        Language = Tables.ContainsKey(candidate) ? candidate : DetectDefault();

        var resources = Application.Current?.Resources;
        if (resources is null) return;

        // 先铺英文兜底，再用目标语言覆盖，缺键时不会残留上一个语言
        foreach (var lang in new[] { "en", Language })
        {
            foreach (var (key, value) in Tables[lang])
                resources["L." + key] = value;
        }
    }

    public static string T(string key) =>
        Tables[Language].TryGetValue(key, out var v) ? v :
        Tables["en"].TryGetValue(key, out var e) ? e : key;

    public static string F(string key, params object?[] args)
    {
        try { return string.Format(T(key), args); }
        catch (FormatException) { return T(key); }
    }

    private static readonly Dictionary<string, Dictionary<string, string>> Tables = new()
    {
        // ------------------------------------------------------------------ 英文（基准，键必须齐全）
        ["en"] = new()
        {
            ["play"] = "Play",
            ["inGame"] = "In game",
            ["gameVersion"] = "Game version:",
            ["gameEdition"] = "Account edition:",
            ["sptVersion"] = "SPT version:",
            ["server"] = "Server:",
            ["local"] = "Local",
            ["refresh"] = "⟳  Refresh",
            ["gameFolder"] = "📁  Game folder",
            ["serverLog"] = "📄  Server log",
            ["online"] = "Online",
            ["connecting"] = "Connecting…",
            ["offline"] = "Offline",
            ["noProfile"] = "No profile",
            ["menuProfiles"] = "PROFILES",
            ["menuCreate"] = "Create profile",
            ["menuSettings"] = "Launcher settings",
            ["menuClose"] = "Close launcher",
            ["launcherVersion"] = "launcher version",
            ["connectingTitle"] = "Connecting to server…",
            ["loadingProfiles"] = "Loading profiles…",
            ["startingServer"] = "Starting SPT server…",
            ["serverAlreadyRunning"] = "Server already running",
            ["serverBooting"] = "Server is already starting, waiting…",
            ["errServerNotFound"] = "Server not found: {0}\nPut the launcher next to SPT.Server.exe (usually the SPT_Runtime folder) or set the path in SptLiveLauncher.json (ServerExe).",
            ["errServerCrashed"] = "Server crashed on startup (exit code {0}). Log: {1}",
            ["errServerTimeout"] = "Server did not respond within {0}. Log: {1}",
            ["errTitle"] = "Something went wrong",
            ["retry"] = "Retry",
            ["errNoLegal"] = "Could not find an installed, licensed Escape from Tarkov (BSG launcher or Steam).\nSPT only works on top of a purchased copy.",
            ["gameNotFound"] = "game not found",
            ["errGameExe"] = "Could not find {0}. Check the game folder in settings.",
            ["errNoSptCore"] = "Client core DLL not found: {0}\nSPT is not installed completely (or it is a different SPT version).",
            ["errGameVersionMismatch"] = "Game build {1} does not match the server's required {0}.",
            ["errVersionMismatch"] = "Version mismatch: server {0}, client mod {1}",
            ["errProfileBroken"] = "The server could not load this profile, check the server log.",
            ["errLoginFailed"] = "The server refused to log into this profile.",
            ["errRefresh"] = "Refresh failed: {0}",
            ["errNoProfileSelected"] = "Select or create a profile first.",
            ["createTitle"] = "NEW PROFILE",
            ["createLoginHint"] = "Login (character nickname is set in game on first entry)",
            ["createWatermark"] = "e.g. kent228",
            ["edition"] = "Edition",
            ["cancel"] = "Cancel",
            ["create"] = "Create",
            ["errLoginShort"] = "Login must be at least 3 characters",
            ["errPickEdition"] = "Pick an edition",
            ["errProfileExists"] = "This login is already taken",
            ["errRegisterFailed"] = "Server refused to create the profile",
            ["wipeProfile"] = "Wipe",
            ["errWipeFailed"] = "Server refused to wipe the profile",
            ["confirmWipe"] = "Wipe profile {0}? All progress will be lost.",
            ["confirmWipeTitle"] = "Wipe profile",
            ["settingsTitle"] = "LAUNCHER SETTINGS",
            ["language"] = "Language",
            ["theme"] = "Color theme",
            ["themeTeal"] = "Teal",
            ["themeClassic"] = "Classic",
            ["themeMidnight"] = "Midnight",
            ["serverAddress"] = "Server address",
            ["gamePath"] = "Game folder",
            ["gamePathAuto"] = "empty = parent of the launcher folder",
            ["browse"] = "Browse…",
            ["gamePathHint"] = "Point to the folder containing EscapeFromTarkov.exe. The launcher never scans your drives.",
            ["minimizeOnLaunch"] = "Minimize launcher on game start",
            ["stopServerOnExit"] = "Stop my server process when the launcher closes",
            ["openConfig"] = "Open config file",
            ["save"] = "Save",
            ["fileMissing"] = "File not found: {0}",
            ["sideBroken"] = "broken",
            ["sideNone"] = "no character",
            ["newCharacter"] = "no character yet",
            ["level"] = "Level {0}",
            ["serverHint"] = "Server not running: press Refresh to start it",
            ["startServer"] = "Start server",
            ["hideProfilesTitle"] = "Hidden profiles",
            ["hideProfilesBody"] = "This server hides the profile list. Type your login to enter.",
            ["loginLabel"] = "Login",
            ["enter"] = "Enter",
            ["errLoginMissing"] = "Type the login of an existing profile",
            ["errProfileNotFound"] = "No such profile on the server: {0}",
            ["onlineHint"] = "Pick a profile from the menu in the top right, then press PLAY.",
            ["verified"] = "verified",
            ["close"] = "Close",
            ["errEmptyResponse"] = "The server returned an empty answer (the profile or request was not found).",
            ["errServerAddress"] = "Enter the address as host:port, e.g. 127.0.0.1:6969.",
            ["forgeCard"] = "SPT Forge",
            ["forgeCardHint"] = "Browse and install SPT mods",
            ["profileCard"] = "Current profile",
            ["profileCardHint"] = "Manage your profiles",
            ["githubCard"] = "GitHub",
            ["githubCardHint"] = "Source code and releases",
            ["showForgeCard"] = "Show SPT Forge card",
            ["showProfileCard"] = "Show current profile card",
            ["showGithubCard"] = "Show GitHub card",
            ["openErrorLog"] = "Open error log",
            ["trayOpen"] = "Open launcher",
            ["trayPlay"] = "Play",
            ["trayExit"] = "Exit",
            ["errServerStuck"] = "Server process {0} is still running but {1} is not responding. It may be a leftover process from last time holding the port. End that process or check the log tail: {2}",
            ["serverLogTail"] = "Server log tail: {0}",
            ["errWrittenToFile"] = "Details have been written to the error log: {0}",
        },

        // ------------------------------------------------------------------ 简体中文
        ["zh"] = new()
        {
            ["play"] = "进入游戏",
            ["inGame"] = "游戏运行中",
            ["gameVersion"] = "游戏版本：",
            ["gameEdition"] = "账户版本：",
            ["sptVersion"] = "SPT 版本：",
            ["server"] = "服务器：",
            ["local"] = "本地",
            ["refresh"] = "⟳  刷新",
            ["gameFolder"] = "📁  游戏目录",
            ["serverLog"] = "📄  服务器日志",
            ["online"] = "在线",
            ["connecting"] = "连接中…",
            ["offline"] = "未连接",
            ["noProfile"] = "没有账号",
            ["menuProfiles"] = "账号",
            ["menuCreate"] = "新建账号",
            ["menuSettings"] = "启动器设置",
            ["menuClose"] = "关闭启动器",
            ["launcherVersion"] = "启动器版本",
            ["connectingTitle"] = "正在连接服务器…",
            ["loadingProfiles"] = "正在加载账号…",
            ["startingServer"] = "正在启动 SPT 服务器…",
            ["serverAlreadyRunning"] = "服务器已在运行",
            ["serverBooting"] = "服务器正在启动，请稍候…",
            ["errServerNotFound"] = "找不到服务器：{0}\n请把启动器放在 SPT.Server.exe 旁边（通常是 SPT_Runtime 目录），或在 SptLiveLauncher.json 里设置 ServerExe。",
            ["errServerCrashed"] = "服务器启动失败（退出码 {0}）。日志：{1}",
            ["errServerTimeout"] = "服务器 {0} 内没有响应。日志：{1}",
            ["errTitle"] = "出问题了",
            ["retry"] = "重试",
            ["errNoLegal"] = "没有检测到已安装的正版 Escape from Tarkov（BSG 启动器或 Steam 版）。\nSPT 只能运行在已购买的游戏之上。",
            ["gameNotFound"] = "未找到游戏",
            ["errGameExe"] = "找不到 {0}。请检查设置里的游戏目录。",
            ["errNoSptCore"] = "找不到客户端核心 DLL：{0}\nSPT 没有安装完整，或与当前 SPT 版本不匹配。",
            ["errGameVersionMismatch"] = "游戏版本 {1} 与服务端要求的 {0} 不符。",
            ["errVersionMismatch"] = "版本不一致：服务器 {0}，客户端 {1}",
            ["errProfileBroken"] = "服务器无法加载这个账号，请查看服务器日志。",
            ["errLoginFailed"] = "服务器拒绝了这次登录。",
            ["errRefresh"] = "刷新失败：{0}",
            ["errNoProfileSelected"] = "请先选择一个或新建一个账号。",
            ["createTitle"] = "新建账号",
            ["createLoginHint"] = "登录名（角色昵称在游戏内首次进入时设置）",
            ["createWatermark"] = "例如 kent228",
            ["edition"] = "版本（Edition）",
            ["cancel"] = "取消",
            ["create"] = "创建",
            ["errLoginShort"] = "登录名至少 3 个字符",
            ["errPickEdition"] = "请选择一个版本",
            ["errProfileExists"] = "这个登录名已被占用",
            ["errRegisterFailed"] = "服务器拒绝创建账号",
            ["wipeProfile"] = "删档",
            ["errWipeFailed"] = "服务器拒绝删档",
            ["confirmWipe"] = "确定要删掉账号 {0} 吗？所有进度都会消失。",
            ["confirmWipeTitle"] = "删档确认",
            ["settingsTitle"] = "启动器设置",
            ["language"] = "语言",
            ["theme"] = "配色主题",
            ["themeTeal"] = "青绿",
            ["themeClassic"] = "经典",
            ["themeMidnight"] = "午夜",
            ["serverAddress"] = "服务器地址",
            ["gamePath"] = "游戏目录",
            ["gamePathAuto"] = "留空 = 启动器目录的上一级",
            ["browse"] = "浏览…",
            ["gamePathHint"] = "选到含 EscapeFromTarkov.exe 的那一层。启动器不会扫描你的硬盘。",
            ["minimizeOnLaunch"] = "启动游戏后最小化启动器",
            ["stopServerOnExit"] = "关闭启动器时停止我拉起的服务器进程",
            ["openConfig"] = "打开配置文件",
            ["save"] = "保存",
            ["fileMissing"] = "文件不存在：{0}",
            ["sideBroken"] = "损坏",
            ["sideNone"] = "无角色",
            ["newCharacter"] = "还没有角色",
            ["level"] = "{0} 级",
            ["serverHint"] = "服务器未运行：点刷新会自动启动",
            ["startServer"] = "启动服务器",
            ["hideProfilesTitle"] = "账号已隐藏",
            ["hideProfilesBody"] = "这台服务器隐藏了账号列表，请输入登录名进入。",
            ["loginLabel"] = "登录名",
            ["enter"] = "进入",
            ["errLoginMissing"] = "请输入已存在账号的登录名",
            ["errProfileNotFound"] = "服务器上没有这个账号：{0}",
            ["onlineHint"] = "从右上角菜单选择账号，然后点右下角的「开始」进入游戏。",
            ["verified"] = "已校验",
            ["close"] = "关闭",
            ["errEmptyResponse"] = "服务器返回了空结果（账号或请求不存在）。",
            ["errServerAddress"] = "地址要写成 主机:端口，例如 127.0.0.1:6969。",
            ["forgeCard"] = "SPT Forge",
            ["forgeCardHint"] = "浏览并安装 SPT 模组",
            ["profileCard"] = "当前档案",
            ["profileCardHint"] = "管理你的游戏档案",
            ["githubCard"] = "GitHub",
            ["githubCardHint"] = "源码与发布版本",
            ["showForgeCard"] = "显示 SPT Forge 卡片",
            ["showProfileCard"] = "显示当前档案卡片",
            ["showGithubCard"] = "显示 GitHub 卡片",
            ["openErrorLog"] = "打开错误日志",
            ["trayOpen"] = "打开启动器",
            ["trayPlay"] = "进入游戏",
            ["trayExit"] = "退出",
            ["errServerStuck"] = "服务端进程 {0} 仍在运行，但 {1} 无响应。可能是上次残留进程占着端口，请结束该进程或查看日志尾部：{2}",
            ["serverLogTail"] = "服务端日志尾部：{0}",
            ["errWrittenToFile"] = "详细信息已写入错误日志：{0}",
        },

        // ------------------------------------------------------------------ 俄语（沿用原版文案）
        ["ru"] = new()
        {
            ["play"] = "Играть",
            ["inGame"] = "В игре",
            ["gameVersion"] = "Версия игры:",
            ["gameEdition"] = "Версия аккаунта:",
            ["sptVersion"] = "Версия SPT:",
            ["server"] = "Сервер:",
            ["local"] = "Local",
            ["refresh"] = "⟳  Обновить",
            ["gameFolder"] = "📁  Папка игры",
            ["serverLog"] = "📄  Лог сервера",
            ["online"] = "В сети",
            ["connecting"] = "Подключение…",
            ["offline"] = "Нет связи",
            ["noProfile"] = "Нет профиля",
            ["menuProfiles"] = "ПРОФИЛИ",
            ["menuCreate"] = "Создать профиль",
            ["menuSettings"] = "Настройки лаунчера",
            ["menuClose"] = "Закрыть лаунчер",
            ["launcherVersion"] = "версия лаунчера",
            ["connectingTitle"] = "Подключение к серверу…",
            ["loadingProfiles"] = "Загрузка профилей…",
            ["startingServer"] = "Запускаю сервер SPT…",
            ["serverAlreadyRunning"] = "Сервер уже запущен",
            ["serverBooting"] = "Сервер уже стартует, ждём…",
            ["errServerNotFound"] = "Не нашёл сервер: {0}\nПоложи лаунчер рядом с SPT.Server.exe (обычно папка SPT_Runtime) или пропиши путь в SptLiveLauncher.json (ServerExe).",
            ["errServerCrashed"] = "Сервер упал при запуске (код {0}). Лог: {1}",
            ["errServerTimeout"] = "Сервер не ответил за {0}. Лог: {1}",
            ["errTitle"] = "Чё-то пошло не так",
            ["retry"] = "Повторить",
            ["errNoLegal"] = "Не нашёл установленную лицензионную Escape from Tarkov (BSG-лаунчер или Steam).\nSPT работает только поверх купленной игры.",
            ["gameNotFound"] = "игра не найдена",
            ["errGameExe"] = "Не нашёл {0}. Проверь папку игры в настройках.",
            ["errNoSptCore"] = "Не найден клиентский core DLL: {0}\nSPT установлен не до конца или другой версии.",
            ["errGameVersionMismatch"] = "Версия игры {1} не совпадает с требуемой сервером {0}.",
            ["errVersionMismatch"] = "Версии не совпадают: сервер {0}, клиентский мод {1}",
            ["errProfileBroken"] = "Этот профиль сервер не смог загрузить, проверь лог сервера.",
            ["errLoginFailed"] = "Сервер не пустил в профиль.",
            ["errRefresh"] = "Не удалось обновить: {0}",
            ["errNoProfileSelected"] = "Сначала выбери или создай профиль.",
            ["createTitle"] = "НОВЫЙ ПРОФИЛЬ",
            ["createLoginHint"] = "Логин (ник персонажа задашь в игре при первом входе)",
            ["createWatermark"] = "например, kent228",
            ["edition"] = "Издание",
            ["cancel"] = "Отмена",
            ["create"] = "Создать",
            ["errLoginShort"] = "Логин должен быть не короче 3 символов",
            ["errPickEdition"] = "Выбери издание",
            ["errProfileExists"] = "Такой логин уже занят",
            ["errRegisterFailed"] = "Сервер отказался создать профиль",
            ["wipeProfile"] = "Вайп",
            ["errWipeFailed"] = "Сервер отказался вайпать профиль",
            ["confirmWipe"] = "Вайпнуть профиль {0}? Весь прогресс пропадёт.",
            ["confirmWipeTitle"] = "Вайп профиля",
            ["settingsTitle"] = "НАСТРОЙКИ ЛАУНЧЕРА",
            ["language"] = "Язык",
            ["theme"] = "Тема оформления",
            ["themeTeal"] = "Бирюзовая",
            ["themeClassic"] = "Классика",
            ["themeMidnight"] = "Полночь",
            ["serverAddress"] = "Адрес сервера",
            ["gamePath"] = "Папка игры",
            ["gamePathAuto"] = "пусто = папка рядом с лаунчером",
            ["browse"] = "Обзор…",
            ["gamePathHint"] = "Укажите папку с EscapeFromTarkov.exe. Лаунчер не сканирует диски.",
            ["minimizeOnLaunch"] = "Сворачивать лаунчер при запуске игры",
            ["stopServerOnExit"] = "Останавливать мой процесс сервера при выходе",
            ["openConfig"] = "Открыть конфиг",
            ["save"] = "Сохранить",
            ["fileMissing"] = "Файл не найден: {0}",
            ["sideBroken"] = "сломан",
            ["sideNone"] = "нет персонажа",
            ["newCharacter"] = "персонажа ещё нет",
            ["level"] = "Уровень {0}",
            ["serverHint"] = "Сервер не запущен: нажми «Обновить», чтобы запустить",
            ["startServer"] = "Запустить сервер",
            ["hideProfilesTitle"] = "Профили скрыты",
            ["hideProfilesBody"] = "Сервер скрывает список профилей. Введи логин, чтобы войти.",
            ["loginLabel"] = "Логин",
            ["enter"] = "Войти",
            ["errLoginMissing"] = "Введи логин существующего профиля",
            ["errProfileNotFound"] = "Такого профиля на сервере нет: {0}",
            ["onlineHint"] = "Выберите профиль в меню справа вверху, затем нажмите PLAY.",
            ["verified"] = "проверено",
            ["close"] = "Закрыть",
            ["errEmptyResponse"] = "Сервер вернул пустой ответ (профиль или запрос не найден).",
            ["errServerAddress"] = "Адрес должен быть в виде хост:порт, например 127.0.0.1:6969.",
            ["forgeCard"] = "SPT Forge",
            ["forgeCardHint"] = "Обзор и установка модов SPT",
            ["profileCard"] = "Текущий профиль",
            ["profileCardHint"] = "Управление профилями",
            ["githubCard"] = "GitHub",
            ["githubCardHint"] = "Исходный код и релизы",
            ["showForgeCard"] = "Показывать карточку SPT Forge",
            ["showProfileCard"] = "Показывать карточку текущего профиля",
            ["showGithubCard"] = "Показывать карточку GitHub",
            ["openErrorLog"] = "Открыть лог ошибок",
            ["trayOpen"] = "Открыть лаунчер",
            ["trayPlay"] = "Играть",
            ["trayExit"] = "Выход",
            ["errServerStuck"] = "Процесс сервера {0} всё ещё работает, но {1} не отвечает. Возможно, порт занят остаточным процессом с прошлого раза. Завершите его или проверьте конец лога: {2}",
            ["serverLogTail"] = "Конец лога сервера: {0}",
            ["errWrittenToFile"] = "Подробности записаны в лог ошибок: {0}",
        },
    };
}
