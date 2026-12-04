using GlideShell.Core.Configuration;
using GlideShell.Core.Geometry;
using GlideShell.Core.Gestures;
using GlideShell.Core.Overview;

namespace GlideShell.Tests.Overview;

/// <summary>总览里拖动窗口：跟着指针、在桌面条上缩小、放到别的桌面后移走并补位、放在别处飞回原位。</summary>
public class WindowDragTests
{
    private static readonly RectD Area = new(0, 0, 2560, 1528);
    private static readonly DesktopBarGeometry Bar = DesktopBarGeometry.Compute(Area, 3, 1.5);

    private sealed class FakeHost : IOverviewHost
    {
        public readonly List<string> Calls = [];
        public void Prewarm() { }
        public void CancelPrewarm() { }
        public void Show() { }
        public void Activate() => Calls.Add("Activate");
        public void Closing(long? focusWindowId) => Calls.Add($"Closing:{focusWindowId?.ToString() ?? "-"}");
        public void Hide(long? focusWindowId) => Calls.Add($"Hide:{focusWindowId?.ToString() ?? "-"}");
        public void SwitchDesktop(int desktopIndex) => Calls.Add($"SwitchDesktop:{desktopIndex}");
        public void PageChanged(int desktopIndex) => Calls.Add($"PageChanged:{desktopIndex}");
        public void DesktopReorderSettled() => Calls.Add("DesktopReorderSettled");
    }

    private static OverviewScene ThreeWindows() => OverviewScene.Build(
    [
        new OverviewWindow(1, "a", new RectD(100, 200, 900, 700), false, true, 0, "p"),
        new OverviewWindow(2, "b", new RectD(1100, 150, 1000, 800), false, false, 0, "p"),
        new OverviewWindow(3, "c", new RectD(600, 700, 800, 600), false, false, 0, "p"),
    ], [new OverviewArea(Area, 1.5, Bar)]);

    private static (OverviewController C, FakeHost Host, long T) Opened(OverviewScene? scene = null)
    {
        var host = new FakeHost();
        var c = new OverviewController(host, () => new OverviewConfig());
        c.SetScene(scene ?? ThreeWindows());
        c.SetDesktops(new DesktopBarState(["桌面 1", "桌面 2", "桌面 3"], 0));
        c.Open(0);
        c.OnShown(0);
        long t = 2_000_000;
        Assert.True(c.Sample(t).Visible);
        return (c, host, t);
    }

    private static RectD Rect(OverviewController c, long t, int index, out double opacity)
    {
        var scene = c.Scene;
        var rects = new RectD[scene.Count];
        var op = new double[scene.Count];
        OverviewController.WindowRects(scene, c.Sample(t), rects, op);
        opacity = op[index];
        return rects[index];
    }

    // ---------- 场景：移走 / 加入窗口 ----------

    [Fact]
    public void Removing_a_window_keeps_indices_relayouts_the_rest_and_hands_over_the_foreground()
    {
        var scene = ThreeWindows();
        var next = scene.Without(0);
        Assert.Equal(3, next.Count); // 下标不变（缩略图注册按下标）
        Assert.True(next.IsRemoved(0));
        Assert.False(next.IsRemoved(1));
        Assert.False(next.Windows[0].IsForeground);
        Assert.True(next.Windows[1].IsForeground); // 剩下最上层的接过前台（活动阴影）

        // 其余窗口按两个窗口重新排版：与只用这两个窗口排出来的一样
        var only = OverviewScene.Build([scene.Windows[1], scene.Windows[2]], [new OverviewArea(Area, 1.5, Bar)]);
        Assert.Equal(only.Slots[0].Tile, next.Slots[1].Tile);
        Assert.Equal(only.Slots[1].Tile, next.Slots[2].Tile);

        // 重排从旧位置过渡过去
        Assert.Equal(scene.Tile(1, 0), next.Tile(1, 0, 0));
        Assert.Equal(next.Slots[1].Tile, next.Tile(1, 0, 1));

        // 移走的不参与命中与键盘选择
        var old = scene.Tile(0, 0);
        Assert.NotEqual(0, next.HitTest(old.CenterX, old.CenterY, 1, 0, 1));
        for (int i = 0; i < 6; i++) Assert.NotEqual(0, next.Cycle(i % 3, false));
        Assert.Equal(1, next.FirstPresent());
    }

    [Fact]
    public void Adding_a_window_appends_it_and_relayouts()
    {
        var scene = ThreeWindows().Without(2);
        var w = new OverviewWindow(9, "x", new RectD(300, 300, 600, 400), false, false, 0, "p");
        var next = scene.With(w);
        Assert.Equal(4, next.Count);
        Assert.Equal(9, next.Windows[3].Id);
        Assert.True(next.IsRemoved(2));
        Assert.False(next.IsRemoved(3));
        Assert.True(next.Slots[3].Tile.Width > 0);
        Assert.Equal(next.Slots[3].Tile, next.Tile(3, 0, 0)); // 新加入的没有旧位置
    }

    // ---------- 控制器：拖动 ----------

    [Fact]
    public void Dragged_window_follows_the_pointer_and_shrinks_over_the_bar()
    {
        var (c, _, t) = Opened();
        var tile = c.Scene.Tile(1, 0);
        double gx = tile.Left + tile.Width * 0.25, gy = tile.Top + tile.Height * 0.5;
        Assert.True(c.BeginDrag(2, gx, gy, new RectD(0, 0, 200, 150), t));
        Assert.True(c.IsDragging);

        c.DragTo(gx + 300, gy - 100, false, t + 10_000);
        var r = Rect(c, t + 20_000, 1, out double op);
        Assert.Equal(tile.Width, r.Width, 3); // 大小不变
        Assert.Equal(gx + 300, r.Left + r.Width * 0.25, 3); // 按下的那一点跟着指针
        Assert.Equal(gy - 100, r.Top + r.Height * 0.5, 3);
        Assert.Equal(1, op);

        c.DragTo(1000, 60, true, t + 30_000);
        var small = Rect(c, t + 2_000_000, 1, out _);
        Assert.Equal(200, small.Width, 2);
        Assert.Equal(150, small.Height, 2);
        Assert.Equal(1000, small.Left + small.Width * 0.25, 2); // 缩小时指针还在同一个相对位置
        Assert.True(c.Sample(t + 2_000_000).Dragging);
    }

    [Fact]
    public void Dropping_on_another_desktop_flies_into_it_fades_out_and_the_rest_fill_the_gap()
    {
        var (c, _, t) = Opened();
        var before = c.Scene;
        var other = before.Tile(2, 0);
        var tile = before.Tile(1, 0);
        c.BeginDrag(2, tile.CenterX, tile.CenterY, new RectD(0, 0, 200, 150), t);
        c.DragTo(Bar.Thumbs[1].CenterX, Bar.Thumbs[1].CenterY, true, t + 10_000);
        c.Sample(t + 500_000);

        var into = Bar.InThumb(1, before.Windows[1].Source);
        var after = c.EndDrag(into, t + 500_000);
        Assert.NotNull(after);
        Assert.Same(after, c.Scene);
        Assert.True(c.Scene.IsRemoved(1));

        // 刚放下：其余窗口还在原来的位置（从那里开始补位）
        Assert.Equal(other, Rect(c, t + 500_000, 2, out _));
        var mid = Rect(c, t + 600_000, 1, out double midOpacity);
        Assert.True(midOpacity > 0); // 飞行途中还看得见

        var end = Rect(c, t + 3_000_000, 1, out double endOpacity);
        Assert.Equal(0, endOpacity, 3);
        Assert.False(c.IsDragging);
        Assert.Equal(c.Scene.Slots[2].Tile, Rect(c, t + 3_000_000, 2, out _)); // 补位完成
        Assert.NotEqual(other, c.Scene.Slots[2].Tile);
    }

    [Fact]
    public void Dropping_elsewhere_flies_back_to_the_tile()
    {
        var (c, _, t) = Opened();
        var tile = c.Scene.Tile(0, 0);
        c.BeginDrag(1, tile.CenterX, tile.CenterY, new RectD(0, 0, 200, 150), t);
        c.DragTo(tile.CenterX + 400, tile.CenterY + 200, false, t + 10_000);
        c.Sample(t + 20_000);
        Assert.Null(c.EndDrag(null, t + 20_000));
        Assert.True(c.IsDragging); // 飞回途中

        var start = Rect(c, t + 20_000, 0, out _);
        Assert.Equal(tile.CenterX + 400, start.CenterX, 3);
        var end = Rect(c, t + 3_000_000, 0, out double op);
        Assert.Equal(tile, end);
        Assert.Equal(1, op);
        Assert.False(c.IsDragging);
        Assert.False(c.Scene.IsRemoved(0));
    }

