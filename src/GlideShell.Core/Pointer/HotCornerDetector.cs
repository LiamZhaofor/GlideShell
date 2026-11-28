using GlideShell.Core.Configuration;
using GlideShell.Core.Geometry;

namespace GlideShell.Core.Pointer;

/// <summary>一块屏：范围（物理像素）和 DPI 缩放（1.0 = 96 DPI）。触发角的大小按 DIP 算，要高 DPI 屏上一样好碰。</summary>
public readonly record struct HotCornerScreen(RectD Bounds, double Scale);

/// <summary>
/// 触发角：宿主按固定间隔报告指针位置，指针停在某块屏的某个角上（且那个角外面没有别的屏，指针真的会被挡在那里）
/// 超过 <see cref="HotCornersConfig.DwellMs"/> 就触发一次；离开这块角上的触发区后才能再触发。按着鼠标键时不触发（正在拖东西）。
/// </summary>
public sealed class HotCornerDetector
{
    private int _corner = -1; // 正停在哪个角（0 左上、1 右上、2 左下、3 右下）
    private int _monitor = -1;
    private long _enteredUs;
    private bool _fired;

    /// <summary>
    /// 一次采样。返回这次要触发的动作（没有为 <see cref="HotCornerAction.None"/>）。
    /// <paramref name="screens"/> 是各块屏的整块范围（含任务栏）。
    /// </summary>
    public HotCornerAction Update(double x, double y, bool buttonsDown, long nowUs, IReadOnlyList<HotCornerScreen> screens, HotCornersConfig config)
    {
        var (monitor, corner) = Find(x, y, screens, config.AreaDip);
        if (corner < 0 || buttonsDown)
        {
            // 离开触发区（或按着鼠标键）：下一次进来重新计停留时间。触发区本身就是那块区域，
            // 不再另外要求离开 24px，免得挪开一点又回来时角落像是失灵了（#9）
            _corner = -1;
            _monitor = -1;
            return HotCornerAction.None;
        }
        if (corner != _corner || monitor != _monitor)
        {
            _corner = corner;
            _monitor = monitor;
            _enteredUs = nowUs;
            _fired = false;
        }
        var action = Action(corner, config);
        if (_fired || action == HotCornerAction.None || nowUs - _enteredUs < config.DwellMs * 1000) return HotCornerAction.None;
        _fired = true;
        return action;
    }

    public static HotCornerAction Action(int corner, HotCornersConfig c) => corner switch
    {
        0 => c.TopLeft,
        1 => c.TopRight,
        2 => c.BottomLeft,
        3 => c.BottomRight,
        _ => HotCornerAction.None,
    };

    /// <summary>指针所在的「真」角：某块屏的角，而且沿对角线往外一点不在任何屏上（两块屏相接处的角指针会滑过去，不算）。</summary>
    public static (int Monitor, int Corner) Find(double x, double y, IReadOnlyList<HotCornerScreen> screens, double areaDip)
    {
        for (int m = 0; m < screens.Count; m++)
        {
            var s = screens[m].Bounds;
            // 触发区从角上的那个像素往屏内延伸，大小按 DIP 算（macOS 也是十来个像素，1×1 的角基本碰不到，#9）
            double reach = Math.Max(1, areaDip * screens[m].Scale);
            for (int c = 0; c < 4; c++)
            {
                double cx = c % 2 == 0 ? s.Left : s.Right - 1, cy = c < 2 ? s.Top : s.Bottom - 1;
                if (Math.Abs(x - cx) > reach || Math.Abs(y - cy) > reach) continue;
                double ox = cx + (c % 2 == 0 ? -4 : 4), oy = cy + (c < 2 ? -4 : 4);
                bool open = true;
                foreach (var other in screens)
                    if (other.Bounds.Contains(ox, oy) || other.Bounds.Contains(ox, cy) || other.Bounds.Contains(cx, oy)) open = false;
                if (open) return (m, c);
            }
        }
        return (-1, -1);
    }
}
