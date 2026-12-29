using GlideShell.Core.Configuration;
using GlideShell.Core.Geometry;
using GlideShell.Core.Gestures;
using GlideShell.Core.Overview;

namespace GlideShell.Tests.Overview;

/// <summary>总览开着时桌面条换样子（#25），以及应用窗口视图里的桌面条（#26）。</summary>
public class DesktopBarRestyleTests
{
    private static readonly RectD Area = new(0, 0, 2560, 1528);
    private const long Later = 3_000_000;

    private sealed class Host : IOverviewHost
    {
        public readonly List<string> Calls = [];
        public void Prewarm() { }
        public void CancelPrewarm() { }
        public void Show() { }
        public void Activate() { }
        public void Closing(long? focusWindowId) { }
        public void Hide(long? focusWindowId) => Calls.Add("Hide");
        public void SwitchDesktop(int desktopIndex) => Calls.Add($"SwitchDesktop:{desktopIndex}");
        public void PageChanged(int desktopIndex) { }
        public void DesktopReorderSettled() { }
    }

    private static List<OverviewArea> Areas(int count, DesktopBarStyle style)
        => [new OverviewArea(Area, 1.5, DesktopBarGeometry.Compute(Area, count, 1.5, style: style))];

    private static DesktopBarState Desktops(int count, DesktopBarStyle style)
        => new(Enumerable.Range(1, count).Select(i => $"桌面 {i}").ToList(), 0, style);

    private static readonly OverviewWindow[] Windows =
    [
        new(1, "一", new RectD(100, 100, 900, 700), false, true, 0, "a"),
        new(2, "二", new RectD(1200, 200, 1000, 800), false, false, 0, "b"),
        new(3, "三", new RectD(400, 800, 1100, 600), false, false, 0, "b"),
    ];

    /// <summary>已经展开停稳的总览：<paramref name="count"/> 个桌面、桌面条是 <paramref name="style"/>。</summary>
    private static (OverviewController C, Host Host, long T) Opened(int count, DesktopBarStyle style)
    {
        var host = new Host();
        var c = new OverviewController(host, () => new OverviewConfig());
        c.SetScene(OverviewScene.Build(Windows, Areas(count, style)));
        c.SetDesktops(Desktops(count, style));
        c.Open(0);
        c.OnShown(0);
        c.Sample(Later);
        return (c, host, Later);
    }

    /// <summary>某一刻画面上各窗口的矩形（只取平铺着的）。</summary>
    private static RectD[] Shown(OverviewController c, long t)
    {
        var frame = c.Sample(t);
        var scene = c.Scene;
        var rects = new RectD[scene.Count];
        OverviewController.WindowRects(scene, frame, rects, new double[scene.Count]);
        return [.. Enumerable.Range(0, scene.Count).Where(scene.IsPresent).Select(i => rects[i])];
    }

    private static void AssertSame(RectD[] expected, RectD[] actual, double tolerance = 0.01)
    {
        Assert.Equal(expected.Length, actual.Length);
        for (int i = 0; i < expected.Length; i++)
        {
            Assert.InRange(actual[i].Left, expected[i].Left - tolerance, expected[i].Left + tolerance);
            Assert.InRange(actual[i].Top, expected[i].Top - tolerance, expected[i].Top + tolerance);
            Assert.InRange(actual[i].Right, expected[i].Right - tolerance, expected[i].Right + tolerance);
            Assert.InRange(actual[i].Bottom, expected[i].Bottom - tolerance, expected[i].Bottom + tolerance);
        }
    }

    private static RectD[] Tiles(int count, DesktopBarStyle style)
        => [.. OverviewScene.Build(Windows, Areas(count, style)).Slots.Select(s => s.Tile)];

    [Theory]
    [InlineData(1, false, OverviewMode.All, DesktopBarStyle.Hidden)]
    [InlineData(1, true, OverviewMode.All, DesktopBarStyle.Hidden)]
    [InlineData(2, false, OverviewMode.All, DesktopBarStyle.Names)]
    [InlineData(2, true, OverviewMode.All, DesktopBarStyle.Expanded)]
    [InlineData(1, true, OverviewMode.App, DesktopBarStyle.Hidden)]
    [InlineData(3, false, OverviewMode.App, DesktopBarStyle.Hidden)]
    [InlineData(3, true, OverviewMode.App, DesktopBarStyle.Expanded)]
    public void Style_follows_the_desktop_count_the_setting_and_the_view(int count, bool always, OverviewMode mode, DesktopBarStyle expected)
        => Assert.Equal(expected, DesktopBarStyles.For(count, always, mode));