    [Fact]
    public void Drag_needs_a_settled_overview_and_blocks_gestures_while_held()
    {
        var host = new FakeHost();
        var c = new OverviewController(host, () => new OverviewConfig());
        c.SetScene(ThreeWindows());
        c.Open(0);
        c.OnShown(0);
        var tile = c.Scene.Tile(0, 0);
        Assert.False(c.BeginDrag(1, tile.CenterX, tile.CenterY, default, 50_000)); // 还在展开

        var (d, _, t) = Opened();
        Assert.False(d.BeginDrag(99, 0, 0, default, t)); // 不在场景里
        Assert.True(d.BeginDrag(1, tile.CenterX, tile.CenterY, default, t));
        d.Begin(new GestureEvent(GestureKind.Swipe, GesturePhase.Began, 3, GestureAxis.Vertical, GestureDirection.Down, 0, 0, 0, 0, t, t));
        d.Update(new GestureEvent(GestureKind.Swipe, GesturePhase.Changed, 3, GestureAxis.Vertical, GestureDirection.Down, 0, 20, 0, 0, t + 10_000, t + 10_000));
        Assert.Equal(1, d.Sample(t + 20_000).Progress, 3); // 拖着窗口时三指手势不接管
    }

    [Fact]
    public void Escape_while_dragging_closes_with_the_window_flying_home()
    {
        var (c, host, t) = Opened();
        var tile = c.Scene.Tile(0, 0);
        c.BeginDrag(1, tile.CenterX, tile.CenterY, default, t);
        c.DragTo(tile.CenterX + 500, tile.CenterY, false, t + 10_000);
        c.Close(null, t + 20_000);
        var end = Rect(c, t + 3_000_000, 0, out _);
        Assert.Equal(c.Scene.Windows[0].Source, end); // 收起后回到真实位置
        Assert.Equal("Hide:-", host.Calls[^1]);
        Assert.False(c.IsDragging);
    }

    [Fact]
    public void A_window_dropped_on_another_page_is_added_to_that_page()
    {
        var (c, _, t) = Opened();
        var pages = new[]
        {
            ThreeWindows(),
            OverviewScene.Build([new OverviewWindow(7, "d", new RectD(100, 100, 800, 600), false, true, 0, "p")], [new OverviewArea(Area, 1.5, Bar)]),
        };
        c.SetPages(pages, 0);
        var tile = c.Scene.Tile(2, 0);
        c.BeginDrag(3, tile.CenterX, tile.CenterY, default, t);
        c.EndDrag(Bar.InThumb(1, c.Scene.Windows[2].Source), t + 10_000);
        int index = c.AddToPage(1, c.Scene.Windows[2] with { IsForeground = false });
        Assert.Equal(1, index);
        Assert.Equal(2, c.Pages[1].Count);
        Assert.True(c.Pages[0].IsRemoved(2));
        Assert.Same(c.Pages[0], c.Scene);
        Assert.Equal(-1, c.AddToPage(0, c.Scene.Windows[2])); // 当前页不能加
    }

    // ---------- 关闭窗口 ----------

    [Fact]
    public void Close_button_sits_on_the_top_left_corner_and_is_a_round_dark_disc_with_a_white_cross()
    {
        var tile = new RectD(400, 300, 800, 500);
        var b = CloseButton.Rect(tile, 1.5);
        Assert.Equal(CloseButton.DiameterDip * 1.5, b.Width, 6);
        Assert.True(b.Contains(tile.Left + 1, tile.Top + 1)); // 盖着窗口左上角
        Assert.True(b.Left < tile.Left && b.Top < tile.Top); // 也露出一点在外面
        Assert.True(CloseButton.Hit(b, b.CenterX, b.CenterY));
        Assert.False(CloseButton.Hit(b, b.Left + 1, b.Top + 1)); // 外接正方形的角不在圆里

        int size = 39;
        var px = CloseButton.Render(size);
        int Alpha(int x, int y) => px[(y * size + x) * 4 + 3];
        int Red(int x, int y) => px[(y * size + x) * 4 + 2];
        Assert.Equal(0, Alpha(0, 0)); // 角上透明
        Assert.Equal(255, Alpha(size / 2, size / 2)); // 正中是「×」的交点：白色不透明
        Assert.Equal(255, Red(size / 2, size / 2));
        Assert.InRange(Alpha(size / 2, 4), 200, 240); // 上方圆底：深色半透明
        Assert.True(Red(size / 2, 4) < 80);
    }

    [Fact]
    public void A_closed_window_shrinks_out_in_place_and_the_rest_fill_the_gap()
    {
        var (c, _, t) = Opened();
        var before = c.Scene;
        var tile = before.Tile(0, 0);
        var other = before.Tile(1, 0);
        Assert.True(c.RemoveWindow(1, t).Removed);
        Assert.True(c.Scene.IsRemoved(0));
        Assert.True(c.Scene.Windows[1].IsForeground);

        var start = Rect(c, t, 0, out double op0);
        Assert.Equal(tile, start);
        Assert.Equal(1, op0);
        Assert.Equal(other, Rect(c, t, 1, out _));

        var end = Rect(c, t + 3_000_000, 0, out double op1);
        Assert.Equal(0, op1, 3);
        Assert.Equal(tile.CenterX, end.CenterX, 3); // 原地缩小
        Assert.True(end.Width < tile.Width);
        Assert.Equal(c.Scene.Slots[1].Tile, Rect(c, t + 3_000_000, 1, out _));
        Assert.Equal(default, c.RemoveWindow(1, t + 3_000_000)); // 已经移走：不用再试
    }

    [Fact]
    public void A_closed_window_draws_no_shadow_while_it_fades_out()
    {
        // #20：关掉的窗口缩略图多半已经没有画面，阴影照画会露出垫在窗口下面的阴影图（一块暗色残影）
        var (c, _, t) = Opened();
        c.RemoveWindow(1, t);
        var frame = c.Sample(t + 100_000);
        Assert.False(frame.Dragging); // 关掉的窗口不占着拖动：接着关别的窗口不用等它淡出
        Assert.NotNull(frame.ClosedFadeOf(1));
        Assert.Null(frame.ClosedFadeOf(2));
        var active = new double[c.Scene.Count];
        OverviewController.ActiveShadowWeights(c.Scene, frame, active);
        Assert.Equal(WindowShadow.None, active[0]);
        Assert.Equal(1, active[1]); // 接过前台的窗口照常是活动阴影
        Assert.Equal(0, active[2]);

        var settled = c.Sample(t + 3_000_000); // 淡出完了：已经完全透明，不再特殊处理
        OverviewController.ActiveShadowWeights(c.Scene, settled, active);
        Assert.All(active, a => Assert.True(a >= 0));
    }

    [Fact]
    public void A_closed_window_starts_fading_at_once()
    {
        // #20：关掉时缩略图多半已经空了，或者只剩一部分（Windows 终端留下一条黑色标题栏）：不先停在不透明，约 150ms 淡完
        var (c, _, t) = Opened();
        Assert.True(c.RemoveWindow(2, t).Removed);
        Rect(c, t + 16_000, 1, out double first);
        Rect(c, t + 50_000, 1, out double early);
        Rect(c, t + 100_000, 1, out double late);
        Rect(c, t + 160_000, 1, out double gone);
        Assert.True(first < 1);
        Assert.True(early < 0.8);
        Assert.True(late < early);
        Assert.Equal(0, gone, 3);
    }

    [Fact]
    public void A_window_being_closed_draws_no_shadow_before_it_is_found_closed()
    {
        // #20：程序收到关闭命令后几毫秒就隐藏窗口（控制台窗口约 15ms），比宿主发现得早：这期间缩略图已经空了，
        // 阴影照画就露出垫在窗口下面的阴影图（信封状的残影）。所以发出关闭命令时就不画它的阴影
        var (c, _, t) = Opened();
        c.CloseRequested(2);
        c.CloseRequested(2); // 连点两下：只记一次
        var frame = c.Sample(t + 10_000);
        Assert.Equal(new long[] { 2 }, frame.ClosingWindows);
        Assert.True(frame.IsClosing(2));
        Assert.False(frame.IsClosing(1));
        var active = new double[c.Scene.Count];
        OverviewController.ActiveShadowWeights(c.Scene, frame, active);
        Assert.Equal(1, active[0]); // 前台窗口照常是活动阴影
        Assert.Equal(WindowShadow.None, active[1]);
        Assert.Equal(0, active[2]);
        Assert.Equal(c.Scene.Tile(1, 0), Rect(c, t + 10_000, 1, out double op)); // 只是不画阴影：还在原位、不透明
        Assert.Equal(1, op);

        // 发现关掉了：移走、原地淡出（同样不画阴影），不再算「正在关」
        Assert.True(c.RemoveWindow(2, t + 20_000).Removed);
        frame = c.Sample(t + 30_000);
        Assert.Null(frame.ClosingWindows);
        OverviewController.ActiveShadowWeights(c.Scene, frame, active);
        Assert.Equal(WindowShadow.None, active[1]);
    }

    [Fact]
    public void A_window_that_does_not_close_gets_its_shadow_back()
    {
        // 弹出了「是否保存」之类的对话框、或者迟迟不关：宿主收起总览并切到它，它照常带着阴影
        var (c, _, t) = Opened();
        c.CloseRequested(2);
        c.CloseCancelled(2);
        var frame = c.Sample(t + 10_000);
        Assert.Null(frame.ClosingWindows);
        var active = new double[c.Scene.Count];
        OverviewController.ActiveShadowWeights(c.Scene, frame, active);
        Assert.Equal(0, active[1]);
    }

