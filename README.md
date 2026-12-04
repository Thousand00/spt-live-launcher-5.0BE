# SPT Live Launcher — 5.0 BE 移植版

把 [spt-live-launcher.](https://github.com/ZhsSHBear/spt-live-launcher.)（原作者 ZhsSHBear）从 **SPT 4.1** 移植到 **SPT 5.0 BE**（Tushonka 整合包，EFT `1.3.5.1.48982`，2026-11-29 版）。

一个独立的桌面启动器：自动拉起 `SPT.Server.exe`、列出账号、一键进游戏。不用先开服务端再开官方启动器。

![界面](docs/screenshot-online.png)

## 快速开始

双击安装目录里的 `SPT.LiveLauncher.exe`（或桌面快捷方式）→ 自动拉起服务端（冷启动约 55 秒，热启动约 7 秒）→ 右上角选账号 → 右下角「进入游戏」。

游戏目录默认取「启动器所在目录的上一级」（正常装在 `<游戏目录>\SPT.LiveLauncher\` 时正好对得上）。对不上就在设置里点「浏览…」选到含 `EscapeFromTarkov.exe` 的那一层。启动器**不扫描硬盘、不遍历盘符、不查注册表找游戏**。

```powershell
# 重新构建（输出到 install\SPT.LiveLauncher-win-x64\）
powershell -ExecutionPolicy Bypass -File scripts\build.ps1

# 安装到游戏目录（只新建 SPT.LiveLauncher 一个子目录）
# -GamePath 必填：脚本不做任何扫描，路径由你指定
powershell -ExecutionPolicy Bypass -File scripts\install.ps1 -GamePath "<你的游戏目录>"

# 卸载（只删上面那个目录和桌面快捷方式）
powershell -ExecutionPolicy Bypass -File scripts\uninstall.ps1 -GamePath "<你的游戏目录>"
```

发布版是**单个 exe**：`SPT.LiveLauncher.exe` 一个文件，自带 .NET 10 运行时，双击就能跑，旁边不需要任何 dll、`deps.json` 或 `runtimeconfig.json`。图标和默认 logo 都已内嵌进 exe。

只有从源码自己编译时才会用到本机的 .NET 10 SDK（本机已有 10.0.9 / 10.0.12）。

## 目录结构

```
spt-live-launcher/
├─ README.md                    ← 本文件
├─ .gitignore
├─ src/SptLiveLauncher/         ← 移植后的源码（.NET 10 + Avalonia 11.3.2）
├─ scripts/                     ← build / install / uninstall 三个 PowerShell 脚本
├─ install/SPT.LiveLauncher-win-x64/  ← 构建产物（单个 exe，约 46 MB，脚本生成，可删）
├─ docs/                        ← 文档与截图
│   ├─ 01-移植说明.md           ← 改了什么、为什么改
│   ├─ 02-版本差异与协议.md     ← 4.1 → 5.0 的 launcher/v2 协议对照
│   ├─ 03-安装与卸载.md         ← 安装步骤、配置项、常见问题
│   └─ screenshot-online.png
├─ refs/                        ← 参考源码（独立 git 克隆，只读，不参与构建）
│   ├─ launcher/                ← SP-Tushonka 官方启动器（net10.0）
│   ├─ modules/                 ← SP-Tushonka 客户端 BepInEx 模块
│   ├─ server-csharp/           ← SP-Tushonka 服务端
│   └─ decompiled/              ← 本地 SPTarkov.Server.Core.dll 的反编译产物
├─ upstream-original/           ← 原 4.1 版 mod 源码（独立 git 克隆，只读）
└─ UI/                          ← 图标原始素材（多尺寸 png + ico）
```

`refs/` 和 `upstream-original/` 都是独立的 git 克隆，只作对照参考，**不参与编译**，已被 `.gitignore` 排除。`install/` 和 `bin/`、`obj/` 同样是生成物。

## 这个版本做了什么

原 mod 是 SPT 4.1 时代的启动器。5.0 BE 换了服务端运行时、换了客户端插件目录、`launcher/v2` 协议也加了字段，直接跑会连不上。主要改动：

- **目标框架 net9.0 → net10.0**，与 5.0 服务端的 `Microsoft.NETCore.App 10.0.0` 对齐
- **客户端核心 DLL 路径**：4.1 的 `BepInEx/plugins/spt/spt-core.dll` 在 5.0 不存在，改探测 `BepInEx/plugins/sptushonka/SPTushonka.Core.dll`（旧路径仍保留兼容）
- **版本号比较**：`5.0.0 - 血色边缘测试版` 这种带后缀的版本要切掉后缀只比前三段，否则必然误报
- **空响应处理**：5.0 对不存在的账号回 `200` + 空 body（不是 404），必须显式识别，否则抛 JSON 反序列化异常
- **`hideProfiles`**：5.0 新增的隐身模式，字段缺省时要当 `false` 处理
- **中文界面**：原版只有 ru/en，扩成 zh/en/ru 三语

细节见 [移植说明](docs/01-移植说明.md)。

## 界面

- 左侧栏：`EFT · SPT / 5.0 BE` 标识 + 环境自检（游戏版本、客户端核心 DLL、服务端 exe）
- 右上角：账号头像菜单（切换账号、新建账号、删档、设置、关闭）
- 底部信息条：游戏版本 / 游戏版 / SPT 版本 / 服务器，右侧「进入游戏」
- 窗口无边框：**只有窗口顶部那条 40 像素的空白带可以拖动窗口**，其余位置拖不动；四边 6 像素是缩放热区

`background.jpg/png/webp` 和 `logo.png/webp` 放在 exe 旁边即可替换背景与 logo，无需重新编译。

程序图标在 `src/SptLiveLauncher/assets/icon/`：`app.ico` 编进 exe（资源管理器/任务栏），`app-256.png` 作为窗口图标打进程序集资源。原始素材在 `UI/`。

## 安全边界

启动器**只读**游戏目录。唯一写入是它自己所在目录下的 `SptLiveLauncher.json` 和两个日志文件。

刻意**不做**官方启动器会做的这些事：删 BattlEye、删 `WinPixEventRuntime.dll`、删 `Uninstall.exe`、写 `*.spt-bak` 备份、跑 `SPT_Data/Launcher/Patches/*.delta` 打补丁。这些都会改动游戏文件，而本机整合包已经打好补丁（`GameAssembly.dll` 与 `.spt-bak` 同为 129803232 字节）。

正版校验也放宽成只记日志、不拦截——BE 整合包玩家的正版可能装在别处，注册表里查不到。

## 服务端生命周期

启动器拉起的 `SPT.Server.exe` 被放进一个 Windows **Job 对象**（`KILL_ON_JOB_CLOSE`），句柄只由启动器持有：

- 正常关窗 → 主动结束服务端，清掉 pid 文件；
- 启动器**崩溃 / 被任务管理器强杀** → 系统回收句柄，Job 关闭，内核直接杀掉服务端。不会留下后台幽灵进程；
- 上次遗留的孤儿服务端 → 启动时按 pid 文件认领，同样放进 Job，下次照样收得掉。

只把服务端放进 Job，**不**把启动器自己放进去，否则启动器一死会连带杀掉它拉起的游戏进程。

## 快速排错

| 现象 | 处理 |
| --- | --- |
| 提示「未找到服务端」 | 检查 `SptLiveLauncher.json` 的 `ServerExe`，应为 `..\SPT_Runtime\SPT.Server.exe` |
| 服务端启动失败 / 超时 | 看同目录 `SptLiveLauncher-server.log`，里面是服务端控制台原样输出 |
| 账号列表为空 | 服务端 `core.json` 的 `features.hideLauncherProfiles` 为 true 时，用账号菜单里的隐藏登录框直接输用户名 |
| 版本不一致提示 | 只比前三段，`5.0.0 - 血色边缘测试版` 的后缀会自动切掉，属正常 |
| 界面文字显示 `—` | 服务端没连上，看左下角「环境自检」和服务端日志 |
| 游戏起不来 | 检查 6969 端口是否被占；`SPT_Data\Launcher\Patches` 目录缺失时客户端可能报未打补丁（本启动器不代打补丁） |

## 许可

沿用上游 MIT 许可，原作者 ZhsSHBear。
