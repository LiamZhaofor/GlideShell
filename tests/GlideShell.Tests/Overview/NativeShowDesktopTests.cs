using GlideShell.Core.Desktops;
using GlideShell.Core.Gestures;

namespace GlideShell.Tests.Overview;

/// <summary>#6：显示桌面改用系统的动画（任务栏按钮）时，手势与触发角发什么、发几次。</summary>
public class NativeShowDesktopTests
{
    private sealed class FakeOverview : IGestureTarget
    {
        public readonly List<string> Calls = [];
        public void Prepare(long hostUs) => Calls.Add("Prepare");
        public void Unprepare(long hostUs) => Calls.Add("Unprepare");
        public void Begin(in GestureEvent e) => Calls.Add("Begin");
        public void Update(in GestureEvent e) => Calls.Add("Update");
        public void End(in GestureEvent e) => Calls.Add("End");
    }

    private static GestureEvent Ev(GesturePhase phase, GestureDirection dir, long t)
        => new(GestureKind.Swipe, phase, 4, GestureAxis.Vertical, dir, 0, dir == GestureDirection.Down ? 20 : -20, 0, 0, t, t);

    /// <summary>桌面显不显示由 toggle 自己翻：和真实情况一样，切换一次状态就变。记下发的是「显示」还是「拉回」。</summary>
    private static NativeShowDesktopGesture Create(bool shown, List<string> calls, FakeOverview overview)
    {
        bool state = shown;
        return new NativeShowDesktopGesture(() => state, wasShown =>
        {
            calls.Add(wasShown ? "Restore" : "Show");
            state = !wasShown;
        }, overview);
    }

    [Fact]
    public void Down_when_the_desktop_is_not_showing_toggles_once_at_begin()
    {
        var calls = new List<string>();
        var g = Create(shown: false, calls, new FakeOverview());
        g.Prepare(0);
        g.Begin(Ev(GesturePhase.Began, GestureDirection.Down, 0));
        g.Update(Ev(GesturePhase.Changed, GestureDirection.Down, 20_000));
        g.End(Ev(GesturePhase.Ended, GestureDirection.Down, 40_000));
        Assert.Equal(["Show"], calls); // 跟手期间和松手都不再动
    }

    [Fact]
    public void Up_when_the_desktop_is_showing_toggles_once_at_begin()
    {
        var calls = new List<string>();
        var g = Create(shown: true, calls, new FakeOverview());
        g.Begin(Ev(GesturePhase.Began, GestureDirection.Up, 0));
        g.Update(Ev(GesturePhase.Changed, GestureDirection.Up, 20_000));
        g.End(Ev(GesturePhase.Ended, GestureDirection.Up, 40_000));
        Assert.Equal(["Restore"], calls); // 拉回：系统的显示桌面命令不会自己拉回，要发拉回命令（#8）
    }

    [Fact]
    public void Up_when_the_desktop_is_not_showing_opens_the_overview_instead()
    {
        var calls = new List<string>();
        var overview = new FakeOverview();
        var g = Create(shown: false, calls, overview);
        g.Prepare(0);
        g.Begin(Ev(GesturePhase.Began, GestureDirection.Up, 0));
        g.Update(Ev(GesturePhase.Changed, GestureDirection.Up, 20_000));
        g.End(Ev(GesturePhase.Ended, GestureDirection.Up, 40_000));
        Assert.Empty(calls); // 没有切换桌面
        Assert.Equal(["Prepare", "Begin", "Update", "End"], overview.Calls);
    }

    [Fact]
    public void Down_when_the_desktop_is_already_showing_does_nothing()
    {
        var calls = new List<string>();
        var overview = new FakeOverview();
        var g = Create(shown: true, calls, overview);
        g.Begin(Ev(GesturePhase.Began, GestureDirection.Down, 0));
        g.End(Ev(GesturePhase.Ended, GestureDirection.Down, 40_000));
        Assert.Empty(calls);
        Assert.Empty(overview.Calls);
    }

    [Fact]
    public void Prewarm_and_cancel_go_to_the_overview_only_while_it_is_not_showing()
    {
        var calls = new List<string>();
        var hidden = new FakeOverview();
        var g = Create(shown: false, calls, hidden);
        g.Prepare(0);
        g.Unprepare(10_000);
        Assert.Equal(["Prepare", "Unprepare"], hidden.Calls);
        Assert.Empty(calls);

        // 桌面显示着：两个方向都用不上总览，不用预热
        var shownOverview = new FakeOverview();
        var shown = Create(shown: true, calls, shownOverview);
        shown.Prepare(0);
        shown.Unprepare(10_000);
        Assert.Empty(shownOverview.Calls);
    }

    [Fact]
    public void Hot_corner_toggle_shows_then_restores()
    {
        // #8：触发角第一次显示桌面，再碰一次要把窗口拉回来（以前两次都发「显示桌面」，第二次什么也不做）
        var calls = new List<string>();
        var g = Create(shown: false, calls, new FakeOverview());
        g.Toggle();
        Assert.Equal(["Show"], calls);
        g.Toggle();
        Assert.Equal(["Show", "Restore"], calls);
        g.Toggle();
        Assert.Equal(["Show", "Restore", "Show"], calls);
    }
}