    [Fact]
    public void A_window_being_closed_stays_shadowless_while_its_removal_waits()
    {
        // 拖着别的窗口时关掉的窗口要等放下后才移走（宿主重试）：等的这段时间照样不画阴影
        var (c, _, t) = Opened();
        var tile = c.Scene.Tile(0, 0);
        Assert.True(c.BeginDrag(1, tile.CenterX, tile.CenterY, default, t));
        c.CloseRequested(2);
        Assert.True(c.RemoveWindow(2, t + 10_000).Retry);
        var active = new double[c.Scene.Count];
        OverviewController.ActiveShadowWeights(c.Scene, c.Sample(t + 20_000), active);
        Assert.Equal(WindowShadow.None, active[1]);

        // 哪一页都没有的窗口（早已移走）：不再记着
        c.CloseRequested(99);
        Assert.Equal(default, c.RemoveWindow(99, t + 30_000));
        Assert.Equal(new long[] { 2 }, c.Sample(t + 40_000).ClosingWindows);

        // 放下、飞回落定后真正移走：不再记着它
        c.DragTo(tile.CenterX + 400, tile.CenterY, false, t + 50_000);
        c.Sample(t + 60_000);
        Assert.Null(c.EndDrag(null, t + 60_000));
        c.Sample(t + 3_000_000);
        Assert.True(c.RemoveWindow(2, t + 3_000_000).Removed);
        Assert.Null(c.Sample(t + 3_000_100).ClosingWindows);
    }

    [Fact]
    public void Close_requests_are_forgotten_once_the_overview_is_gone()
    {
        var (c, _, t) = Opened();
        c.CloseRequested(2);
        c.Close(null, t);
        c.Sample(t + 3_000_000); // 收起落定、撤层
        var after = c.Sample(t + 3_000_100);
        Assert.False(after.Visible);
        Assert.Null(after.ClosingWindows);
        c.CloseRequested(3); // 总览没开着：不记
        Assert.Null(c.Sample(t + 3_000_200).ClosingWindows);

        // 放大进入别的桌面、落定撤层
        var (d, _, u) = Opened();
        d.CloseRequested(2);
        d.GoToDesktop(1, u);
        d.Sample(u + 3_000_000);
        var gone = d.Sample(u + 3_000_100);
        Assert.False(gone.Visible);
        Assert.Null(gone.ClosingWindows);
    }

    [Fact]
    public void A_window_picked_while_waiting_to_close_flies_back_with_its_shadow()
    {
        // 没关掉（例如窗口里弹了确认）、用户点它的卡片去回答：收起时它照常带着阴影飞回去，撤层那一刻与真实窗口一致。
        // 别的还在等着关的窗口由宿主看情况取消（还开着的取消，已经隐藏的接着不画）
        var (c, _, t) = Opened();
        c.CloseRequested(2);
        c.CloseRequested(3);
        c.Close(2, t);
        var frame = c.Sample(t + 100_000);
        Assert.Equal(new long[] { 3 }, frame.ClosingWindows);
        Assert.Equal(new long[] { 3 }, c.PendingCloses);
        var active = new double[c.Scene.Count];
        OverviewController.ActiveShadowWeights(c.Scene, frame, active);
        Assert.True(active[1] >= 0);
        Assert.Equal(WindowShadow.None, active[2]);
    }

    [Fact]
    public void Other_pages_draw_no_shadow_for_a_window_waiting_to_close()
    {
        // 点了关马上翻页：移走要等翻页停下，离开的那一页滑走时照样不画它的阴影
        var page = OtherPage(); // 只有窗口 7（那一页最上层，标成前台）
        var rects = new RectD[1];
        var op = new double[1];
        var active = new double[1];
        var frame = new OverviewFrame(1, 0, 0, Core.Motion.TransitionPhase.Resting, true, null, ClosingWindows: [7]);
        OverviewController.PageRects(page, frame, rects, op, active);
        Assert.Equal(WindowShadow.None, active[0]);
        Assert.Equal(1, op[0]); // 只是不画阴影
        OverviewController.PageRects(page, frame with { ClosingWindows = null }, rects, op, active);
        Assert.Equal(1, active[0]);
    }

    [Fact]
    public void A_window_flying_to_another_desktop_or_back_keeps_its_shadow()
    {
        var (c, _, t) = Opened();
        var tile = c.Scene.Tile(1, 0);
        c.BeginDrag(2, tile.CenterX, tile.CenterY, new RectD(0, 0, 200, 150), t);
        c.DragTo(Bar.Thumbs[1].CenterX, Bar.Thumbs[1].CenterY, true, t + 10_000);
        c.Sample(t + 500_000);
        c.EndDrag(Bar.InThumb(1, c.Scene.Windows[1].Source), t + 500_000);
        var frame = c.Sample(t + 600_000);
        Assert.True(frame.Dragging);
        Assert.Null(frame.ClosedWindows); // 窗口还在，只是换了桌面：飞过去时照常有阴影
        var active = new double[c.Scene.Count];
        OverviewController.ActiveShadowWeights(c.Scene, frame, active);
        Assert.All(active, a => Assert.True(a >= 0));

        var (d, _, u) = Opened();
        var home = d.Scene.Tile(0, 0);
        d.BeginDrag(1, home.CenterX, home.CenterY, default, u);
        d.DragTo(home.CenterX + 400, home.CenterY, false, u + 10_000);
        d.Sample(u + 20_000);
        d.EndDrag(null, u + 20_000);
        var back = d.Sample(u + 100_000); // 飞回原位
        Assert.True(back.Dragging);
        Assert.Null(back.ClosedWindows);
        OverviewController.ActiveShadowWeights(d.Scene, back, active);
        Assert.All(active, a => Assert.True(a >= 0));
    }

    [Fact]
    public void Closing_several_windows_in_a_row_removes_each_at_once_and_fades_them_out_together()
    {
        // 连着关几个窗口：以前要等上一个淡出落定才移走下一个，后关的窗口在这期间留着一个空缩略图和标题
        var (c, _, t) = Opened();
        var from0 = c.Scene.Tile(0, 0);
        Assert.True(c.RemoveWindow(1, t).Removed);

        // 第二个窗口在补位途中关掉：移走前后同一时刻画在同一个地方（从补位途中的位置开始淡出），先关的、剩下的都不跳
        var from1 = Rect(c, t + 30_000, 1, out double before1);
        var first = Rect(c, t + 30_000, 0, out double firstBefore);
        var third = Rect(c, t + 30_000, 2, out _);
        Assert.True(c.RemoveWindow(2, t + 30_000).Removed);
        AssertNear(from1, Rect(c, t + 30_000, 1, out double after1));
        Assert.Equal(before1, after1, 6);
        AssertNear(first, Rect(c, t + 30_000, 0, out double firstAfter));
        Assert.Equal(firstBefore, firstAfter, 6);
        AssertNear(third, Rect(c, t + 30_000, 2, out _));

        var from2 = Rect(c, t + 50_000, 2, out _);
        Assert.True(c.RemoveWindow(3, t + 50_000).Removed);
        Assert.Equal(0, c.Scene.PresentCount);
        Assert.False(c.IsDragging);

        // 三个同时在各自关掉时的位置原地缩小、淡出，都不画阴影（#20）
        var starts = new[] { from0, from1, from2 };
        var active = new double[c.Scene.Count];
        OverviewController.ActiveShadowWeights(c.Scene, c.Sample(t + 100_000), active);
        for (int i = 0; i < 3; i++)
        {
            var r = Rect(c, t + 100_000, i, out double op);
            Assert.Equal(starts[i].CenterX, r.CenterX, 6);
            Assert.Equal(starts[i].CenterY, r.CenterY, 6);
            Assert.True(r.Width < starts[i].Width);
            Assert.True(op > 0);
            Assert.Equal(WindowShadow.None, active[i]);
        }

        OverviewController.ActiveShadowWeights(c.Scene, c.Sample(t + 3_000_000), active);
        for (int i = 0; i < 3; i++)
        {
            Rect(c, t + 3_000_000, i, out double op);
            Assert.Equal(0, op, 3);
        }
        Assert.All(active, a => Assert.True(a >= 0));
    }

    [Fact]
    public void A_window_closed_while_another_is_dragged_is_removed_after_the_drop()
    {
        var (c, _, t) = Opened();
        var tile = c.Scene.Tile(0, 0);
        Assert.True(c.BeginDrag(1, tile.CenterX, tile.CenterY, default, t));
        Assert.True(c.RemoveWindow(2, t + 10_000).Retry); // 拖着别的窗口：宿主等放下后再移走它
        Assert.True(c.Scene.IsPresent(1));

        c.DragTo(tile.CenterX + 400, tile.CenterY, false, t + 20_000);
        c.Sample(t + 30_000);
        Assert.Null(c.EndDrag(null, t + 30_000));
        Assert.True(c.RemoveWindow(2, t + 40_000).Retry); // 飞回途中也等

        c.Sample(t + 3_000_000); // 飞回落定
        Assert.False(c.IsDragging);
        Assert.True(c.RemoveWindow(2, t + 3_000_000).Removed);
        Assert.True(c.Scene.IsRemoved(1));
        Assert.True(c.Scene.IsPresent(0));
    }

