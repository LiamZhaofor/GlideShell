using GlideShell.Core.Geometry;

namespace GlideShell.Core.Overview;

/// <summary>总览里关闭按钮的位置（#4）。</summary>
public enum CloseButtonPlacement
{
    /// <summary>左上角（macOS 调度中心的样子，默认）。</summary>
    Left,

    /// <summary>右上角（和 Windows 窗口的「×」同一边）。</summary>
    Right,

    /// <summary>不显示（用中键 / 右键点窗口关闭，或者根本不在总览里关）。</summary>
    Hidden,
}

/// <summary>总览里鼠标中键 / 右键点窗口卡片做什么（#4）。</summary>
public enum WindowClickAction
{
    /// <summary>什么也不做（右键时照常：后台程序栏上弹托盘菜单）。</summary>
    None,

    /// <summary>关闭这个窗口（和点关闭按钮一样）。</summary>
    Close,
}

/// <summary>
/// 总览里悬停窗口角上的关闭按钮（macOS 调度中心的样子）：深色圆底 + 白色「×」，圆心在平铺位角上往里一点。
/// </summary>
public static class CloseButton
{
    /// <summary>按钮直径（DIP）。</summary>
    public const double DiameterDip = 26;

    /// <summary>平铺位 <paramref name="tile"/> 上关闭按钮的外接正方形（物理像素），按 <paramref name="placement"/> 放在左上或右上角。</summary>
    public static RectD Rect(RectD tile, double dpiScale, CloseButtonPlacement placement = CloseButtonPlacement.Left)
    {
        double d = DiameterDip * dpiScale;
        double cx = placement == CloseButtonPlacement.Right ? tile.Right - d * 0.3 : tile.Left + d * 0.3, cy = tile.Top + d * 0.3;
        return new RectD(cx - d / 2, cy - d / 2, d, d);
    }

    /// <summary>点 (x, y) 是否落在按钮的圆里。</summary>
    public static bool Hit(RectD button, double x, double y)
    {
        double dx = x - button.CenterX, dy = y - button.CenterY, r = button.Width / 2;
        return dx * dx + dy * dy <= r * r;
    }

    /// <summary>画出 <paramref name="size"/>×<paramref name="size"/> 的按钮图（预乘 BGRA，4×4 超采样抗锯齿）。</summary>
    public static byte[] Render(int size)
    {
        const int Samples = 4;
        const double DiscAlpha = 0.92;
        const byte DiscR = 0x3A, DiscG = 0x3A, DiscB = 0x3E;
        var bgra = new byte[size * size * 4];
        double r = size / 2.0, halfStroke = Math.Max(0.75, size * 0.042), halfArm = size * 0.19;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                int disc = 0, cross = 0;
                for (int sy = 0; sy < Samples; sy++)
                    for (int sx = 0; sx < Samples; sx++)
                    {
                        double px = x + (sx + 0.5) / Samples - r, py = y + (sy + 0.5) / Samples - r;
                        if (px * px + py * py > r * r) continue;
                        disc++;
                        // 「×」：两条对角线段，u / v 是沿两条对角线的坐标
                        double u = (px + py) / Math.Sqrt(2), v = (px - py) / Math.Sqrt(2);
                        if ((Math.Abs(v) <= halfStroke && Math.Abs(u) <= halfArm) || (Math.Abs(u) <= halfStroke && Math.Abs(v) <= halfArm)) cross++;
                    }
                double white = cross / (double)(Samples * Samples), dark = (disc - cross) / (double)(Samples * Samples) * DiscAlpha;
                int i = (y * size + x) * 4;
                bgra[i] = (byte)Math.Round(white * 255 + dark * DiscB);
                bgra[i + 1] = (byte)Math.Round(white * 255 + dark * DiscG);
                bgra[i + 2] = (byte)Math.Round(white * 255 + dark * DiscR);
                bgra[i + 3] = (byte)Math.Round((white + dark) * 255);
            }
        return bgra;
    }
}
