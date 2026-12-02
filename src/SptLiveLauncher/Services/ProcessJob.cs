using System.Diagnostics;
using System.Runtime.InteropServices;

namespace SptLauncher.Services;

/// <summary>
/// 用一个 Windows Job 对象兜住服务端进程：Job 设了 KILL_ON_JOB_CLOSE，
/// 句柄只由启动器持有 —— 启动器无论是正常退出、崩溃，还是被任务管理器 / taskkill 强杀，
/// 进程句柄都会被系统回收，Job 随之关闭，内核直接把里面的服务端一起干掉。
/// 这样就不会出现"启动器没了、服务端还在后台跑"的幽灵进程。
///
/// 只把服务端塞进 Job，**不**把启动器自己塞进去：
/// 否则启动器一死，它拉起的游戏进程也会被连带杀掉。
/// </summary>
internal static class ProcessJob
{
    private const int JobInfoClassExtendedLimit = 9;
    private const uint JobObjectLimitKillOnJobClose = 0x2000;

    // 故意不关闭这个句柄，让它随进程生命周期存活。
    private static IntPtr _job;
    private static bool _failed;

    /// <summary>创建 Job；失败时只是没有兜底，不影响正常功能，所以只记一条日志。</summary>
    public static void EnsureCreated()
    {
        if (_job != IntPtr.Zero || _failed) return;

        if (!OperatingSystem.IsWindows())
        {
            _failed = true;
            return;
        }

        try
        {
            _job = CreateJobObjectW(IntPtr.Zero, null);
            if (_job == IntPtr.Zero)
            {
                _failed = true;
                Log.Warn($"创建 Job 对象失败（Win32 错误 {Marshal.GetLastWin32Error()}），强杀兜底不可用");
                return;
            }

            var info = new JobObjectExtendedLimitInformation
            {
                BasicLimitInformation = { LimitFlags = JobObjectLimitKillOnJobClose },
            };

            var length = Marshal.SizeOf<JobObjectExtendedLimitInformation>();
            var buffer = Marshal.AllocHGlobal(length);
            try
            {
                Marshal.StructureToPtr(info, buffer, false);
                if (!SetInformationJobObject(_job, JobInfoClassExtendedLimit, buffer, (uint)length))
                {
                    _failed = true;
                    Log.Warn($"设置 Job 限制失败（Win32 错误 {Marshal.GetLastWin32Error()}），强杀兜底不可用");
                    CloseHandle(_job);
                    _job = IntPtr.Zero;
                }
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        catch (Exception ex)
        {
            _failed = true;
            Log.Warn($"初始化 Job 失败：{ex.Message}（强杀兜底不可用）");
        }
    }

    /// <summary>把进程放进 Job。已经启动过的进程也能放，所以孤儿进程同样能兜住。</summary>
    public static bool Assign(Process process)
    {
        if (!OperatingSystem.IsWindows()) return false;

        EnsureCreated();
        if (_job == IntPtr.Zero) return false;

        try
        {
            if (!AssignProcessToJobObject(_job, process.Handle))
            {
                Log.Warn($"把服务端放进 Job 失败（Win32 错误 {Marshal.GetLastWin32Error()}），该进程不受强杀兜底保护");
                return false;
            }

            Log.Info($"服务端已纳入强杀兜底（pid={process.Id}）");
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn($"把服务端放进 Job 失败：{ex.Message}");
            return false;
        }
    }

    // ---------------------------------------------------------------- P/Invoke

    [StructLayout(LayoutKind.Sequential)]
    private struct JobObjectBasicLimitInformation
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public nuint MinimumWorkingSetSize;
        public nuint MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public nuint Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters
    {
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JobObjectExtendedLimitInformation
    {
        public JobObjectBasicLimitInformation BasicLimitInformation;
        public IoCounters IoInfo;
        public nuint ProcessMemoryLimit;
        public nuint JobMemoryLimit;
        public nuint PeakProcessMemoryUsed;
        public nuint PeakJobMemoryUsed;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateJobObjectW(IntPtr securityAttributes, string? name);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetInformationJobObject(
        IntPtr job, int infoClass, IntPtr info, uint length);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);
}