    [Fact]
    public void Dragging_and_flipping_pages_do_not_wait_for_a_closed_window_to_fade_out()
    {
        // 关掉一个窗口后马上拖别的窗口、翻页：不用等它淡出、其余窗口补位落定
        var (c, host, t) = Opened();
        c.SetPages([ThreeWindows(), OtherPage()], 0);
        Assert.True(c.RemoveWindow(1, t).Removed);
        var tile = Rect(c, t + 100_000, 1, out _); // 补位途中
        Assert.True(c.BeginDrag(2, tile.CenterX, tile.CenterY, default, t + 100_000));
        AssertNear(tile, Rect(c, t + 100_000, 1, out _)); // 从此刻画面上的位置拖起，不跳
        Assert.Null(c.EndDrag(null, t + 100_000));
        c.Sample(t + 3_000_000); // 飞回落定

        Assert.True(c.RemoveWindow(2, t + 3_000_000).Removed);
        Assert.True(c.StepPage(1, t + 3_100_000)); // 窗口 2 还在淡出、窗口 3 还在补位
        Assert.Equal(1, c.Page);
        Assert.Equal("PageChanged:1", host.Calls[^1]);
        var frame = c.Sample(t + 3_100_000);
        Assert.Equal(1, frame.Relayout); // 补位、淡出都只属于离开的那一页
        Assert.Null(frame.ClosedWindows);
    }

    [Fact]
    public void Closing_a_window_mid_relayout_keeps_the_rest_moving_at_the_same_speed()
    {
        // 补位途中再关一个：剩下的窗口接着原来的速度走（以前补位从 0 重新起步，会先顿一下），也不越过新位置。
        // 先关 1 再关 3：窗口 2 两次补位的方向大致相同（方向相反的情形见下一条）
        var (c, _, t) = Opened();
        Assert.True(c.RemoveWindow(1, t).Removed);
        long t2 = t + 100_000;
        var prev = Rect(c, t2 - 100, 1, out _);
        var at = Rect(c, t2, 1, out _);
        Assert.True(c.RemoveWindow(3, t2).Removed);
        var start = Rect(c, t2, 1, out _);
        AssertNear(at, start);
        var end = c.Scene.Tile(1, 0);

        // 沿新位移方向、100 微秒里走的比例：换之前、换之后接得上
        double before = Along(prev, at, start, end), after = Along(start, Rect(c, t2 + 100, 1, out _), start, end);
        Assert.True(before > 0);
        Assert.InRange(after / before, 0.9, 1.1);

        for (long u = t2 + 6_000; u < t2 + 2_000_000; u += 6_000)
            Assert.True(Along(start, Rect(c, u, 1, out _), start, end) <= 1 + 1e-9); // 临界阻尼、初速度有上限：不越过终点
        AssertNear(end, Rect(c, t2 + 3_000_000, 1, out _));
    }

    [Fact]
    public void Closing_a_window_mid_relayout_that_turns_the_rest_around_starts_them_from_rest()
    {
        // 先关 1 再关 2：窗口 3 补位走到一半要掉头。原来的速度投影到新方向上是负的，初速度取 0：
        // 从静止起步，不先顺着原方向冲出去再折回；之后一路走向新位置，不倒退、不越过
        var (c, _, t) = Opened();
        Assert.True(c.RemoveWindow(1, t).Removed);
        long t2 = t + 100_000;
        var prev = Rect(c, t2 - 100, 2, out _);
        var at = Rect(c, t2, 2, out _);
        Assert.True(c.RemoveWindow(2, t2).Removed);
        var start = Rect(c, t2, 2, out _);
        AssertNear(at, start);
        var end = c.Scene.Tile(2, 0);

        double before = Along(prev, at, start, end), after = Along(start, Rect(c, t2 + 100, 2, out _), start, end);
        Assert.True(before < 0);                    // 换之前正背着新位置走
        Assert.InRange(after, 0.0, -before / 100); // 换之后从静止起步

        double last = 0;
        for (long u = t2 + 6_000; u < t2 + 2_000_000; u += 6_000)
        {
            double p = Along(start, Rect(c, u, 2, out _), start, end);
            Assert.InRange(p, last - 1e-9, 1 + 1e-9); // 一路向前、不越过终点
            last = p;
        }
        AssertNear(end, Rect(c, t2 + 3_000_000, 2, out _));
    }

    [Fact]
    public void A_window_closed_on_another_page_is_removed_from_that_page_only()
    {
        var (c, _, t) = Opened();
        c.SetPages([ThreeWindows(), OtherPage()], 0);
        var removal = c.RemoveWindow(7, t);
        Assert.False(removal.Retry);
        Assert.Null(removal.Current); // 当前页里没有它
        var page = Assert.Single(removal.Pages!);
        Assert.Equal(1, page.Page);
        Assert.Same(c.Pages[1], page.Scene);
        Assert.True(c.Pages[1].IsRemoved(0));
        Assert.Equal(0, c.Page);
        var frame = c.Sample(t + 10_000);
        Assert.Equal(1, frame.Relayout); // 当前页不补位，也没有淡出
        Assert.Null(frame.ClosedWindows);
        Assert.Equal(default, c.RemoveWindow(7, t + 20_000)); // 已经移走
        Assert.Equal(default, c.RemoveWindow(99, t + 20_000)); // 哪一页都没有
    }

    [Fact]
    public void A_closed_window_shown_on_every_desktop_is_removed_from_every_page()
    {
        // 固定到所有桌面的窗口每页都有：只从当前页移走的话，翻过去它还空着留在那一页
        var (c, _, t) = Opened();
        var pinned = ThreeWindows().Windows[0] with { IsForeground = false };
        c.SetPages(
        [
            ThreeWindows(),
            OverviewScene.Build([pinned, new OverviewWindow(7, "d", new RectD(100, 100, 800, 600), false, true, 0, "p")], [new OverviewArea(Area, 1.5, Bar)]),
        ], 0);
        var removal = c.RemoveWindow(1, t);
        Assert.Collection(removal.Pages!, p => Assert.Equal(0, p.Page), p => Assert.Equal(1, p.Page));
        Assert.Same(c.Scene, removal.Current);
        Assert.True(c.Scene.IsRemoved(0));
        Assert.True(c.Pages[1].IsRemoved(0));
        Assert.Null(c.Pages[1].RelayoutFrom(1)); // 那一页不在屏幕上：直接排到新位置
        Assert.NotNull(c.Sample(t + 100_000).ClosedFadeOf(1)); // 当前页照常原位淡出

        Assert.True(c.StepPage(1, t + 100_000));
        var frame = c.Sample(t + 100_000);
        Assert.Null(frame.ClosedWindows); // 淡出、补位只属于离开的那一页
        Assert.Equal(1, frame.Relayout);
    }

    [Fact]
    public void A_window_closed_while_paging_is_removed_once_the_pages_settle()
    {
        // 跟手横滑、翻页动画途中另一页还在屏幕上（宿主的当前页也可能还没跟上）：宿主等停稳了再移走
        var (c, _, t) = Opened();
        c.SetPages([ThreeWindows(), OtherPage()], 0);
        c.DesktopSwipe.Begin(Swipe4(GesturePhase.Began, 0, 0, t));
        c.DesktopSwipe.Update(Swipe4(GesturePhase.Changed, -8, 0, t + 10_000));
        Assert.True(c.RemoveWindow(2, t + 20_000).Retry); // 手指还在板上
        c.DesktopSwipe.End(Swipe4(GesturePhase.Ended, -8, 0, t + 30_000));
        Assert.True(c.RemoveWindow(2, t + 40_000).Retry); // 弹回途中
        Assert.True(c.Scene.IsPresent(1));

        c.Sample(t + 3_000_000);
        Assert.Equal(0, c.Page);
        Assert.True(c.RemoveWindow(2, t + 3_000_000).Removed);

        Assert.True(c.StepPage(1, t + 3_000_000));
        Assert.True(c.RemoveWindow(3, t + 3_050_000).Retry); // 翻页动画途中：第 1 个桌面那一页还在屏幕上
        c.Sample(t + 6_000_000);
        var removal = c.RemoveWindow(3, t + 6_000_000);
        Assert.True(removal.Removed);
        Assert.Null(removal.Current);
        Assert.True(c.Pages[0].IsRemoved(2));
    }

    [Fact]
    public void Settled_fades_are_dropped_after_the_frame_that_draws_them()
    {
        var (c, _, t) = Opened();
        Assert.True(c.RemoveWindow(1, t).Removed);
        Assert.NotNull(c.Sample(t + 3_000_000).ClosedFadeOf(1)); // 落定后的第一帧还按淡出画（完全透明）
        Assert.Null(c.Sample(t + 3_010_000).ClosedWindows); // 之后不再留着
    }