    [Theory]
    [InlineData(DesktopBarStyle.Names)]
    [InlineData(DesktopBarStyle.Hidden)]
    [InlineData(DesktopBarStyle.Expanded)]
    public void Unmapping_undoes_the_shift_that_makes_room_for_the_bar(DesktopBarStyle style)
    {
        var bar = DesktopBarGeometry.Compute(Area, 2, 1.5, style: style);
        var tile = new RectD(400, 600, 800, 500);
        foreach (double e in new[] { 0, 0.3, 1 }) AssertSame([tile], [bar.UnmapContent(bar.MapContent(tile, e), e)], 1e-6);
    }

    /// <summary>点「+」从一个桌面变成两个：换样子的那一刻窗口、桌面条都不动，之后窗口排到新位置，桌面条按新样子留在屏幕上。</summary>
    [Theory]
    [InlineData(DesktopBarStyle.Expanded)]
    [InlineData(DesktopBarStyle.Names)]
    public void Adding_the_second_desktop_shows_the_bar_without_reopening_the_overview(DesktopBarStyle style)
    {
        var (c, _, t) = Opened(1, DesktopBarStyle.Hidden);
        c.SetBarHovered(true, t); // 指针推到顶边，桌面条展开，点「+」
        t += Later;
        var before = Shown(c, t);

        Assert.True(c.RestyleBar(Desktops(2, style), Areas(2, style), hovered: true, t));
        var frame = c.Sample(t);
        Assert.Equal(1, frame.BarExpansion, 3); // 还展开着
        Assert.Equal(style == DesktopBarStyle.Expanded, frame.BarPinned);
        AssertSame(before, Shown(c, t));

        c.SetBarHovered(false, t + Later); // 指针移开
        var end = c.Sample(t + 2 * Later);
        Assert.Equal(style == DesktopBarStyle.Expanded ? 1 : 0, end.BarExpansion, 3); // 一直展开的留着，另一种收成桌面名那一排
        AssertSame(Tiles(2, style), Shown(c, t + 2 * Later)); // 与重新打开总览时的排版一样
        Assert.True(end.CardsClickable(-1, OverviewMode.All));
    }

    /// <summary>新建桌面返回时指针已经移开、桌面条正在收回：从此刻的样子接着长到整条，不跳。</summary>
    [Fact]
    public void Turning_into_an_always_expanded_bar_continues_from_where_the_bar_is()
    {
        var (c, _, t) = Opened(1, DesktopBarStyle.Hidden);
        c.SetBarHovered(true, t);
        t += Later;
        c.SetBarHovered(false, t);
        t += 60_000;
        double before = c.Sample(t).BarExpansion;
        var windows = Shown(c, t);
        Assert.InRange(before, 0.1, 0.9);

        Assert.True(c.RestyleBar(Desktops(2, DesktopBarStyle.Expanded), Areas(2, DesktopBarStyle.Expanded), hovered: false, t));
        Assert.Equal(before, c.Sample(t).BarExpansion, 6);
        AssertSame(windows, Shown(c, t));
        double last = before;
        for (long s = t + 8_000; s < t + 400_000; s += 8_000)
        {
            double e = c.Sample(s).BarExpansion;
            Assert.InRange(e - last, -1e-6, 0.15); // 一路长大，没有哪一帧跳
            last = e;
        }
        Assert.Equal(1, c.Sample(t + Later).BarExpansion, 3);
    }

    /// <summary>删到只剩一个桌面：指针还在桌面条上就先展开着，移开才收到顶边；窗口最后占满整块屏。</summary>
    [Theory]
    [InlineData(DesktopBarStyle.Expanded, true)]
    [InlineData(DesktopBarStyle.Expanded, false)]
    [InlineData(DesktopBarStyle.Names, true)]
    public void Removing_the_second_to_last_desktop_tucks_the_bar_away(DesktopBarStyle style, bool hovered)
    {
        var (c, _, t) = Opened(2, style);
        if (hovered) c.SetBarHovered(true, t);
        t += Later;
        var before = Shown(c, t);

        Assert.True(c.RestyleBar(Desktops(1, DesktopBarStyle.Hidden), Areas(1, DesktopBarStyle.Hidden), hovered, t));
        Assert.Equal(1, c.Sample(t).BarExpansion, 3);
        AssertSame(before, Shown(c, t));

        if (hovered)
        {
            Assert.True(c.BarOpening);
            Assert.Equal(1, c.Sample(t + Later).BarExpansion, 3);
            c.SetBarHovered(false, t + Later);
        }
        Assert.Equal(0, c.Sample(t + 2 * Later).BarExpansion, 3);
        AssertSame(Tiles(1, DesktopBarStyle.Hidden), Shown(c, t + 2 * Later));
    }

