using GlideShell.Platform.Shell;

namespace GlideShell.Tests.Platform;

/// <summary>「全屏时暂停」的定义：只有无边框全屏（与独占全屏）才算。各组样式都取自真机采样（Win11 26300，2026-12-28）。</summary>
public class FullscreenFilterTests
{
    /// <summary>无边框全屏的游戏 / 播放器 / 放映：WS_POPUP，铺满显示器。</summary>
    private static readonly FullscreenProbe Borderless = new(
        Visible: true, Minimized: false, Cloaked: 0, ClassName: "UnityWndClass", CoversMonitor: true, Maximized: false,
        Caption: false, ThickFrame: false, ToolWindow: false, AppWindow: false, NoActivate: false, Topmost: false, Layered: false);

    /// <summary>最大化的普通窗口；任务栏自动隐藏、或那块屏上没有任务栏时也铺满整块屏。</summary>
    private static readonly FullscreenProbe MaximizedCovering = Borderless with
    {
        ClassName = "Chrome_WidgetWin_1", Maximized = true, Caption = true, ThickFrame = true,
    };

    public static TheoryData<string, FullscreenProbe> Fullscreen => new()
    {
        { "无边框全屏", Borderless },
        { "置顶的无边框全屏", Borderless with { Topmost = true } },
        { "浏览器从还原状态按 F11", Borderless with { ClassName = "Chrome_WidgetWin_1" } },
        { "浏览器从最大化按 F11：最大化的标志还在", Borderless with { ClassName = "Chrome_WidgetWin_1", Maximized = true } },
        { "商店应用全屏", Borderless with { ClassName = "ApplicationFrameWindow", Topmost = true } },
        { "只有标题栏样式、没有边框的旧游戏", Borderless with { Caption = true } },
    };

    public static TheoryData<string, FullscreenProbe> NotFullscreen => new()
    {
        { "最大化，任务栏还在", MaximizedCovering with { CoversMonitor = false } },
        { "最大化后铺满整块屏（任务栏自动隐藏 / 外接屏没有任务栏）", MaximizedCovering },
        { "最大化的商店应用", MaximizedCovering with { ClassName = "ApplicationFrameWindow" } },
        { "最大化的自绘窗口，只留了可调边框", MaximizedCovering with { Caption = false } },
        { "没最大化、手动拉到铺满整块屏的普通窗口", MaximizedCovering with { Maximized = false } },
        { "系统截图的覆盖层（#27）", Borderless with { ClassName = "XamlWindow", Caption = true, Topmost = true, ToolWindow = true } },
        { "PixPin / Snipaste 这类 Qt 截图覆盖层（#27）", Borderless with { ClassName = "Qt51513QWindowToolSaveBits", Topmost = true, ToolWindow = true, Layered = true } },
        { "没有工具窗口样式的半透明遮罩", Borderless with { Topmost = true, Layered = true } },
        { "不可激活的覆盖层", Borderless with { NoActivate = true } },
        { "桌面", Borderless with { ClassName = "Progman", ToolWindow = true } },
        { "最小化了", Borderless with { Minimized = true } },
        { "在别的虚拟桌面上", Borderless with { Cloaked = 2 } },
        { "不可见", Borderless with { Visible = false } },
    };

    [Theory]
    [MemberData(nameof(Fullscreen))]
    public void Borderless_windows_covering_the_monitor_are_fullscreen(string because, FullscreenProbe probe)
        => Assert.True(FullscreenFilter.Reject(probe) is null, $"{because}：{FullscreenFilter.Reject(probe)}");

    [Theory]
    [MemberData(nameof(NotFullscreen))]
    public void Maximized_windows_and_overlays_are_not_fullscreen(string because, FullscreenProbe probe)
        => Assert.True(FullscreenFilter.Reject(probe) is not null, because);

    [Fact]
    public void An_app_window_style_overrides_the_overlay_styles()
        => Assert.Null(FullscreenFilter.Reject(Borderless with { ToolWindow = true, NoActivate = true, AppWindow = true }));
}