    private static void AssertNear(RectD expected, RectD actual)
    {
        Assert.Equal(expected.Left, actual.Left, 6);
        Assert.Equal(expected.Top, actual.Top, 6);
        Assert.Equal(expected.Width, actual.Width, 6);
        Assert.Equal(expected.Height, actual.Height, 6);
    }

    /// <summary>第 2 个桌面那一页：只有窗口 7。</summary>
    private static OverviewScene OtherPage() =>
        OverviewScene.Build([new OverviewWindow(7, "d", new RectD(100, 100, 800, 600), false, true, 0, "p")], [new OverviewArea(Area, 1.5, Bar)]);

    private static GestureEvent Swipe4(GesturePhase phase, double dxMm, double vx, long t)
        => new(GestureKind.Swipe, phase, 4, GestureAxis.Horizontal, GestureDirection.Left, dxMm, 0, vx, 0, t, t);

    /// <summary>a → b 的位移投影到 from → to 这一段上（1 = 走完这一段；左、上、宽、高四个分量）。</summary>
    private static double Along(RectD a, RectD b, RectD from, RectD to)
    {
        double dl = to.Left - from.Left, dt = to.Top - from.Top, dw = to.Width - from.Width, dh = to.Height - from.Height;
        return ((b.Left - a.Left) * dl + (b.Top - a.Top) * dt + (b.Width - a.Width) * dw + (b.Height - a.Height) * dh) / (dl * dl + dt * dt + dw * dw + dh * dh);
    }

    // ---------- 应用窗口视图 ----------

    [Fact]
    public void Focusing_an_app_tiles_only_its_windows_and_fades_the_rest_in_place()
    {
        var full = ThreeWindows(); // 窗口 1（前台）、2、3
        var mixed = OverviewScene.Build(full.Windows.Select((w, i) => w with { ProcessName = i == 0 ? "a" : "b" }).ToList(), [new OverviewArea(Area, 1.5, Bar)]);
        var app = mixed.Focus(w => w.ProcessName == "b", [new OverviewArea(Area, 1.5)]);
        Assert.Equal(3, app.Count);
        Assert.True(app.IsExcluded(0));
        Assert.True(app.IsPresent(1) && app.IsPresent(2));
        Assert.Equal(2, app.PresentCount);
        Assert.True(app.Windows[1].IsForeground); // 前台标记交给这个程序最上层的窗口
        Assert.False(app.Windows[0].IsForeground);
        var only = OverviewScene.Build([mixed.Windows[1], mixed.Windows[2]], [new OverviewArea(Area, 1.5)]);
        Assert.Equal(only.Slots[0].Tile, app.Slots[1].Tile); // 没有桌面条，按两个窗口排版

        var source = app.Windows[0].Source;
        Assert.NotEqual(0, app.HitTest(source.CenterX, source.CenterY, 1, 0, 1));
        for (int i = 0; i < 6; i++) Assert.NotEqual(0, app.Cycle(i % 3, false));

        var rects = new RectD[3];
        var op = new double[3];
        OverviewController.WindowRects(app, new OverviewFrame(0.25, 0, 0, Core.Motion.TransitionPhase.Tracking, true, null), rects, op);
        Assert.Equal(source, rects[0]); // 不动
        Assert.Equal(0.75, op[0], 6); // 随进度淡出
        Assert.Equal(1, op[1]);
        OverviewController.WindowRects(app, new OverviewFrame(1, 0, 0, Core.Motion.TransitionPhase.Resting, true, null), rects, op);
        Assert.Equal(0, op[0], 6);
        Assert.Equal(app.Slots[1].Tile, rects[1]);
    }

    [Fact]
    public void App_view_puts_minimized_windows_on_a_shelf_at_the_bottom()
    {
        var full = ThreeWindows();
        var windows = full.Windows.Select((w, i) => w with { IsMinimized = i == 2 }).ToList(); // 窗口 3 最小化
        var scene = OverviewScene.Build(windows, [new OverviewArea(Area, 1.5)]);
        var areas = new[] { new OverviewArea(Area, 1.5) };
        var app = scene.Focus(_ => true, areas, minimizedShelf: true);
        double shelfTop = Area.Bottom - Area.Height * OverviewScene.ShelfFraction - 20 * 1.5;
        Assert.True(app.Slots[2].Tile.Top >= shelfTop); // 最小化的在底部那一排
        foreach (int i in new[] { 0, 1 }) Assert.True(app.Slots[i].Label.Bottom <= Area.Bottom - Area.Height * OverviewScene.ShelfFraction);
        Assert.True(app.Slots[2].Tile.Height < app.Slots[0].Tile.Height); // 缩得更小

        // 补位后还是这个规则
        var after = app.Without(0);
        Assert.True(after.Slots[2].Tile.Top >= shelfTop);

        // 全是最小化（或全没有）时不分排
        var all = OverviewScene.Build(full.Windows.Select(w => w with { IsMinimized = true }).ToList(), areas).Focus(_ => true, areas, minimizedShelf: true);
        var plain = OverviewScene.Build(full.Windows.Select(w => w with { IsMinimized = true }).ToList(), areas);
        Assert.Equal(plain.Slots[0].Tile, all.Slots[0].Tile);
    }

    [Fact]
    public void App_view_follows_the_foreground_app_or_else_the_topmost_window()
    {
        // #22：前台不是总览里的窗口（点了桌面、任务栏）时按最上层没最小化的窗口；都最小化了（例如刚用中键显示过桌面）按最上层的窗口。
        // 以前都最小化了就不筛选，应用窗口视图里是所有程序的窗口
        var areas = new[] { new OverviewArea(Area, 1.5) };
        OverviewScene Scene(params (bool Minimized, bool Foreground)[] ws) => OverviewScene.Build(
            ws.Select((w, i) => new OverviewWindow(i + 1, "w", new RectD(100 + 50 * i, 100, 800, 600), w.Minimized, w.Foreground, 0, $"p{i + 1}")).ToList(),
            areas);

        Assert.Equal(2, Scene((false, false), (false, true), (false, false)).CurrentAppWindow()?.Id); // 前台
        Assert.Equal(2, Scene((true, false), (false, false), (false, false)).CurrentAppWindow()?.Id); // 最上层没最小化的
        Assert.Equal(1, Scene((true, false), (true, false)).CurrentAppWindow()?.Id); // 都最小化了：最上层的
        Assert.Equal(3, Scene((false, false), (true, false), (false, false)).Without(0).CurrentAppWindow()?.Id); // 关掉的不算
        Assert.Null(OverviewScene.Empty.CurrentAppWindow());

        // 显示桌面后都最小化了：按显示桌面前最上层的窗口（系统里最小化窗口的层次已按最小化的先后打乱）
        var shown = Scene((true, false), (true, false), (true, false));
        Assert.Equal(3, shown.CurrentAppWindow([3, 1])?.Id);
        Assert.Equal(1, shown.CurrentAppWindow([9])?.Id); // 记着的窗口已经不在了：按最上层的
        Assert.Equal(2, Scene((true, false), (false, false)).CurrentAppWindow([1])?.Id); // 用户又打开了别的窗口：不看记着的

        // 应用窗口视图里其他程序的窗口不算：选中的窗口都最小化时，前台标记还留在它们身上
        var focused = Scene((false, true), (true, false)).Focus(w => w.Id == 2, areas);
        Assert.True(focused.Windows[0].IsForeground);
        Assert.Equal(2, focused.CurrentAppWindow()?.Id);
    }

    [Fact]
    public void Switching_an_open_overview_to_app_view_relayouts_from_the_current_tiles()
    {
        var full = ThreeWindows();
        var mixed = OverviewScene.Build(full.Windows.Select((w, i) => w with { ProcessName = i == 0 ? "a" : "b" }).ToList(), [new OverviewArea(Area, 1.5, Bar)]);
        var (c, _, t) = Opened(mixed);
        Assert.Equal(1, mixed.LabelHitTest(mixed.Slots[1].Label.CenterX, mixed.Slots[1].Label.CenterY, 1));
        Assert.Equal(-1, mixed.LabelHitTest(mixed.Slots[1].Tile.CenterX, mixed.Slots[1].Tile.CenterY, 1));

        var app = mixed.Focus(w => w.ProcessName == "b", [new OverviewArea(Area, 1.5)], animate: true);
        Assert.True(c.FocusApp(app, t));
        Assert.Equal(OverviewMode.App, c.Mode);
        Assert.Equal(0, c.Desktops.Count); // 桌面条撤掉
        Assert.False(c.FocusApp(app, t)); // 已经是应用窗口视图

        var start = Rect(c, t, 1, out double op1);
        Assert.Equal(mixed.Tile(1, 0), start); // 从原来的平铺位开始
        Assert.Equal(1, op1, 6);
        var other = Rect(c, t, 0, out double op0);
        Assert.Equal(mixed.Tile(0, 0).Left, other.Left, 6); // 其他程序的窗口在原平铺位淡出
        Assert.Equal(mixed.Tile(0, 0).Width, other.Width, 6);
        Assert.Equal(1, op0, 6);

        var end = Rect(c, t + 3_000_000, 1, out _);
        Assert.Equal(app.Slots[1].Tile, end);
        Rect(c, t + 3_000_000, 0, out double gone);
        Assert.Equal(0, gone, 6);
    }

