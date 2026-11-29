namespace GlideShell.Core.Configuration;

/// <summary>启动时要不要弹提示（纯逻辑，便于测试）。</summary>
public static class StartupNotice
{
    /// <summary>
    /// 输入线程启动有问题时要不要弹「收不到触摸板输入」的警告。
    /// 没有触摸板、但开着鼠标按键手势的（只用鼠标的台式机），GlideShell 照样能用，不再每次启动都弹（#11）；
    /// 鼠标手势也关着时什么都用不了，照样提示。找到了触摸板但启动失败（设备打不开等）也照样提示。
    /// </summary>
    public static bool WarnNoTouchpad(int touchpads, MouseDragButton mouseButton)
        => touchpads > 0 || mouseButton == MouseDragButton.None;
}
