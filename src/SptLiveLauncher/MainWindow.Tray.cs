using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;

namespace SptLauncher;

/// <summary>
/// 系统托盘支持：与主窗口 MainWindow.axaml.cs 是同一个 partial 类。
/// </summary>
public partial class MainWindow
{
    private TrayIcon? _trayIcon;
    private NativeMenu? _trayMenu;
    private bool _trayDisposed;

    /// <summary>只有托盘「退出」和菜单真正退出才置 true；关窗缩托盘不置位。</summary>
    public bool ExitRequested { get; private set; }

    /// <summary>App 创建窗口后调用，建托盘图标和菜单。</summary>
    public void SetupTrayIcon()
    {
        try
        {
            WindowIcon? icon = null;
            try
            {
                // 复用项目里已有的窗口图标资源
                var uri = new Uri("avares://SPT.LiveLauncher/assets/icon/app-64.png");
                icon = new WindowIcon(AssetLoader.Open(uri));
            }
            catch (Exception ex)
            {
                Log.Warn("托盘图标加载失败，将使用无图标托盘：" + ex.Message);
            }

            var openItem = new NativeMenuItem(Loc.T("trayOpen"));
            openItem.Click += (_, _) => ShowFromTray();

            var playItem = new NativeMenuItem(Loc.T("trayPlay"));
            playItem.Click += (_, _) =>
            {
                if (_ready) _ = PlayAsync();
            };

            var exitItem = new NativeMenuItem(Loc.T("trayExit"));
            exitItem.Click += (_, _) => ExitApp();

            _trayMenu = new NativeMenu();
            _trayMenu.Items.Add(openItem);
            _trayMenu.Items.Add(playItem);
            _trayMenu.Items.Add(exitItem);

            _trayIcon = new TrayIcon
            {
                Icon = icon,
                ToolTipText = "SPT Live Launcher (5.0 BE)",
                Menu = _trayMenu,
                IsVisible = true,
            };
            _trayIcon.Clicked += (_, _) => ShowFromTray();

            // Avalonia 11：托盘图标必须挂到 Application.TrayIcons 才会显示。
            var icons = TrayIcon.GetIcons(Application.Current!) ?? new TrayIcons();
            icons.Add(_trayIcon);
            TrayIcon.SetIcons(Application.Current!, icons);
        }
        catch (Exception ex)
        {
            // 托盘创建失败不能影响主窗口
            Log.Warn("系统托盘初始化失败：" + ex.Message);
            _trayIcon = null;
            _trayMenu = null;
            _trayDisposed = false;
        }
    }

    /// <summary>隐藏窗口但不退出，服务端继续跑（不调用 OnClosingCleanup）。</summary>
    public void HideToTray()
    {
        try
        {
            WindowState = WindowState.Minimized;
            ShowInTaskbar = false;
            Hide();
        }
        catch (Exception ex)
        {
            Log.Warn("隐藏到托盘失败：" + ex.Message);
        }
    }

    /// <summary>显示并激活窗口。</summary>
    public void ShowFromTray()
    {
        try
        {
            ShowInTaskbar = true;
            Show();
            WindowState = WindowState.Normal;
            Activate();
        }
        catch (Exception ex)
        {
            Log.Warn("从托盘恢复窗口失败：" + ex.Message);
        }
    }

    /// <summary>真正退出时释放托盘图标。</summary>
    public void DisposeTray()
    {
        try
        {
            if (_trayIcon is null || _trayDisposed) return;
            _trayDisposed = true;
            var icons = TrayIcon.GetIcons(Application.Current!);
            // 从 TrayIcons 移除时 Avalonia 会自动 Dispose，无需再手动 Dispose 一次。
            icons?.Remove(_trayIcon);
        }
        catch (Exception ex)
        {
            Log.Warn("释放托盘图标失败：" + ex.Message);
        }
        finally
        {
            _trayIcon = null;
            _trayMenu = null;
            _trayDisposed = false;
        }
    }

    /// <summary>置 ExitRequested=true 后 Close()。</summary>
    public void ExitApp()
    {
        ExitRequested = true;
        Close();
    }
}