    [Fact]
    public void Returning_from_app_view_relayouts_back_and_fades_other_apps_in()
    {
        var full = ThreeWindows();
        var mixed = OverviewScene.Build(full.Windows.Select((w, i) => w with { ProcessName = i == 0 ? "a" : "b" }).ToList(), [new OverviewArea(Area, 1.5, Bar)]);
        var (c, _, t) = Opened(mixed);
        var app = mixed.Focus(w => w.ProcessName == "b", [new OverviewArea(Area, 1.5)], animate: true);
        Assert.True(c.FocusApp(app, t));
        long t2 = t + 3_000_000;
        c.Sample(t2);

        var back = mixed.ReturnFrom(app);
        Assert.True(back.IsEntering(0));
        Assert.False(back.IsEntering(1));
        Assert.True(c.UnfocusApp(back, t2));
        Assert.Equal(OverviewMode.All, c.Mode);
        Assert.False(c.UnfocusApp(back, t2));

        var start = Rect(c, t2, 1, out _);
        Assert.Equal(app.Slots[1].Tile.Left, start.Left, 6); // 从应用窗口视图里的位置开始
        Rect(c, t2, 0, out double fading);
        Assert.Equal(0, fading, 6); // 其他程序的窗口从透明开始淡入
        Assert.Equal(mixed.Slots[1].Tile, Rect(c, t2 + 3_000_000, 1, out _));
        Rect(c, t2 + 3_000_000, 0, out double shown);
        Assert.Equal(1, shown, 6);
    }

    [Fact]
    public void Closing_another_apps_window_in_app_view_only_marks_it_removed()
    {
        // 应用窗口视图里关掉了其他程序的窗口（本来就看不见）：其余窗口不动、不淡出；回到总览时它不再淡入一个空缩略图
        var full = ThreeWindows();
        var mixed = OverviewScene.Build(full.Windows.Select((w, i) => w with { ProcessName = i == 0 ? "a" : "b" }).ToList(), [new OverviewArea(Area, 1.5, Bar)]);
        var (c, _, t) = Opened(mixed);
        var app = mixed.Focus(w => w.ProcessName == "b", [new OverviewArea(Area, 1.5)], animate: true);
        Assert.True(c.FocusApp(app, t));
        long t2 = t + 3_000_000;
        c.Sample(t2);

        var removal = c.RemoveWindow(1, t2);
        Assert.Equal(-1, Assert.Single(removal.Pages!).Page);
        Assert.Same(c.Scene, removal.Current);
        Assert.True(c.Scene.IsRemoved(0));
        Assert.True(c.Scene.IsExcluded(0));
        Assert.Equal(app.Slots[1].Tile, c.Scene.Slots[1].Tile); // 其余窗口不重排
        var frame = c.Sample(t2 + 10_000);
        Assert.Equal(1, frame.Relayout);
        Assert.Null(frame.ClosedWindows);

        var back = mixed.ReturnFrom(c.Scene);
        Assert.True(back.IsRemoved(0));
        Assert.False(back.IsEntering(0));
        Assert.True(c.UnfocusApp(back, t2 + 10_000));
        Rect(c, t2 + 100_000, 0, out double op);
        Assert.Equal(0, op);
    }

    [Fact]
    public void Switching_views_mid_relayout_starts_from_where_the_windows_are_on_screen()
    {
        // 关掉窗口后其余窗口还在补位时换成应用窗口视图、再换回来：都从此刻画面上的位置重排过去，不跳
        var full = ThreeWindows();
        var mixed = OverviewScene.Build(full.Windows.Select((w, i) => w with { ProcessName = i == 2 ? "a" : "b" }).ToList(), [new OverviewArea(Area, 1.5, Bar)]);
        var (c, _, t) = Opened(mixed);
        Assert.True(c.RemoveWindow(1, t).Removed);

        long t2 = t + 100_000;
        var kept = Rect(c, t2, 1, out _);
        var other = Rect(c, t2, 2, out double shown);
        var all = c.Scene;
        var app = all.Focus(w => w.ProcessName == "b", [new OverviewArea(Area, 1.5)], animate: true, relayoutAt: c.RelayoutAt(t2));
        Assert.True(c.FocusApp(app, t2));
        AssertNear(kept, Rect(c, t2, 1, out _));
        AssertNear(other, Rect(c, t2, 2, out double fading)); // 其他程序的窗口从这里开始淡出
        Assert.Equal(shown, fading, 6);

        long t3 = t2 + 50_000;
        var mid = Rect(c, t3, 1, out _);
        Assert.True(c.UnfocusApp(all.ReturnFrom(c.Scene, c.RelayoutAt(t3)), t3));
        AssertNear(mid, Rect(c, t3, 1, out _));
        Assert.Equal(all.Slots[1].Tile, Rect(c, t3 + 3_000_000, 1, out _));
    }

    // ---------- 补位途中的点击 ----------

    [Fact]
    public void Cards_stay_clickable_mid_relayout_while_hover_and_close_button_wait_for_it_to_settle()
    {
        // 中键 / 右键关窗在补位途中也能用（以前要等补位落定，连着关几个时第二下没反应）；悬停框、关闭按钮仍等落定
        var (c, _, t) = Opened();
        var settled = c.Sample(t);
        Assert.True(settled.CardsClickable(-1, OverviewMode.All));
        Assert.True(settled.LabelsShown(-1, OverviewMode.All));
        Assert.True(c.RemoveWindow(1, t).Removed);
        var mid = c.Sample(t + 50_000);
        Assert.True(mid.Relayout < 0.9);
        Assert.True(mid.CardsClickable(-1, OverviewMode.All));
        Assert.True(mid.CardsClickable(-1, OverviewMode.App));
        Assert.False(mid.LabelsShown(-1, OverviewMode.All));
        Assert.True(c.Sample(t + 3_000_000).LabelsShown(-1, OverviewMode.All));

        // 其余条件照旧：显示桌面、标题还没显出来、桌面条展开、放大进入别的桌面、翻页途中、拖动中都不能点，悬停框、关闭按钮也不画
        static void Expect(OverviewFrame frame, int page, OverviewMode mode, bool clickable, bool shown)
        {
            Assert.Equal(clickable, frame.CardsClickable(page, mode));
            Assert.Equal(shown, frame.LabelsShown(page, mode));
        }
        Expect(settled, -1, OverviewMode.Desktop, false, false);
        Expect(settled with { LabelOpacity = 0.4 }, -1, OverviewMode.All, false, false);
        Expect(settled with { BarExpansion = 0.5 }, -1, OverviewMode.All, false, false);
        Expect(settled with { ZoomDesktop = 1 }, -1, OverviewMode.All, false, false);
        Expect(settled with { PagePosition = 0.5 }, 0, OverviewMode.All, false, false);
        Expect(settled with { PagePosition = 1 }, 1, OverviewMode.All, true, true);
        Expect(settled with { DragIndex = 0 }, -1, OverviewMode.All, false, false);
        Expect(settled with { Relayout = 0.99 }, -1, OverviewMode.All, true, false); // 补位快落定了：能点，悬停框还不画
        Expect(settled with { Relayout = 0.99 }, -1, OverviewMode.App, true, false);
    }

    [Fact]
    public void Clicks_mid_relayout_hit_the_cards_and_titles_where_they_are_drawn()
    {
        // 关掉一个窗口后其余窗口还在补位时点击、中键关窗、按下拖动：按卡片（和它下面的标题行）此刻画在哪里命中。
        // 以前按新位置算，点到的可能是别的窗口或空处（左键点空处会收起总览）
        var (c, _, t) = Opened();
        Assert.True(c.RemoveWindow(1, t).Removed);
        var scene = c.Scene;
        var rects = new RectD[scene.Count];
        var op = new double[scene.Count];
        int frames = 0, missed = 0;
        for (long u = t + 6_000; u < t + 2_000_000; u += 6_000)
        {
            var frame = c.Sample(u);
            if (frame.Relayout >= 1) break;
            frames++;
            OverviewController.WindowRects(scene, frame, rects, op);
            AssertHitsMatchDrawing(scene, frame, rects, op);
            foreach (int i in new[] { 1, 2 })
            {
                var r = rects[i];
                Assert.Equal(i, scene.LabelHitTest(r.CenterX, r.Bottom + 10, frame.Relayout)); // 标题行贴着卡片下边画
                if (scene.HitTest(r.CenterX, r.CenterY, frame.Progress, frame.BarExpansion, 1) != i) missed++; // 按新位置算就点不中它
            }
        }
        Assert.InRange(frames, 20, 300);
        Assert.True(missed > 0);
    }

