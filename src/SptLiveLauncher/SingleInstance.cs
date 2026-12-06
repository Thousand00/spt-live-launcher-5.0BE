using System.IO.Pipes;
using System.Text;
using System.Threading;
using Avalonia.Threading;

namespace SptLauncher;

/// <summary>
/// 单实例：第一个实例持有命名 Mutex（整个进程生命周期）并监听命名管道；
/// 后续实例通过管道发 "activate" 消息唤醒已有窗口后退出。
/// 任何异常都按「可以获取」处理，绝不因为单实例逻辑导致启动器起不来。
/// </summary>
public static class SingleInstance
{
    private const string MutexName = "SptLiveLauncher-5BE";
    private const string PipeName = "SptLiveLauncher-5BE-ipc";
    private const string ActivateMessage = "activate";

    // 必须由首个实例全程持有，一旦释放第二个实例就能再次拿到 createdNew=true。
    private static Mutex? _ownedMutex;

    /// <summary>
    /// true = 本进程是首个实例；false = 已有实例，调用方应调用 activateExisting() 然后直接退出。
    /// </summary>
    public static bool TryAcquire(out Action? activateExisting)
    {
        activateExisting = null;
        try
        {
            var mutex = new Mutex(false, MutexName, out var createdNew);
            if (createdNew)
            {
                _ownedMutex = mutex; // 持有到进程结束，不 Dispose
                return true;
            }

            // 没拿到所有权：释放这个句柄（它指向的是别人的 Mutex），改为发消息唤醒对方。
            mutex.Dispose();
            activateExisting = SendActivate;
            return false;
        }
        catch
        {
            // 平台不支持 / 权限不足等，一律当作首个实例，保证启动器可用。
            return true;
        }
    }

    private static void SendActivate()
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            client.Connect(1000);
            var bytes = Encoding.UTF8.GetBytes(ActivateMessage + "\n");
            client.Write(bytes, 0, bytes.Length);
            client.Flush();
        }
        catch
        {
            // 已有实例没在监听或管道不可用时静默失败：不能让第二个实例卡住。
        }
    }

    /// <summary>
    /// 仅首个实例调用：后台线程循环监听管道，收到激活消息后在 UI 线程执行 onActivate。
    /// </summary>
    public static void StartListening(Action onActivate)
    {
        try
        {
            var thread = new Thread(() =>
            {
                while (true)
                {
                    try
                    {
                        using var server = new NamedPipeServerStream(
                            PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.None);
                        server.WaitForConnection();

                        using var reader = new StreamReader(server, Encoding.UTF8, false, 64, leaveOpen: true);
                        var message = reader.ReadLine();

                        if (string.Equals(message?.Trim(), ActivateMessage, StringComparison.OrdinalIgnoreCase))
                            Dispatcher.UIThread.Post(onActivate);
                    }
                    catch
                    {
                        // 单次连接失败不能终止监听，稍后重试。
                        Thread.Sleep(200);
                    }
                }
            })
            {
                IsBackground = true,
                Name = "SptLiveLauncher-SingleInstanceListener",
            };
            thread.Start();
        }
        catch
        {
            // 监听启动失败不影响主窗口。
        }
    }
}
