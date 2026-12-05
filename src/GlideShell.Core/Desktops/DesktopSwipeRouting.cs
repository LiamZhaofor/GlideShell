namespace GlideShell.Core.Desktops;

/// <summary>切桌面的横向手势（四指横滑、按住鼠标键左右拖）交给谁。</summary>
public enum DesktopSwipeRoute
{
    /// <summary>什么也不做（不预热、不出画面）。</summary>
    None,

    /// <summary>总览自己处理：在总览里翻到相邻桌面那一页；只有一页时什么也不做。</summary>
    Overview,

    /// <summary>跟手切桌面的覆盖层（首尾桌面之外是橡皮筋）。</summary>
    Switch,
}

/// <summary>
/// 横向手势的去向（#24）：
/// <list type="bullet">
/// <item>总览开着（任何视图，包括应用窗口视图）：总是交给总览。以前只有一个桌面时交给切桌面，它另起一层覆盖层盖在总览上，
/// 看起来总览先消失、松手后又出现。</item>
/// <item>按住鼠标键左右拖、只有一个桌面：什么也不做——没有别的桌面可切，橡皮筋只是白白盖一层画面。
/// 触摸板的四指横滑照旧弹一下（与系统一样，是「手势认到了、只是没有别的桌面」的反馈）。</item>
/// </list>
/// </summary>
public static class DesktopSwipeRouting
{
    /// <param name="overviewVisible">总览此刻开着（含正在展开、收起）。</param>
    /// <param name="mouse">是鼠标按键手势（不是触摸板）。</param>
    /// <param name="desktops">虚拟桌面个数；不知道（桌面列表没有随系统通知更新）时传负数，按有多个处理。</param>
    public static DesktopSwipeRoute Choose(bool overviewVisible, bool mouse, int desktops)
    {
        if (overviewVisible) return DesktopSwipeRoute.Overview;
        if (mouse && desktops == 1) return DesktopSwipeRoute.None;
        return DesktopSwipeRoute.Switch;
    }
}