    [Fact]
    public void Restyling_while_windows_are_still_moving_keeps_their_place_and_speed()
    {
        var (c, _, t) = Opened(1, DesktopBarStyle.Hidden);
        c.SetBarHovered(true, t);
        t += Later;
        c.Sample(t);
        Assert.True(c.RemoveWindow(1, t).Removed); // 其余两个窗口正在补位
        t += 60_000;
        var previous = Shown(c, t - 1_000);
        var before = Shown(c, t);

        Assert.True(c.RestyleBar(Desktops(2, DesktopBarStyle.Expanded), Areas(2, DesktopBarStyle.Expanded), hovered: true, t));
        AssertSame(before, Shown(c, t));
        var next = Shown(c, t + 1_000);
        for (int i = 0; i < before.Length; i++) // 每毫秒的位移没有突变（不顿、不跳）
            Assert.InRange(Math.Abs((next[i].CenterX - before[i].CenterX) - (before[i].CenterX - previous[i].CenterX)), 0, 3);
        Assert.True(c.Scene.IsRemoved(0));
    }

    [Fact]
    public void Other_pages_are_laid_out_for_the_new_style_too()
    {
        var (c, _, t) = Opened(2, DesktopBarStyle.Names);
        var other = OverviewScene.Build([Windows[1] with { Id = 9 }], Areas(2, DesktopBarStyle.Names));
        c.SetPages([c.Scene, other], 0);
        Assert.True(c.RestyleBar(Desktops(2, DesktopBarStyle.Expanded), Areas(2, DesktopBarStyle.Expanded), hovered: false, t));
        Assert.Equal(OverviewScene.Build([Windows[1]], Areas(2, DesktopBarStyle.Expanded)).Slots[0].Tile, c.Pages[1].Slots[0].Tile);
        Assert.Same(c.Pages[0], c.Scene);
    }

    [Fact]
    public void The_bar_is_not_restyled_mid_gesture_or_while_closing()
    {
        var (c, _, t) = Opened(1, DesktopBarStyle.Hidden);
        var down = new GestureEvent { Kind = GestureKind.Swipe, Phase = GesturePhase.Began, Fingers = 3, Axis = GestureAxis.Vertical, Direction = GestureDirection.Down, HostTimeUs = t };
        c.Begin(down);
        Assert.False(c.CanRestyleBar);
        Assert.False(c.RestyleBar(Desktops(2, DesktopBarStyle.Expanded), Areas(2, DesktopBarStyle.Expanded), false, t));
        Assert.Equal(1, c.Desktops.Count); // 什么都没换
        c.End(down with { Phase = GesturePhase.Cancelled, HostTimeUs = t + 10_000 });
        c.Sample(t + Later);
        Assert.True(c.CanRestyleBar);

        c.Close(null, t + Later);
        Assert.False(c.RestyleBar(Desktops(2, DesktopBarStyle.Expanded), Areas(2, DesktopBarStyle.Expanded), false, t + Later));
    }

    [Fact]
    public void The_next_session_opens_the_bar_together_with_the_overview_again()
    {
        var (c, host, t) = Opened(1, DesktopBarStyle.Hidden);
        Assert.True(c.RestyleBar(Desktops(2, DesktopBarStyle.Expanded), Areas(2, DesktopBarStyle.Expanded), false, t));
        c.Close(null, t + 20_000); // 桌面条还没长到整条就收起
        c.Sample(t + Later);
        Assert.Contains("Hide", host.Calls);

        c.Open(t + Later);
        c.OnShown(t + Later);
        var opening = c.Sample(t + Later + 60_000);
        Assert.InRange(opening.Progress, 0.01, 0.99);
        Assert.Equal(opening.Progress, opening.BarExpansion, 6);
    }

    // ---------- 应用窗口视图里的桌面条（#26） ----------

    private static OverviewScene FocusB(OverviewController c, DesktopBarStyle style, long t)
        => c.Scene.Focus(w => w.ProcessName == "b", Areas(2, style), animate: true, relayoutAt: c.RelayoutAt(t), barExpansion: c.BarExpansionAt(t));

