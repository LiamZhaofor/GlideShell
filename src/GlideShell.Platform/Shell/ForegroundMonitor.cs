using System.Runtime.InteropServices;
using GlideShell.Platform.Diagnostics;
using GlideShell.Platform.Native;

namespace GlideShell.Platform.Shell;

/// <summary>前台窗口状态：用于「排除程序」与「全屏时暂停」（什么算全屏见 <see cref="FullscreenFilter"/>）。</summary>
public sealed record ForegroundState(nint Window, string ProcessName);

/// <summary>
/// 跟踪前台窗口（EVENT_SYSTEM_FOREGROUND 事件驱动，进程名只在切换时取一次）。
/// 必须在有消息循环的线程上创建（WINEVENT_OUTOFCONTEXT 通过该线程的消息队列回调）。
/// 跳过本进程的事件：GlideShell 覆盖层成为前台时，仍以用户原来的程序为准。
/// </summary>
public sealed unsafe class ForegroundMonitor : IDisposable
{
    private static ForegroundMonitor? s_instance;
    private nint _hook;
    private volatile ForegroundState _current = new(0, "");

    public ForegroundMonitor()
    {
        if (Interlocked.CompareExchange(ref s_instance, this, null) is not null)
            throw new InvalidOperationException("一个进程只能有一个 ForegroundMonitor");
        _hook = User32.SetWinEventHook(User32.EVENT_SYSTEM_FOREGROUND, User32.EVENT_SYSTEM_FOREGROUND, 0, &OnEvent, 0, 0,
            User32.WINEVENT_OUTOFCONTEXT | User32.WINEVENT_SKIPOWNPROCESS);
        Update(User32.GetForegroundWindow());
    }

    /// <summary>任意线程可读。</summary>
    public ForegroundState Current => _current;

    public event Action<ForegroundState>? Changed;

    /// <summary>任何前台变化（包括任务栏、托盘溢出区、开始菜单这些外壳窗口；不含本进程），在创建线程上回调。</summary>
    public event Action<nint>? RawChanged;

    /// <summary>
    /// 前台是不是全屏程序（任意线程可调用，开销约十几微秒，所以只在手指落下时问一次）：
    /// 独占全屏的 D3D 程序（外壳报告），或前台窗口是无边框全屏（<see cref="FullscreenFilter"/>）。只是最大化的窗口、截图工具的覆盖层都不算。
    /// 不看外壳的「忙」与「演示模式」（见 <see cref="ShellBusyNow"/>）：截图覆盖层、别的屏上的全屏程序、打开了演示设置都会让它这样报。
    /// </summary>
    public bool IsFullscreenNow()
    {
        nint fg = _current.Window;
        if (NotificationState() == Shell32.QUNS_RUNNING_D3D_FULL_SCREEN)
        {
            Report(fg, "独占全屏");
            return true;
        }
        if (fg == 0 || !User32.IsWindow(fg)) return false;
        var probe = Probe(fg);
        string? reason = FullscreenFilter.Reject(probe);
        // 铺满了屏幕却不算全屏的也记下：以后有人说「该暂停没暂停」或反过来，看日志就知道是怎么判断的
        if (probe.CoversMonitor && probe.ClassName is not ("Progman" or "WorkerW")) Report(fg, reason is null ? "无边框全屏" : $"不算全屏：{reason}", probe.ClassName);
        return reason is null;
    }

    /// <summary>
    /// 外壳认为此刻不该打扰用户（任何一块屏上有全屏程序、开着演示设置）。比 <see cref="IsFullscreenNow"/> 宽，
    /// 只用来决定要不要在后台做会打断人的事（自动升级），不用来暂停手势。
    /// </summary>
    public static bool ShellBusyNow() =>
        NotificationState() is Shell32.QUNS_BUSY or Shell32.QUNS_RUNNING_D3D_FULL_SCREEN or Shell32.QUNS_PRESENTATION_MODE;

