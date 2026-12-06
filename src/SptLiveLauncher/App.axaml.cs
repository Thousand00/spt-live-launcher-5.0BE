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
            window.SetupTrayIcon();
            window.Closing += (_, e) =>
            {
                if (!window.ExitRequested)
                {
                    e.Cancel = true;
                    window.HideToTray();
                    return;
                }

                window.DisposeTray();
                window.OnClosingCleanup();
            };
            desktop.MainWindow = window;
            SingleInstance.StartListening(() => window.ShowFromTray());
        }

        base.OnFrameworkInitializationCompleted();
    }
}