    [Fact]
    public void App_view_keeps_a_bar_that_opens_from_the_top_edge()
    {
        var (c, host, t) = Opened(2, DesktopBarStyle.Names);
        var before = Shown(c, t);
        Assert.True(c.FocusApp(FocusB(c, DesktopBarStyle.Hidden, t), t, Desktops(2, DesktopBarStyle.Hidden)));
        AssertSame([before[1], before[2]], Shown(c, t)); // 从总览里的位置重排过去
        t += Later;
        Assert.Equal(0, c.Sample(t).BarExpansion, 6);
        Assert.Equal(2, c.Desktops.Count);

        c.SetBarHovered(true, t); // 指针碰到顶边
        Assert.True(c.BarOpening);
        t += Later;
        Assert.Equal(1, c.Sample(t).BarExpansion, 3);
        var bar = Areas(2, DesktopBarStyle.Hidden)[0].Bar!;
        Assert.All(Shown(c, t), r => Assert.True(r.Top >= bar.ExpandedHeight)); // 窗口往下让位，不被桌面条盖住

        var thumb = bar.Thumbs[0];
        Assert.True(c.BeginDesktopDrag(0, thumb.CenterX, thumb.CenterY, thumb, t)); // 也能拖动排序
        c.FinishDesktopDrag();
        c.GoToDesktop(1, t);
        Assert.Contains("SwitchDesktop:1", host.Calls);
    }

    [Fact]
    public void An_always_expanded_bar_stays_put_when_switching_views()
    {
        var (c, _, t) = Opened(2, DesktopBarStyle.Expanded);
        var all = c.Scene;
        var before = Shown(c, t);
        Assert.True(c.FocusApp(FocusB(c, DesktopBarStyle.Expanded, t), t, Desktops(2, DesktopBarStyle.Expanded)));
        Assert.Equal(1, c.Sample(t).BarExpansion, 3);
        AssertSame([before[1], before[2]], Shown(c, t));
        t += Later;
        var app = Shown(c, t);
        Assert.All(app, r => Assert.True(r.Top >= Areas(2, DesktopBarStyle.Expanded)[0].Bar!.ExpandedHeight));

        Assert.True(c.UnfocusApp(all.ReturnFrom(c.Scene, c.RelayoutAt(t), c.BarExpansionAt(t)), t, Desktops(2, DesktopBarStyle.Expanded)));
        Assert.Equal(1, c.Sample(t).BarExpansion, 3);
        AssertSame(app, [.. Shown(c, t).Skip(1)]);
        AssertSame(before, Shown(c, t + Later));
    }

    /// <summary>桌面条还没收完就点了标题换视图：窗口从此刻画面上的位置走，不跳。</summary>
    [Fact]
    public void Switching_views_while_the_bar_is_still_closing_does_not_jump()
    {
        var (c, _, t) = Opened(2, DesktopBarStyle.Names);
        var all = c.Scene;
        c.SetBarHovered(true, t);
        t += Later;
        c.Sample(t);
        c.SetBarHovered(false, t);
        t += 60_000;
        var before = Shown(c, t);
        Assert.InRange(c.BarExpansionAt(t), 0.1, 0.9);
        Assert.True(c.FocusApp(FocusB(c, DesktopBarStyle.Hidden, t), t, Desktops(2, DesktopBarStyle.Hidden)));
        AssertSame([before[1], before[2]], Shown(c, t));

        t += 30_000;
        var app = Shown(c, t);
        Assert.True(c.UnfocusApp(all.ReturnFrom(c.Scene, c.RelayoutAt(t), c.BarExpansionAt(t)), t, Desktops(2, DesktopBarStyle.Names)));
        AssertSame(app, [.. Shown(c, t).Skip(1)]);
        AssertSame(Tiles(2, DesktopBarStyle.Names), Shown(c, t + Later));
    }

    /// <summary>应用窗口视图里新建了第二个桌面，再回到总览：总览按新的样子排版。</summary>
    [Fact]
    public void Desktops_added_in_app_view_carry_over_to_the_overview()
    {
        var (c, _, t) = Opened(1, DesktopBarStyle.Hidden);
        var all = c.Scene;
        var app = all.Focus(w => w.ProcessName == "b", Areas(1, DesktopBarStyle.Hidden), animate: true);
        Assert.True(c.FocusApp(app, t, Desktops(1, DesktopBarStyle.Hidden)));
        t += Later;
        c.Sample(t);
        Assert.True(c.RestyleBar(Desktops(2, DesktopBarStyle.Expanded), Areas(2, DesktopBarStyle.Expanded), true, t));
        Assert.True(c.Scene.IsExcluded(0)); // 其他程序的窗口照旧不显示
        t += Later;
        c.Sample(t);

        var back = all.Rearrange(Areas(2, DesktopBarStyle.Expanded)).ReturnFrom(c.Scene, c.RelayoutAt(t), c.BarExpansionAt(t));
        Assert.True(c.UnfocusApp(back, t, Desktops(2, DesktopBarStyle.Expanded)));
        AssertSame(Tiles(2, DesktopBarStyle.Expanded), Shown(c, t + Later));
    }
}
