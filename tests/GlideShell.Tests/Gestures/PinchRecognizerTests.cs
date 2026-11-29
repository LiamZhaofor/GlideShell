using GlideShell.Core.Gestures;
using GlideShell.Core.Input;
using GlideShell.Tests.Support;

namespace GlideShell.Tests.Gestures;

/// <summary>#3：四指以上的捏拢 / 散开（macOS 的捏拢 = 启动台，散开 = 显示桌面）。</summary>
public class PinchRecognizerTests
{
    /// <summary>
    /// <paramref name="fingers"/> 根手指均匀分布在以 (cx, cy) 为圆心、半径从 <paramref name="r0"/> 变到 <paramref name="r1"/> 的圆上，
    /// 圆心同时平移 (dx, dy)，用 <paramref name="durationMs"/> 走完，然后抬起。
    /// </summary>
    private static List<GestureEvent> Radial(int fingers, double r0, double r1, double dx = 0, double dy = 0, double durationMs = 300, double settleMs = 80)
    {
        const double cx = 60, cy = 40, intervalMs = 4;
        (int, double, double)[] At(double r, double ox, double oy) => Enumerable.Range(0, fingers)
            .Select(i => (i, cx + ox + r * Math.Cos(2 * Math.PI * i / fingers), cy + oy + r * Math.Sin(2 * Math.PI * i / fingers))).ToArray();

        var s = new TouchScript().Down(0, At(r0, 0, 0));
        // 指数稳定：手指先按住不动
        for (double t = intervalMs; t <= settleMs; t += intervalMs) s.Down(intervalMs, At(r0, 0, 0));
        int steps = (int)(durationMs / intervalMs);
        for (int k = 1; k <= steps; k++)
        {
            double f = k / (double)steps;
            s.Down(intervalMs, At(r0 + (r1 - r0) * f, dx * f, dy * f));
        }
        s.Lift(4, TouchScript.Ids(fingers));
        return s.Run();
    }

    [Fact]
    public void Four_fingers_pinching_in_reports_one_pinch_in()
    {
        var events = Radial(4, r0: 25, r1: 10);
        var pinch = Assert.Single(events, e => e.Kind == GestureKind.Pinch);
        Assert.Equal(GestureDirection.In, pinch.Direction);
        Assert.Equal(4, pinch.Fingers);
        Assert.DoesNotContain(events, e => e.Kind == GestureKind.Swipe && e.Phase == GesturePhase.Began);
    }

    [Fact]
    public void Five_fingers_spreading_out_reports_one_pinch_out()
    {
        var events = Radial(5, r0: 12, r1: 30);
        var pinch = Assert.Single(events, e => e.Kind == GestureKind.Pinch);
        Assert.Equal(GestureDirection.Out, pinch.Direction);
        Assert.Equal(5, pinch.Fingers);
    }

    [Fact]
    public void A_swipe_with_fingers_moving_together_is_not_a_pinch()
    {
        // 四指一起上滑 30mm：半径不变
        var events = Radial(4, r0: 20, r1: 20, dy: -30);
        Assert.DoesNotContain(events, e => e.Kind == GestureKind.Pinch);
        Assert.Contains(events, e => e.Kind == GestureKind.Swipe && e.Phase == GesturePhase.Began && e.Direction == GestureDirection.Up);
    }

    [Fact]
    public void A_swipe_where_fingers_drift_apart_a_little_is_still_a_swipe()
    {
        // 上滑 30mm，手指自然张开 4mm（小于阈值，也远小于质心位移）
        var events = Radial(4, r0: 20, r1: 24, dy: -30);
        Assert.DoesNotContain(events, e => e.Kind == GestureKind.Pinch);
        Assert.Contains(events, e => e.Kind == GestureKind.Swipe && e.Phase == GesturePhase.Began);
    }

    [Fact]
    public void Three_fingers_pinching_in_reports_one_pinch_in()
    {
        // 很多人是拇指 + 两指捏，拇指常常不算触点（用户实测：捏拢被当成三指下滑，散开被当成三指上滑）。
        // 三指捏拢只要半径变化够明显、比整体移动明显，就要认成捏拢，而不是三指滑动。
        var events = Radial(3, r0: 24, r1: 14);
        var pinch = Assert.Single(events, e => e.Kind == GestureKind.Pinch);
        Assert.Equal(GestureDirection.In, pinch.Direction);
        Assert.Equal(3, pinch.Fingers);
        Assert.DoesNotContain(events, e => e.Kind == GestureKind.Swipe && e.Phase == GesturePhase.Ended && e.Fingers == 3 && e.Direction == GestureDirection.Down);
    }

    [Fact]
    public void A_three_finger_swipe_is_still_a_swipe()
    {
        // 三指一起上滑 / 下滑：半径不变，不能被当成捏拢
        Assert.DoesNotContain(Radial(3, r0: 20, r1: 20, dy: -28), e => e.Kind == GestureKind.Pinch);
        Assert.DoesNotContain(Radial(3, r0: 20, r1: 20, dy: 28), e => e.Kind == GestureKind.Pinch);
    }

