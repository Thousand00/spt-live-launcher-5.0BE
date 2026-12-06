using Avalonia;

namespace SptLauncher;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // 单实例：已有实例时唤醒它的窗口后直接退出，不启动第二套界面/服务端。
        if (!SingleInstance.TryAcquire(out var activateExisting))
        {
            activateExisting?.Invoke();
            return 0;
        }

        try
        {
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            // 界面都没起来的情况下，至少让玩家能在日志里看到原因
            Log.Error("未捕获异常，启动器退出", ex);
            throw;
        }
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
