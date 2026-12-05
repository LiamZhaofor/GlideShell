using GlideShell.Core.Desktops;

namespace GlideShell.Tests.Desktops;

public class DesktopSwipeRoutingTests
{
    [Theory]
    // 总览开着：一律交给总览（只有一页时它什么也不做），不另起切桌面覆盖层盖在总览上（#24）
    [InlineData(true, false, 1, DesktopSwipeRoute.Overview)]
    [InlineData(true, true, 1, DesktopSwipeRoute.Overview)]
    [InlineData(true, false, 3, DesktopSwipeRoute.Overview)]
    [InlineData(true, true, 3, DesktopSwipeRoute.Overview)]
    [InlineData(true, true, -1, DesktopSwipeRoute.Overview)]
    // 总览没开、有多个桌面：照常跟手切
    [InlineData(false, false, 3, DesktopSwipeRoute.Switch)]
    [InlineData(false, true, 2, DesktopSwipeRoute.Switch)]
    // 只有一个桌面：触摸板照旧弹一下（与系统一样），按住鼠标键左右拖什么也不做
    [InlineData(false, false, 1, DesktopSwipeRoute.Switch)]
    [InlineData(false, true, 1, DesktopSwipeRoute.None)]
    // 不知道有几个桌面：按有多个处理
    [InlineData(false, true, -1, DesktopSwipeRoute.Switch)]
    [InlineData(false, false, -1, DesktopSwipeRoute.Switch)]
    public void Horizontal_swipes_go_to_the_overview_the_switcher_or_nowhere(bool overview, bool mouse, int desktops, DesktopSwipeRoute expected)
        => Assert.Equal(expected, DesktopSwipeRouting.Choose(overview, mouse, desktops));
}