    [Fact]
    public void Pinch_can_be_turned_off()
    {
        const double cx = 60, cy = 40;
        (int, double, double)[] At(double r) => Enumerable.Range(0, 4)
            .Select(i => (i, cx + r * Math.Cos(Math.PI / 2 * i), cy + r * Math.Sin(Math.PI / 2 * i))).ToArray();
        var s = new TouchScript().Down(0, At(25));
        for (int k = 0; k < 20; k++) s.Down(4, At(25));
        for (int k = 1; k <= 75; k++) s.Down(4, At(25 - 15.0 * k / 75));
        s.Lift(4, TouchScript.Ids(4));
        var events = s.Run(new GestureSettings { PinchMm = 0 });
        Assert.DoesNotContain(events, e => e.Kind == GestureKind.Pinch);
    }

    [Fact]
    public void Pinch_is_still_recognized_after_landing_jitter_already_started_a_swipe()
    {
        // 真机：四指落下时质心先抖过 2mm 的滑动阈值（滑动已经 Began），之后才向中间捏。
        // 以前只在滑动开始前检查捏拢，这种情况永远认不出来（用户实测「四指捏拢没反应」）。
        const double cx = 60, cy = 40;
        (int, double, double)[] At(double r, double oy) => Enumerable.Range(0, 4)
            .Select(i => (i, cx + r * Math.Cos(Math.PI / 2 * i + 0.3), cy + oy + r * Math.Sin(Math.PI / 2 * i + 0.3))).ToArray();
        var s = new TouchScript().Down(0, At(25, 0));
        for (int k = 1; k <= 10; k++) s.Down(4, At(25, -0.5 * k)); // 一起往上漂 5mm：滑动开始
        for (int k = 1; k <= 60; k++) s.Down(4, At(25 - 15.0 * k / 60, -5)); // 然后捏拢 15mm
        s.Lift(4, TouchScript.Ids(4));
        var events = s.Run();

        Assert.Contains(events, e => e.Kind == GestureKind.Swipe && e.Phase == GesturePhase.Began);
        var pinch = Assert.Single(events, e => e.Kind == GestureKind.Pinch);
        Assert.Equal(GestureDirection.In, pinch.Direction);
        int at = events.IndexOf(pinch);
        Assert.Equal(GesturePhase.Cancelled, events[at - 1].Phase); // 已经开始的滑动先取消（总览等回到原样）
        Assert.DoesNotContain(events, e => e.Kind == GestureKind.Swipe && e.Phase == GesturePhase.Ended);
    }

    [Fact]
    public void A_long_four_finger_swipe_with_drifting_fingers_is_not_a_pinch()
    {
        // 四指上滑 40mm，途中手指慢慢并拢 5mm：半径变化不到阈值，也远小于整体移动
        var events = Radial(4, r0: 22, r1: 17, dy: -40, durationMs: 400);
        Assert.DoesNotContain(events, e => e.Kind == GestureKind.Pinch);
        Assert.Contains(events, e => e.Kind == GestureKind.Swipe && e.Phase == GesturePhase.Ended);
    }

    [Fact]
    public void Nothing_more_is_reported_after_the_pinch_until_all_fingers_lift()
    {
        var events = Radial(4, r0: 25, r1: 5);
        int pinchAt = events.FindIndex(e => e.Kind == GestureKind.Pinch);
        Assert.True(pinchAt >= 0);
        Assert.Empty(events.Skip(pinchAt + 1));
        // 捏拢之前报过 Possible（路由会预热总览等）：捏拢那一刻先报 Failed，让预热作废
        Assert.Equal(GesturePhase.Failed, events[pinchAt - 1].Phase);
    }

    [Fact]
    public void Real_traces_contain_no_pinches()
    {
        // 真机录的三指 / 四指滑动轨迹（tests/Traces）里不应该有一次被误认成捏拢 / 散开
        string dir = Path.Combine(AppContext.BaseDirectory, "Traces");
        int files = 0;
        foreach (string file in Directory.EnumerateFiles(dir, "*.jsonl", SearchOption.AllDirectories))
        {
            if (Path.GetFileName(file) == "15-pinch.jsonl") continue; // 这是真捏拢，见下一条
            files++;
            var trace = GlideShell.Core.Tracing.PtpTrace.Load(file);
            var events = GlideShell.Core.Tracing.ScenarioExpectations.Recognize(trace, new GestureSettings());
            Assert.True(!events.Any(e => e.Kind == GestureKind.Pinch), $"{Path.GetFileName(file)} 里有捏拢 / 散开");
        }
        Assert.True(files > 0);
    }

    [Fact]
    public void The_recorded_pinch_trace_is_recognized_with_the_default_thresholds()
    {
        // 2026-11-29 真机录的四指捏拢 / 散开（tests/Traces/15-pinch.jsonl）：用力捏 / 张开时半径只变 4–8mm，
        // 以前按 8mm 的阈值只认出一次（用户反馈「四指捏拢没反应」）。默认阈值 4.5mm / 1.2 倍要全部都认出来。
        var trace = GlideShell.Core.Tracing.PtpTrace.Load(Path.Combine(AppContext.BaseDirectory, "Traces", "15-pinch.jsonl"));
        var events = GlideShell.Core.Tracing.ScenarioExpectations.Recognize(trace, new GestureSettings());
        var pinches = events.Where(e => e.Kind == GestureKind.Pinch).Select(e => e.Direction).ToList();
        Assert.True(pinches.Count(d => d == GestureDirection.In) >= 3, $"捏拢只认出 {pinches.Count(d => d == GestureDirection.In)} 次");
        Assert.True(pinches.Count(d => d == GestureDirection.Out) >= 2, $"散开只认出 {pinches.Count(d => d == GestureDirection.Out)} 次");
    }
}
