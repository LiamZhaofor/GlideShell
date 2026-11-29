namespace GlideShell.Core.Desktops;

/// <summary>
/// 「桌面现在显示着没有」的判定（系统动画版显示桌面：触发角与四指上滑共用）：
/// 我们最小化过的窗口都还最小化着，或者当前桌面上已经没有开着的普通窗口（用任务栏按钮 / Win+D 显示的）。
/// 不能只看前台：用户点一下桌面，前台就是桌面，但窗口都还开着，这时应当显示桌面（#10），不能当成已经显示着而去拉回。
/// </summary>
public static class ShowDesktopState
{
    /// <param name="ownWindowsHidden">我们自己最小化过的窗口都在，而且都还最小化着。</param>
    /// <param name="anyRestoredWindow">当前桌面上还有没最小化的普通窗口（总览会收录的那种）。</param>
    public static bool Showing(bool ownWindowsHidden, bool anyRestoredWindow) => ownWindowsHidden || !anyRestoredWindow;
}