    [Fact]
    public void Clicks_while_returning_from_app_view_hit_the_entering_windows_as_drawn()
    {
        // 从应用窗口视图回到总览：其他程序的窗口在平铺位上从略小放大着淡入，命中范围跟着画出来的大小；
        // 淡入到一半以前点不中（看都看不清），它的标题行也一样
        var full = ThreeWindows();
        var mixed = OverviewScene.Build(full.Windows.Select((w, i) => w with { ProcessName = i == 0 ? "a" : "b" }).ToList(), [new OverviewArea(Area, 1.5, Bar)]);
        var (c, _, t) = Opened(mixed);
        var app = mixed.Focus(w => w.ProcessName == "b", [new OverviewArea(Area, 1.5)], animate: true);
        Assert.True(c.FocusApp(app, t));
        long t2 = t + 3_000_000;
        c.Sample(t2);
        var back = mixed.ReturnFrom(app);
        Assert.True(back.IsEntering(0));
        Assert.True(c.UnfocusApp(back, t2));

        var scene = c.Scene;
        var rects = new RectD[scene.Count];
        var op = new double[scene.Count];
        var tile = scene.Tile(0, 0);
        int smaller = 0, faint = 0;
        for (long u = t2 + 6_000; u < t2 + 2_000_000; u += 6_000)
        {
            var frame = c.Sample(u);
            if (frame.Relayout >= 1) break;
            OverviewController.WindowRects(scene, frame, rects, op);
            AssertHitsMatchDrawing(scene, frame, rects, op);
            if (op[0] > 0 && op[0] < 0.5)
            {
                faint++;
                Assert.NotEqual(0, scene.HitTest(rects[0].CenterX, rects[0].CenterY, frame.Progress, frame.BarExpansion, frame.Relayout)); // 画出来了但还看不清
            }
            if (rects[0].Width < tile.Width - 4)
            {
                smaller++;
                Assert.NotEqual(0, scene.HitTest(tile.Left + 1, tile.Top + 1, frame.Progress, frame.BarExpansion, frame.Relayout)); // 平铺位的角上还没画到它
            }
            // 标题行贴着卡片下边画、不透明度跟着卡片：卡片点得中时它的标题行也点得中，点不中时也一样点不中
            for (int i = 0; i < scene.Count; i++)
            {
                int label = scene.LabelHitTest(rects[i].CenterX, rects[i].Bottom + 10, frame.Relayout);
                if (op[i] >= 0.5) Assert.Equal(i, label);
                else Assert.NotEqual(i, label);
            }
        }
        Assert.True(smaller > 0);
        Assert.True(faint > 0);
        Assert.Equal(0, scene.HitTest(tile.Left + 1, tile.Top + 1, 1, 0, 1)); // 落定后就是平铺位
    }

