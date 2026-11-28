using GlideShell.Platform.Diagnostics;
using GlideShell.Platform.Native;

namespace GlideShell.Platform.Shell;

/// <summary>
/// 系统的「显示桌面」：发给任务栏的命令，窗口按 Windows 自己的动画收起 / 拉回。
/// 419 是任务栏最右边那个按钮的「显示桌面」，416 是「撤销全部最小化」（任务栏右键菜单里的「显示打开的窗口」）。
/// 以前以为 419 自己会来回切换，实测（Win11 26300）它只会显示桌面、再发一次什么也不做，
/// Shell.Application 的 ToggleDesktop 也一样，所以拉回要发 416（#8）。
/// </summary>
public static class ShellDesktop
{
    private const uint WM_COMMAND = 0x0111;
    private const int ShowDesktopCommand = 419;
    private const int RestoreWindowsCommand = 416;

    /// <summary>显示桌面。找不到任务栏（资源管理器没在跑）时返回 false，什么也不做。</summary>
    public static bool Show() => Post(ShowDesktopCommand, "显示桌面");

    /// <summary>把显示桌面时收起的窗口拉回来。</summary>
    public static bool Restore() => Post(RestoreWindowsCommand, "拉回窗口");

    /// <summary>按桌面现在显示着没有切换：显示着就拉回，否则显示桌面。</summary>
    public static bool Toggle(bool desktopShown) => desktopShown ? Restore() : Show();

    private static bool Post(int command, string what)
    {
        foreach (string cls in (string[])["Shell_TrayWnd", "Shell_SecondaryTrayWnd"])
        {
            nint hwnd = User32.FindWindowW(cls, null);
            if (hwnd == 0) continue;
            if (User32.PostMessageW(hwnd, WM_COMMAND, command, 0)) return true;
        }
        Log.Warn($"{what}：找不到任务栏，无法用系统动画");
        return false;
    }
}