    private static int NotificationState()
    {
        int state = 0;
        return Shell32.SHQueryUserNotificationState(&state) == 0 ? state : 0;
    }

    private static FullscreenProbe Probe(nint hwnd)
    {
        long style = User32.GetWindowLongPtrW(hwnd, User32.GWL_STYLE), ex = User32.GetWindowLongPtrW(hwnd, User32.GWL_EXSTYLE);
        return new FullscreenProbe(
            Visible: User32.IsWindowVisible(hwnd),
            Minimized: User32.IsIconic(hwnd),
            Cloaked: WindowCatalog.CloakState(hwnd),
            ClassName: WindowCatalog.ClassName(hwnd),
            CoversMonitor: CoversMonitor(hwnd),
            Maximized: (style & 0x01000000 /* WS_MAXIMIZE */) != 0,
            Caption: (style & User32.WS_CAPTION) == User32.WS_CAPTION, // 两个位都要有：WS_BORDER | WS_DLGFRAME
            ThickFrame: (style & 0x00040000 /* WS_THICKFRAME */) != 0,
            ToolWindow: (ex & User32.WS_EX_TOOLWINDOW) != 0,
            AppWindow: (ex & User32.WS_EX_APPWINDOW) != 0,
            NoActivate: (ex & User32.WS_EX_NOACTIVATE) != 0,
            Topmost: (ex & User32.WS_EX_TOPMOST) != 0,
            Layered: (ex & 0x00080000 /* WS_EX_LAYERED */) != 0);
    }

    private static bool CoversMonitor(nint hwnd)
    {
        User32.RECT r;
        if (!User32.GetWindowRect(hwnd, &r)) return false;
        var mi = new User32.MONITORINFO { cbSize = (uint)sizeof(User32.MONITORINFO) };
        if (!User32.GetMonitorInfo(User32.MonitorFromWindow(hwnd, User32.MONITOR_DEFAULTTONEAREST), &mi)) return false;
        var m = mi.rcMonitor;
        return r.Left <= m.Left && r.Top <= m.Top && r.Right >= m.Right && r.Bottom >= m.Bottom;
    }

    /// <summary>判断结果写日志：同一个窗口同样的结果只写一次（每次手指落下都会问，不能刷屏）。不写窗口标题。</summary>
    private void Report(nint hwnd, string result, string className = "")
    {
        var last = _reported;
        if (last is not null && last.Window == hwnd && last.Result == result) return;
        _reported = new FullscreenReport(hwnd, result);
        Log.Info($"全屏判断：{_current.ProcessName}{(className.Length > 0 ? $" [{className}]" : "")} {result}");
    }

    private sealed record FullscreenReport(nint Window, string Result);

    private volatile FullscreenReport? _reported;

    public void Dispose()
    {
        if (_hook != 0)
        {
            User32.UnhookWinEvent(_hook);
            _hook = 0;
        }
        Interlocked.CompareExchange(ref s_instance, null, this);
    }

    private void Update(nint hwnd)
    {
        if (hwnd == 0) return;
        RawChanged?.Invoke(hwnd);
        // 点托盘图标、开始菜单时任务栏会成为前台：不算用户「在用的程序」
        if (WindowCatalog.ClassName(hwnd) is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "NotifyIconOverflowWindow"
            or "TopLevelWindowForOverflowXamlIsland" or "Windows.UI.Core.CoreWindow") return;
        uint pid = 0;
        User32.GetWindowThreadProcessId(hwnd, &pid);
        var state = new ForegroundState(hwnd, WindowCatalog.ProcessName(pid));
        _current = state;
        Changed?.Invoke(state);
    }

    [UnmanagedCallersOnly]
    private static void OnEvent(nint hook, uint eventType, nint hwnd, int idObject, int idChild, uint thread, uint time)
    {
        try
        {
            if (idObject == 0) s_instance?.Update(hwnd);
        }
        catch
        {
            // 非托管回调里不能抛出；状态保持上一次的值
        }
    }
}