    [Fact]
    public void Middle_and_right_clicks_mid_relayout_skip_a_window_that_only_just_slid_under_the_pointer()
    {
        // 中键 / 右键关窗：补位途中卡片在动，只关瞄准时（AimUs 之前）就在指针下、现在还在指针下的窗口；
        // 指针下刚换成滑过来的另一个（或者刚滑过来、之前那里是空处）时这一下不关——宁可不关也不关错。落定后就是指针下的窗口
        var (c, _, t) = Opened();
        Assert.True(c.RemoveWindow(2, t).Removed);
        var scene = c.Scene;
        var now = new RectD[scene.Count];
        var aimed = new RectD[scene.Count];
        var opNow = new double[scene.Count];
        var opAimed = new double[scene.Count];
        int frames = 0, closable = 0, refused = 0;
        for (long u = t + 6_000; u < t + 2_000_000; u += 6_000)
        {
            var frame = c.Sample(u);
            if (frame.Relayout >= 1) break;
            frames++;
            OverviewController.WindowRects(scene, frame, now, opNow);
            // 瞄准时画面上的样子（补位在那之后才起步的：起步那一刻的位置）
            OverviewController.WindowRects(scene, frame with { Relayout = c.RelayoutAt(u - OverviewController.AimUs) }, aimed, opAimed);
            for (double x = 32; x < Area.Right; x += 64)
                for (double y = 32; y < Area.Bottom; y += 64)
                {
                    int under = DrawnAt(scene, now, opNow, x, y);
                    long? expected = under >= 0 && DrawnAt(scene, aimed, opAimed, x, y) == under ? scene.Windows[under].Id : null;
                    Assert.Equal(expected, c.WindowToCloseAt(x, y, u));
                    if (expected is not null) closable++;
                    else if (under >= 0) refused++;
                }
        }
        Assert.InRange(frames, 20, 300);
        Assert.True(closable > 0); // 补位途中照样能接着关
        Assert.True(refused > 0); // 也确实有指针下刚换了窗口的时候

        long settled = t + 3_000_000;
        c.Sample(settled);
        foreach (int i in new[] { 0, 2 })
            Assert.Equal(scene.Windows[i].Id, c.WindowToCloseAt(scene.Slots[i].Tile.CenterX, scene.Slots[i].Tile.CenterY, settled));
        Assert.Null(c.WindowToCloseAt(Area.Left + 2, Area.Bottom - 2, settled)); // 空处
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Closing_windows_in_quick_succession_judges_the_aim_by_what_was_drawn_then(bool third)
    {
        // 接连关窗、上一段补位还在走时又重新起步（t 关 1，60ms 后关 3）：回看瞄准时的画面要按上一段在那时的位置。
        // 只按这一段回看（新一段起步之前取它的起点）时，中间那段移动看不到，会关掉之后才滑到指针下的窗口。
        // third：120ms 后再关 2——瞄准之后在动着重新起步了两次，推不出来的就不关（不会关错）
        var full = ThreeWindows();
        var (c, _, t) = Opened(OverviewScene.Build(
        [
            .. full.Windows,
            new OverviewWindow(4, "d", new RectD(1500, 800, 900, 600), false, false, 0, "p"),
            new OverviewWindow(5, "e", new RectD(200, 900, 700, 500), false, false, 0, "p"),
        ], [new OverviewArea(Area, 1.5, Bar)]));
        var closes = new Dictionary<long, long> { [t] = 1, [t + 60_000] = 3 };
        if (third) closes[t + 120_000] = 2;
        var before = Drawing(c, t); // 关窗之前：展开落定
        var drawn = new Dictionary<long, (OverviewScene Scene, RectD[] Rects, double[] Op)>();
        int frames = 0, closable = 0, refused = 0, blind = 0;
        for (long u = t; u < t + 2_000_000; u += 6_000)
        {
            if (closes.TryGetValue(u, out long closing)) Assert.True(c.RemoveWindow(closing, u).Removed);
            var now = drawn[u] = Drawing(c, u);
            if (c.RelayoutAt(u) >= 1) break; // 落定后回看过去的时刻按终点（已知，差不到几个像素）
            frames++;
            long aimUs = u - OverviewController.AimUs;
            var aimed = aimUs < t ? before : drawn[aimUs];
            bool unknowable = third && u >= t + 120_000 && aimUs < t + 60_000;
            for (double x = 32; x < Area.Right; x += 64)
                for (double y = 32; y < Area.Bottom; y += 64)
                {
                    long? under = DrawnIdAt(now, x, y);
                    long? expected = under is not null && DrawnIdAt(aimed, x, y) == under ? under : null;
                    long? actual = c.WindowToCloseAt(x, y, u);
                    if (unknowable) Assert.True(actual is null || actual == expected);
                    else Assert.Equal(expected, actual);
                    if (actual is not null) closable++;
                    else if (under is not null) refused++;
                    var scene = c.Scene;
                    int naive = scene.HitTest(x, y, 1, 0, c.RelayoutAt(aimUs));
                    if ((under is not null && naive >= 0 && scene.Windows[naive].Id == under ? under : null) != expected) blind++;
                }
        }
        Assert.InRange(frames, 20, 300);
        Assert.True(closable > 0); // 接连关窗时照样能接着关
        Assert.True(refused > 0);
        Assert.True(blind > 0); // 确实测到了只看这一段会判错的时候
    }

    [Fact]
    public void A_left_click_goes_to_what_was_under_the_pointer_when_pressed()
    {
        // 左键按下那一刻按画面上的位置认卡片，没点中卡片再认标题行；都按窗口 id 记，松开时就点它（按住期间又补位也不变）
        var (c, _, t) = Opened();
        Assert.True(c.RemoveWindow(1, t).Removed);
        long press = t + 60_000;
        var (scene, rects, op) = Drawing(c, press);
        Assert.True(c.RelayoutAt(press) < 0.9);
        int cards = 0;
        for (double x = 32; x < Area.Right; x += 64)
            for (double y = 32; y < Area.Bottom; y += 64)
            {
                var (card, label) = c.ClickTargetAt(x, y, press);
                Assert.Equal(DrawnIdAt((scene, rects, op), x, y), card);
                if (card is not null)
                {
                    cards++;
                    Assert.Null(label);
                }
            }
        Assert.True(cards > 0);
        foreach (int i in new[] { 1, 2 })
        {
            var (card, label) = c.ClickTargetAt(rects[i].CenterX, rects[i].Bottom + 10, press); // 标题行贴着卡片下边画
            Assert.Null(card);
            Assert.Equal(scene.Windows[i].Id, label);
        }
        Assert.Equal((null, null), c.ClickTargetAt(Area.Left + 2, Area.Bottom - 2, press)); // 空处
    }

    [Fact]
    public void Closing_a_window_in_app_view_does_not_flash_the_other_apps_windows()
    {
        // 应用窗口视图里关掉这个程序的一个窗口：其余窗口补位，早已淡出的其他程序的窗口不再在总览的平铺位上闪一下（2.5.0 就有）
        var full = ThreeWindows();
        var mixed = OverviewScene.Build(full.Windows.Select((w, i) => w with { ProcessName = i == 0 ? "a" : "b" }).ToList(), [new OverviewArea(Area, 1.5, Bar)]);
        var (c, _, t) = Opened(mixed);
        var app = mixed.Focus(w => w.ProcessName == "b", [new OverviewArea(Area, 1.5)], animate: true);
        Assert.True(c.FocusApp(app, t));
        long t2 = t + 3_000_000;
        Rect(c, t2, 0, out double gone);
        Assert.Equal(0, gone, 6);

        Assert.True(c.RemoveWindow(2, t2).Removed); // 窗口 2（下标 1）是这个程序的
        Assert.True(c.Scene.IsExcluded(0));
        Assert.Null(c.Scene.RelayoutFrom(0));
        int moving = 0;
        for (long u = t2; u < t2 + 2_000_000; u += 6_000)
        {
            Rect(c, u, 0, out double op);
            Assert.Equal(0, op, 6);
            if (c.RelayoutAt(u) < 1) moving++;
        }
        Assert.True(moving > 10); // 其余窗口确实在补位
        AssertNear(c.Scene.Slots[2].Tile, Rect(c, t2 + 3_000_000, 2, out _));

        // 从收起态直接打开的应用窗口视图（其他程序的窗口没有在平铺位上淡出过）也一样
        var direct = mixed.Focus(w => w.ProcessName == "b", [new OverviewArea(Area, 1.5)]);
        Assert.Null(direct.Without(1).RelayoutFrom(0));
    }

    [Fact]
    public void Closing_a_window_while_switching_to_app_view_keeps_the_other_apps_fading_out()
    {
        // 刚换进应用窗口视图、其他程序的窗口还在平铺位上淡出时关掉一个窗口：它们从此刻的样子接着淡出，不跳回不透明
        var full = ThreeWindows();
        var mixed = OverviewScene.Build(full.Windows.Select((w, i) => w with { ProcessName = i == 0 ? "a" : "b" }).ToList(), [new OverviewArea(Area, 1.5, Bar)]);
        var (c, _, t) = Opened(mixed);
        var app = mixed.Focus(w => w.ProcessName == "b", [new OverviewArea(Area, 1.5)], animate: true);
        Assert.True(c.FocusApp(app, t));

        long t2 = t + 40_000;
        var before = Rect(c, t2, 0, out double fading);
        Assert.InRange(fading, 0.1, 0.95); // 还在淡出
        Assert.True(c.RemoveWindow(2, t2).Removed);
        AssertNear(before, Rect(c, t2, 0, out double still));
        Assert.Equal(fading, still, 6);
        double last = still;
        for (long u = t2 + 6_000; u < t2 + 2_000_000; u += 6_000)
        {
            Rect(c, u, 0, out double op);
            Assert.True(op <= last + 1e-9); // 接着淡出，不再变亮
            last = op;
        }
        Assert.Equal(0, last, 6);
    }

    [Fact]
    public void Closing_a_window_while_other_apps_fade_back_in_keeps_their_fade_going()
    {
        // 从应用窗口视图回到总览、其他程序的窗口还在淡入时关掉一个窗口：它们从此刻的样子接着淡入（同时补位），
        // 不一下子跳成不透明、原大（2.5.0 就有）；命中照样跟着画面
        var full = ThreeWindows();
        var mixed = OverviewScene.Build(full.Windows.Select((w, i) => w with { ProcessName = i == 0 ? "a" : "b" }).ToList(), [new OverviewArea(Area, 1.5, Bar)]);
        var (c, _, t) = Opened(mixed);
        var app = mixed.Focus(w => w.ProcessName == "b", [new OverviewArea(Area, 1.5)], animate: true);
        Assert.True(c.FocusApp(app, t));
        long t2 = t + 3_000_000;
        c.Sample(t2);
        Assert.True(c.UnfocusApp(mixed.ReturnFrom(app), t2));

        long t3 = t2 + 100_000;
        var before = Rect(c, t3, 0, out double faded);
        Assert.InRange(faded, 0.05, 0.95); // 还在淡入
        Assert.True(c.RemoveWindow(3, t3).Removed); // 窗口 3（下标 2）
        var scene = c.Scene;
        Assert.True(scene.IsEntering(0));
        AssertNear(before, Rect(c, t3, 0, out double still)); // 还画在原处、原来的大小
        Assert.Equal(faded, still, 6);

        var rects = new RectD[scene.Count];
        var op = new double[scene.Count];
        double last = still;
        int frames = 0;
        for (long u = t3 + 6_000; u < t3 + 2_000_000; u += 6_000)
        {
            var frame = c.Sample(u);
            OverviewController.WindowRects(scene, frame, rects, op);
            AssertHitsMatchDrawing(scene, frame, rects, op);
            Assert.True(op[0] >= last - 1e-9); // 接着淡入，不会先变暗
            last = op[0];
            if (frame.Relayout >= 1) break;
            frames++;
        }
        Assert.True(frames > 10);
        Assert.Equal(1, last, 6);
        AssertNear(scene.Slots[0].Tile, rects[0]); // 落定在补位后的平铺位、原大
    }

    /// <summary>这一刻画面上的样子：当前页场景与各窗口的矩形、不透明度（会推进控制器，按时间顺序调用）。</summary>
    private static (OverviewScene Scene, RectD[] Rects, double[] Op) Drawing(OverviewController c, long u)
    {
        var frame = c.Sample(u);
        var scene = c.Scene;
        var rects = new RectD[scene.Count];
        var op = new double[scene.Count];
        OverviewController.WindowRects(scene, frame, rects, op);
        return (scene, rects, op);
    }

    /// <summary>同 <see cref="DrawnAt"/>，返回窗口 id（没有为 null）。</summary>
    private static long? DrawnIdAt((OverviewScene Scene, RectD[] Rects, double[] Op) drawing, double x, double y)
    {
        int i = DrawnAt(drawing.Scene, drawing.Rects, drawing.Op, x, y);
        return i >= 0 ? drawing.Scene.Windows[i].Id : null;
    }

    /// <summary>画面上 (<paramref name="x"/>, <paramref name="y"/>) 处画在最上面、看得清（不透明度 ≥ 0.5）的在场窗口；没有为 -1。</summary>
    private static int DrawnAt(OverviewScene scene, RectD[] rects, double[] op, double x, double y)
    {
        for (int j = 0; j < scene.Count; j++)
            if (scene.IsPresent(j) && op[j] >= 0.5 && rects[j].Contains(x, y)) return j;
        return -1;
    }

    /// <summary>
    /// 这一帧的命中与画面一致：每个在场窗口画出来的范围里（中心、四角稍往里）点中的是画在最上面、看得清的那个在场窗口
    /// （还在淡入、不透明度不到一半的不算），范围外紧挨着的一点也一样（不会算成它）。
    /// </summary>
    private static void AssertHitsMatchDrawing(OverviewScene scene, in OverviewFrame frame, RectD[] rects, double[] op)
    {
        for (int i = 0; i < scene.Count; i++)
        {
            if (!scene.IsPresent(i)) continue;
            var r = rects[i];
            (double X, double Y)[] points =
            [
                (r.CenterX, r.CenterY), (r.Left + 1, r.Top + 1), (r.Right - 1, r.Top + 1), (r.Left + 1, r.Bottom - 1), (r.Right - 1, r.Bottom - 1),
                (r.Left - 1, r.CenterY), (r.Right + 1, r.CenterY), (r.CenterX, r.Top - 1), (r.CenterX, r.Bottom + 1),
            ];
            foreach (var (x, y) in points)
                Assert.Equal(DrawnAt(scene, rects, op, x, y), scene.HitTest(x, y, frame.Progress, frame.BarExpansion, frame.Relayout));
        }
    }

    [Fact]
    public void In_thumb_maps_screen_rects_proportionally()
    {
        var r = Bar.InThumb(0, Area);
        Assert.Equal(Bar.Thumbs[0].Left, r.Left, 6);
        Assert.Equal(Bar.Thumbs[0].Width, r.Width, 6);
        var half = Bar.InThumb(2, new RectD(1280, 764, 1280, 764));
        Assert.Equal(Bar.Thumbs[2].CenterX, half.Left, 6);
        Assert.Equal(Bar.Thumbs[2].CenterY, half.Top, 6);
    }
}
