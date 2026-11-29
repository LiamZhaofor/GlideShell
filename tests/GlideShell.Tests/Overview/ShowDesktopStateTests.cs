using GlideShell.Core.Desktops;
using GlideShell.Core.Gestures;

namespace GlideShell.Tests.Overview;

/// <summary>#10：系统动画版显示桌面「现在显示着没有」的判定。</summary>
public class ShowDesktopStateTests
{
    [Theory]
    [InlineData(true, true, true)]   // 我们自己最小化的窗口都还最小化着
    [InlineData(true, false, true)]
    [InlineData(false, false, true)] // 任务栏按钮 / Win+D 显示的：没有开着的窗口
    [InlineData(false, true, false)] // 点了一下桌面：前台是桌面，但窗口都还开着 → 没显示（#10）
    public void Showing_depends_on_hidden_windows_or_restored_windows(bool hidden, bool anyRestored, bool expected)
        => Assert.Equal(expected, ShowDesktopState.Showing(hidden, anyRestored));

    [Fact]
    public void Clicking_the_desktop_then_the_hot_corner_shows_the_desktop()
    {
        // 复现 #10：窗口都开着，用户点了一下桌面（前台 = 桌面），碰触发角应当显示桌面，而不是以为已经显示着去拉回
        Assert.False(ShowDesktopState.Showing(ownWindowsHidden: false, anyRestoredWindow: true));

        // 显示之后：系统收起窗口，当前桌面上没有开着的普通窗口 → 再碰触发角要拉回
        Assert.True(ShowDesktopState.Showing(ownWindowsHidden: false, anyRestoredWindow: false));

        // 拉回之后窗口又都开着，又回到「没显示」
        Assert.False(ShowDesktopState.Showing(ownWindowsHidden: false, anyRestoredWindow: true));
    }

    /// <summary>把判定接到 <see cref="NativeShowDesktopGesture"/> 上走一遍：发的是「显示」而不是「拉回」。</summary>
    [Fact]
    public void Hot_corner_after_clicking_the_desktop_sends_show_then_restore()
    {
        bool anyRestored = true;
        var calls = new List<string>();
        var g = new NativeShowDesktopGesture(
            () => ShowDesktopState.Showing(ownWindowsHidden: false, anyRestoredWindow: anyRestored),
            wasShown =>
            {
                calls.Add(wasShown ? "Restore" : "Show");
                anyRestored = wasShown; // 显示桌面后窗口都收起来了；拉回后都在
            },
            new FakeOverview());

        g.Toggle();
        Assert.Equal(["Show"], calls);
        g.Toggle();
        Assert.Equal(["Show", "Restore"], calls);
    }

    private sealed class FakeOverview : IGestureTarget
    {
        public void Prepare(long hostUs) { }
        public void Unprepare(long hostUs) { }
        public void Begin(in GestureEvent e) { }
        public void Update(in GestureEvent e) { }
        public void End(in GestureEvent e) { }
    }
}
