using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace SptLauncher;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        var settings = Settings.Load();
        Loc.Apply(settings.Language);
        AppTheme.Apply(settings.Theme);
        Log.Info($"=== SPT Live Launcher 启动，目录 {Settings.BaseDir} ===");

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new MainWindow();
            // 关窗即退出：按 StopServerOnExit 设置决定是否停掉我们拉起的服务端
            window.Closing += (_, _) => window.OnClosingCleanup();
            desktop.MainWindow = window;
            // 单实例：再次双击时唤起已有窗口
            SingleInstance.StartListening(() =>
            {
                window.Show();
                window.Activate();
            });
        }

        base.OnFrameworkInitializationCompleted();
    }
}
