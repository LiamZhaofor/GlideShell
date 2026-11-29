using GlideShell.Core.Configuration;

namespace GlideShell.Tests.Configuration;

/// <summary>#11：没有触摸板、只用鼠标的电脑，开着鼠标按键手势时不要每次启动都弹警告。</summary>
public class StartupNoticeTests
{
    [Theory]
    [InlineData(0, MouseDragButton.Back, false)]    // 没有触摸板、开了鼠标手势：能用，不弹
    [InlineData(0, MouseDragButton.Forward, false)]
    [InlineData(0, MouseDragButton.None, true)]     // 什么都用不了：照样弹
    [InlineData(1, MouseDragButton.Back, true)]     // 找到了触摸板但启动失败：照样弹
    [InlineData(1, MouseDragButton.None, true)]
    public void Warn_only_when_nothing_can_work(int touchpads, MouseDragButton button, bool expected)
        => Assert.Equal(expected, StartupNotice.WarnNoTouchpad(touchpads, button));
}
