using GlideShell.Core.Gestures;

namespace GlideShell.Core.Desktops;

/// <summary>
/// 「显示桌面」的交接目标（#6）：四指上滑 / 下滑、触发角都交给系统的任务栏命令，动画和手感都是 Windows 自己的，
/// 不再先播 GlideShell 的推开动画再让窗口跳到任务栏。下滑（桌面没显示）显示桌面，上滑（桌面显示着）把窗口拉回来；
/// 桌面没显示时上滑照旧打开总览（<paramref name="overview"/>）。一次手势只切换一次，跟手期间不再动。
/// <paramref name="toggle"/> 的参数是切换前桌面显示着没有：系统的「显示桌面」命令不会自己拉回（#8），宿主要按它发不同的命令。
/// </summary>
public sealed class NativeShowDesktopGesture(Func<bool> desktopShown, Action<bool> toggle, IGestureTarget overview) : IGestureTarget
{
    private bool _forwarding;
    private bool _prewarmed;

    public void Prepare(long hostUs)
    {
        if (_prewarmed || desktopShown()) return;
        _prewarmed = true;
        overview.Prepare(hostUs);
    }

    public void Unprepare(long hostUs)
    {
        if (!_prewarmed) return;
        _prewarmed = false;
        overview.Unprepare(hostUs);
    }

    public void Begin(in GestureEvent e)
    {
        bool shown = desktopShown();
        if (!shown && e.Direction == GestureDirection.Up)
        {
            // 桌面没显示时上滑：和原来一样打开总览
            _forwarding = true;
            overview.Begin(e);
            return;
        }
        _forwarding = false;
        if (shown ? e.Direction == GestureDirection.Up : e.Direction == GestureDirection.Down) toggle(shown);
    }

    public void Update(in GestureEvent e)
    {
        if (_forwarding) overview.Update(e);
    }

    public void End(in GestureEvent e)
    {
        if (!_forwarding) return;
        _forwarding = false;
        overview.End(e);
    }

    /// <summary>直接切换（触发角，UI 线程）：桌面显示着就拉回，否则显示桌面。</summary>
    public void Toggle() => toggle(desktopShown());
}
