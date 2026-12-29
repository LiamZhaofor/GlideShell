namespace GlideShell.Platform.Shell;

/// <summary>判断前台窗口是不是全屏所需的原始属性（由 <see cref="ForegroundMonitor"/> 从 Win32 读取）。</summary>
/// <param name="CoversMonitor">窗口矩形铺满整块显示器（连任务栏那一条也盖住）。</param>
/// <param name="Caption">有标题栏样式（WS_CAPTION）；自绘标题栏的程序（浏览器、VS Code）平时也带着它。</param>
/// <param name="ThickFrame">有可调大小的边框（WS_THICKFRAME）。</param>
/// <param name="Layered">分层窗口（WS_EX_LAYERED）：半透明的遮罩多半是它，游戏、播放器不用。</param>
public readonly record struct FullscreenProbe(
    bool Visible,
    bool Minimized,
    int Cloaked,
    string ClassName,
    bool CoversMonitor,
    bool Maximized,
    bool Caption,
    bool ThickFrame,
    bool ToolWindow,
    bool AppWindow,
    bool NoActivate,
    bool Topmost,
    bool Layered);

/// <summary>
/// 「全屏」的定义（纯函数，可测）：铺满整块屏、没有标题栏和边框的程序窗口，也就是无边框全屏（游戏、播放器、放映、浏览器按 F11）。
/// 独占全屏的 D3D 程序另由外壳报告，见 <see cref="ForegroundMonitor.IsFullscreenNow"/>。
/// <list type="bullet">
/// <item>最大化不是全屏。任务栏自动隐藏、或那块屏上不显示任务栏时，最大化的窗口也会铺满整块屏，只看大小会误判：
/// 区别在于最大化时标题栏与边框的样式还在（自绘标题栏的程序也一样），进全屏时程序会把它们去掉。</item>
/// <item>也不能反过来只看「是不是最大化」：浏览器从最大化按 F11 进全屏后，最大化的标志还留着（实测 Edge）。</item>
/// <item>截图工具盖在屏幕上的那一层不是全屏（#27）：它们是置顶的工具窗口（实测系统截图、PixPin），用户正要在上面拖选区。</item>
/// </list>
/// </summary>
public static class FullscreenFilter
{
    /// <summary>返回 null 表示是全屏；否则返回为什么不算（写日志用）。</summary>
    public static string? Reject(in FullscreenProbe w)
    {
        if (!w.Visible || w.Minimized) return "不可见或已最小化";
        if (w.Cloaked != 0) return "被隐藏（其他虚拟桌面或挂起）";
        if (w.ClassName is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return "桌面或任务栏";
        if (!w.CoversMonitor) return "没有铺满显示器";
        if (w.Caption && w.ThickFrame) return w.Maximized ? "只是最大化" : "带标题栏和边框的普通窗口";
        if (w.Maximized && (w.Caption || w.ThickFrame)) return "只是最大化";
        if (w.ToolWindow && !w.AppWindow) return "工具窗口（截图之类的覆盖层）";
        if (w.NoActivate && !w.AppWindow) return "不可激活的覆盖层";
        if (w.Topmost && w.Layered) return "置顶的半透明覆盖层";
        return null;
    }
}
