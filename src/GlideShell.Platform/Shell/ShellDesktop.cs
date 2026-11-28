using GlideShell.Platform.Diagnostics;
using GlideShell.Platform.Native;

namespace GlideShell.Platform.Shell;

/// <summary>
/// 系统的「显示桌面」：发给任务栏最右边那个按钮的同一条命令（WM_COMMAND 419），
/// 窗口按 Windows 自己的动画收起 / 拉回。找不到任务栏（资源管理器没在跑）时返回 false，什么也不做。
/// </summary>
public static class ShellDesktop
{
    private const uint WM_COMMAND = 0x0111;
    private const int ToggleDesktopCommand = 419;

    public static bool Toggle()
    {
        foreach (string cls in (string[])["Shell_TrayWnd", "Shell_SecondaryTrayWnd"])
        {
            nint hwnd = User32.FindWindowW(cls, null);
            if (hwnd == 0) continue;
            if (User32.PostMessageW(hwnd, WM_COMMAND, ToggleDesktopCommand, 0)) return true;
        }
        Log.Warn("显示桌面：找不到任务栏，无法用系统动画");
        return false;
    }
}
