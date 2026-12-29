using System.Text.Json.Serialization;
using GlideShell.Core.Gestures;
using GlideShell.Core.Motion;
using static GlideShell.Core.Localization.L;

namespace GlideShell.Core.Configuration;

public sealed record SpringConfig
{
    /// <summary>弹簧周期（秒），越小越快。</summary>
    public double Response { get; set; } = 0.35;

    /// <summary>阻尼比：1 = 不回弹，小于 1 有回弹。</summary>
    public double DampingRatio { get; set; } = 0.86;

    public SpringParameters ToParameters() => new(Response, DampingRatio);
}

public sealed record OverviewConfig
{
    /// <summary>沿锁定轴滑动多少毫米 = 完全展开。</summary>
    public double TravelMm { get; set; } = 30;

    public SpringConfig Spring { get; set; } = new();

    public bool PrimaryMonitorOnly { get; set; }

    /// <summary>展开后背景（桌面）变暗的程度：0 = 不变暗，1 = 全黑。</summary>
    public double BackdropDim { get; set; } = 0.6;

    /// <summary>
    /// 实验：用共享缩略图视觉（未公开的 dwmapi#147 + DirectComposition）代替经典 DWM 缩略图。
    /// 高刷新率屏幕上明显更流畅（S4）；系统不支持时自动退回经典缩略图。
    /// </summary>
    public bool SharedThumbnails { get; set; } = true;

    /// <summary>收起态下沿收起方向滑（默认三指下滑）：应用窗口视图，只平铺当前程序的窗口（macOS App Exposé）。</summary>
    public bool AppWindows { get; set; } = true;

    /// <summary>总览里同一个程序的窗口排在一起（默认按窗口原来的位置就近排）。</summary>
    public bool GroupByApp { get; set; }

    /// <summary>
    /// 总览顶部的桌面条一直展开成各桌面的缩略图（#15），窗口排在它下面；默认平时只显示桌面名，指针移上去才展开（macOS 调度中心）。
    /// 只在有两个以上桌面时生效：只有一个桌面时桌面条照旧收在顶边，指针碰到顶边才展开。
    /// </summary>
    public bool ExpandDesktopBar { get; set; }

    /// <summary>
    /// 总览底部显示后台程序：此刻在托盘里、没有可见窗口的程序（关到托盘的微信、Steam，Tailscale 这类托盘工具）。
    /// 点有主窗口的打开它的窗口，点托盘工具弹出它的托盘菜单；右键都是托盘菜单。
    /// </summary>
    public bool TrayApps { get; set; } = true;

    /// <summary>总览里直接打字搜索并打开程序（拼音、首字母都能找；Esc 回到窗口）。</summary>
    public bool Search { get; set; } = true;

    /// <summary>
    /// 在任何程序里按下就单独弹出搜索框（不进总览；总览开着时在总览里搜）的快捷键（<see cref="Hotkey"/> 的写法，如 <c>Alt+Space</c>；空串 = 不用）。
    /// 再按一次收起。前台是全屏程序（游戏、视频、演示）时不响应，按键照常交给它。
    /// </summary>
    public string SearchHotkey { get; set; } = DefaultSearchHotkey;

    public const string DefaultSearchHotkey = "Alt+Space";

    /// <summary>
    /// 手动添加到搜索里的程序（文件完整路径：exe、快捷方式 .lnk、.bat 等）：开始菜单里没有的程序加进来也能搜到、打开。
    /// 名字取 exe 的文件说明，没有就用文件名。设置里「手动添加的程序」改的就是它。
    /// </summary>
    public string[] SearchExtraApps { get; set; } = [];

    /// <summary>后台程序栏里不显示的程序（exe 完整路径，不分大小写）。设置里「选择显示哪些程序」改的就是它。</summary>
    public string[] HiddenTrayApps { get; set; } = [];

    /// <summary>
    /// 总览、应用窗口视图、切换条里窗口卡片的圆角半径（屏幕上的 DIP，0–32），不随窗口缩放：大小卡片的圆角一样大。
    /// 窗口从原位飞到平铺位的途中，圆角从窗口自己的（Windows 11 是 8，最大化是 0）过渡到这个值。0 = 直角。
    /// 2.2 之前是 <c>cornerRadius</c>（按窗口原尺寸算、随卡片缩小）；意思变了，所以换了名字，旧的设置不再读。
    /// </summary>
    public double CardRadius { get; set; } = DefaultCardRadius;

    public const double DefaultCardRadius = 16;

    /// <summary>悬停窗口上的关闭按钮放在哪（#4）：左上（macOS 的样子，默认）、右上（和 Windows 的「×」同一边），或不显示。</summary>
    public Overview.CloseButtonPlacement CloseButton { get; set; } = Overview.CloseButtonPlacement.Left;

    /// <summary>总览里用鼠标中键点窗口卡片做什么（#4）：默认关闭这个窗口（和浏览器里中键关标签页一样）。</summary>
    public Overview.WindowClickAction MiddleClick { get; set; } = Overview.WindowClickAction.Close;

    /// <summary>总览里用鼠标右键点窗口卡片做什么（#4）：默认什么也不做。</summary>
    public Overview.WindowClickAction RightClick { get; set; } = Overview.WindowClickAction.None;
}

public sealed record UpdatesConfig
{
    /// <summary>
    /// 自动检查有没有新版本：启动后约 20 秒、之后每天一次，向 GitHub 查询最新的正式版本号（只有这一个请求，不发送任何其他数据）。
    /// 发现新版本时托盘通知一次。关掉后程序完全不联网（设置里手动点「检查」除外）。
    /// </summary>
    public bool Check { get; set; } = true;

    /// <summary>
    /// 发现新版本后自动安装（默认关）：等用户空闲（没有手势、全屏、键鼠操作）时，下载、校验 SHA-256、安装并重新启动，不弹确认。
    /// 只对能一键升级的装法生效（winget、Program Files 下的 UIAccess 版仍只通知）；同一个版本失败了不会反复试。
    /// 依赖 <see cref="Check"/>：自动检查关着时不会联网，也就不会自动安装。
    /// </summary>
    public bool AutoInstall { get; set; }

    /// <summary>自动安装实际是否生效（要自动检查也开着）。</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool AutoInstallActive => Check && AutoInstall;
}

public sealed record SwitcherConfig
{
    /// <summary>横滑多少毫米切换一个窗口。</summary>
    public double MmPerWindow { get; set; } = 22;

    /// <summary>
    /// Alt+Tab 也用 GlideShell 的切换条（替代系统的）：按住 Alt 每按一次 Tab 移动一格，松开 Alt 切过去；快速按一下直接切到上一个窗口。
    /// 暂停、排除的程序在前台、全屏暂停时仍交给系统。
    /// </summary>
    public bool TakeOverAltTab { get; set; } = true;

    public SpringConfig Spring { get; set; } = new() { Response = 0.3, DampingRatio = 0.9 };
}

public sealed record DesktopConfig
{
    /// <summary>
    /// 是否由 GlideShell 接管四指横滑切桌面。Win11 原生四指切桌面本身已经跟手（S3），
    /// 关掉后四指横滑交还系统。虚拟桌面接口自检不通过时自动视为关闭。
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>横滑多少毫米 = 整整切过一个桌面。</summary>
    public double TravelMm { get; set; } = 55;

    /// <summary>Ctrl+Win+←/→ 也用 GlideShell 的切桌面动画（替代系统动画）；总览展开时改为在总览里翻页。</summary>
    public bool TakeOverHotkeys { get; set; } = true;

    /// <summary>
    /// 显示桌面（四指下滑、触发角）用系统的动画：等于点任务栏最右边的「显示桌面」按钮，窗口按 Windows 自己的方式收起。
    /// 关掉（默认）用 GlideShell 的推开动画：窗口跟着手指滑到屏幕外。
    /// </summary>
    public bool NativeShowDesktop { get; set; }

    public SpringConfig Spring { get; set; } = new() { Response = 0.32, DampingRatio = 0.92 };
}

/// <summary>触发角能做的事。</summary>
public enum HotCornerAction
{
    None,
    Overview,
    AppWindows,
    ShowDesktop,
}

public sealed record HotCornersConfig
{
    public HotCornerAction TopLeft { get; set; }
    public HotCornerAction TopRight { get; set; }
    public HotCornerAction BottomLeft { get; set; }
    public HotCornerAction BottomRight { get; set; }

    /// <summary>指针在角上停多久才触发（毫秒），免得甩过角落时误触。</summary>
    public double DwellMs { get; set; } = 100;

    /// <summary>角落的触发区多大（DIP，随显示器 DPI 缩放）：指针进入角落里这么大的一块区域就算停在角上。</summary>
    public double AreaDip { get; set; } = 10;

    public bool Any => TopLeft != HotCornerAction.None || TopRight != HotCornerAction.None ||
                       BottomLeft != HotCornerAction.None || BottomRight != HotCornerAction.None;
}

public sealed record DragConfig
{
    /// <summary>慢速时每毫米手指位移移动多少物理像素。</summary>
    public double PixelsPerMm { get; set; } = 14;

    /// <summary>速度加速系数：100mm/s 时增益乘以 (1 + 加速)，最多按 400mm/s 计。</summary>
    public double Acceleration { get; set; } = 0.6;
}

/// <summary>按住拖动的鼠标键。</summary>
public enum MouseDragButton
{
    None,

    /// <summary>侧键「后退」（XButton1）。</summary>
    Back,

    /// <summary>侧键「前进」（XButton2）。</summary>
    Forward,

    /// <summary>中键（按下滚轮）。</summary>
    Middle,
}

/// <summary>
/// 鼠标按键手势（Mac Mouse Fix 的「按住拖动 → 调度中心与空间」）：按住 <see cref="Button"/> 拖动，左右切换桌面、上拉总览、下拉应用窗口视图。
/// 只点一下（没拖开）照常是这个键原来的功能。
/// </summary>
public sealed record MouseGesturesConfig
{
    public MouseDragButton Button { get; set; } = MouseDragButton.Back;

    /// <summary>
    /// 灵敏度倍数。1 = Mac Mouse Fix 的手感：横向拖过一个屏宽切过一个桌面（桌面跟着指针走），竖向拖过半个屏高完全展开总览。
    /// </summary>
    public double Sensitivity { get; set; } = 1;

    /// <summary>
    /// 单击中键做什么（#5，默认什么都不做，中键保持原来的功能）：只点一下、没拖开时触发。
    /// 按住中键拖动仍然是上面的手势（选了「中键」作手势键时），拖开了就不算单击。
    /// </summary>
    public MouseTapAction MiddleClick { get; set; } = MouseTapAction.None;
}

/// <summary>鼠标中键单击能做的事（#5）。</summary>
public enum MouseTapAction
{
    /// <summary>不接管，中键照常是原来的功能（例如中键粘贴、新标签页打开链接）。</summary>
    None,

    /// <summary>显示桌面 / 拉回窗口（和触发角「显示桌面」一样）。</summary>
    ShowDesktop,
}

/// <summary>捏拢 / 散开手势能做的事（#3）。</summary>
public enum PinchAction
{
    None,

    /// <summary>启动台：弹出搜索窗（和 Alt+Space 一样，按名字打开程序）。</summary>
    Launchpad,

    /// <summary>显示桌面 / 拉回窗口。</summary>
    ShowDesktop,

    /// <summary>窗口总览。</summary>
    Overview,
}

/// <summary>
/// 捏拢 / 散开手势（#3，macOS 的捏拢 = 启动台、散开 = 显示桌面）。<b>实验性，默认关闭，设置界面里没有</b>：
/// 真机上拇指常常不算触点，捏拢和三指上下滑分不干净（2026-11-29 用户实测后决定暂时不提供）。
/// 关着时识别器完全不检查捏拢（见 <see cref="GlideShellConfig.EffectiveRecognition"/>），三指 / 四指滑动和以前一样。
/// </summary>
public sealed record PinchConfig
{
    public bool Enabled { get; set; }

    /// <summary>捏拢（手指向中间收）做什么。</summary>
    public PinchAction In { get; set; } = PinchAction.Launchpad;

    /// <summary>散开（手指向外张开）做什么。</summary>
    public PinchAction Out { get; set; } = PinchAction.ShowDesktop;
}

// 配置记录的属性用 set 而不是 init：System.Text.Json 源生成对 init 属性用对象初始化器一次性赋值，
// JSON 里缺失的字段会被设成 null / 0，覆盖掉默认值；set 属性则是构造后逐个赋值，缺失字段保留默认值。

/// <summary>
/// 用户配置（%APPDATA%\GlideShell\config.json）。缺失的字段取默认值；越界的数值会被夹回合法范围并报告。
/// </summary>
public sealed record GlideShellConfig
{
    public const int CurrentVersion = 1;

    public int Version { get; set; } = CurrentVersion;

    /// <summary>识别参数（灵敏度）。</summary>
    public GestureSettings Recognition { get; set; } = new();

    /// <summary>自定义映射；不填时按 <see cref="ThreeFingerDrag"/> 取默认映射表。</summary>
    public List<GestureBinding>? Bindings { get; set; }

    /// <summary>三指拖移（P6）。开启后三指整组让给拖移，总览等改为四指。</summary>
    public bool ThreeFingerDrag { get; set; }

    /// <summary>
    /// 三指轻点 = 鼠标中键，由 GlideShell 自己识别并发送中键点击（不依赖系统的三指轻点，有的机器上系统的会失灵）。
    /// 开启时系统自己的三指轻点在接管期间置为「无」，两边不会各点一次；退出、暂停时还原。关掉后三指轻点交还 Windows 的设置。
    /// </summary>
    public bool ThreeFingerTapMiddleClick { get; set; } = true;

    public OverviewConfig Overview { get; set; } = new();

    public SwitcherConfig Switcher { get; set; } = new();

    public DesktopConfig Desktops { get; set; } = new();

    public DragConfig Drag { get; set; } = new();

    /// <summary>鼠标按键手势。</summary>
    public MouseGesturesConfig Mouse { get; set; } = new();

    /// <summary>四指以上的捏拢 / 散开（#3）。</summary>
    public PinchConfig Pinch { get; set; } = new();

    /// <summary>前台是这些进程时不接管手势（进程名，不含 .exe，不区分大小写）。</summary>
    public List<string> ExcludedProcesses { get; set; } = [];

    /// <summary>前台是全屏应用（独占全屏，或没有标题栏和边框、铺满整块屏的无边框全屏）时不接管手势；最大化的窗口、截图工具的覆盖层不算。</summary>
    public bool PauseInFullscreen { get; set; } = true;

    /// <summary>触发角：指针停在屏幕某个角上时触发的动作。</summary>
    public HotCornersConfig HotCorners { get; set; } = new();

    /// <summary>升级检测。</summary>
    public UpdatesConfig Updates { get; set; } = new();

    /// <summary>界面语言："auto"（跟随系统：系统界面是中文就用中文，否则英文）、"zh-CN"、"en"。日志始终是中文。</summary>
    public string Language { get; set; } = Localization.L.Auto;

    [JsonIgnore] // 计算值，不写进配置文件
    public GestureMap EffectiveMap => Bindings is { Count: > 0 } b
        ? new GestureMap(b)
        : ThreeFingerDrag ? GestureMap.WithThreeFingerDrag : GestureMap.Default;

    /// <summary>识别器实际用的参数：捏拢 / 散开关着时不检查（<c>PinchMm = 0</c>），免得把三指滑动当成捏拢吞掉。</summary>
    [JsonIgnore]
    public GestureSettings EffectiveRecognition => Pinch.Enabled ? Recognition : Recognition with { PinchMm = 0 };

    /// <summary>把越界数值夹回合法范围，返回修正后的配置与问题列表（映射冲突时回退到默认映射）。</summary>
    public (GlideShellConfig Config, IReadOnlyList<string> Problems) Sanitize()
    {
        var problems = new List<string>();
        double Clamp(double v, double min, double max, string name)
        {
            if (double.IsFinite(v) && v >= min && v <= max) return v;
            double fixedValue = double.IsFinite(v) ? Math.Clamp(v, min, max) : min;
            problems.Add(F("{0}={1} 超出范围 [{2}, {3}]，已改为 {4}", name, v, min, max, fixedValue));
            return fixedValue;
        }
        SpringConfig FixSpring(SpringConfig s, string name) => s with
        {
            Response = Clamp(s.Response, 0.05, 2, $"{name}.Response"),
            DampingRatio = Clamp(s.DampingRatio, 0.1, 3, $"{name}.DampingRatio"),
        };
        string FixHotkey(string? text, string fallback, string name)
        {
            if (Hotkey.TryParse(text, out var hotkey) && (hotkey.IsNone || hotkey.IsValid)) return hotkey.ToString();
            problems.Add(F("{0}={1} 不是可用的快捷键（要带 Ctrl、Alt 或 Win，例如 Alt+Space），已改为 {2}", name, text, fallback));
            return fallback;
        }

        var r = Recognition;
        double slop = Clamp(r.SlopMm, 0.5, 20, "Recognition.SlopMm");
        var recognition = r with
        {
            MinFingers = (int)Clamp(r.MinFingers, 3, 5, "Recognition.MinFingers"),
            SlopMm = slop,
            FingerSettleMs = Clamp(r.FingerSettleMs, 0, 200, "Recognition.FingerSettleMs"),
            TapMaxDurationMs = Clamp(r.TapMaxDurationMs, 50, 1000, "Recognition.TapMaxDurationMs"),
            TapMaxMoveMm = Clamp(r.TapMaxMoveMm, 0, slop, "Recognition.TapMaxMoveMm"),
            AdoptNearFingerMm = Clamp(r.AdoptNearFingerMm, 0, 60, "Recognition.AdoptNearFingerMm"),
            AxisLockRatio = Clamp(r.AxisLockRatio, 0.25, 4, "Recognition.AxisLockRatio"),
            VelocityWindowMs = Clamp(r.VelocityWindowMs, 20, 300, "Recognition.VelocityWindowMs"),
            StaleTimeoutMs = Clamp(r.StaleTimeoutMs, 1000, 60_000, "Recognition.StaleTimeoutMs"),
        };

        var bindings = Bindings;
        if (bindings is { Count: > 0 })
        {
            var mapProblems = new GestureMap(bindings).Validate(ThreeFingerDrag);
            if (mapProblems.Count > 0)
            {
                problems.AddRange(mapProblems);
                problems.Add(T("手势映射有冲突，已改用默认映射"));
                bindings = null;
            }
        }

        string language = Language?.ToLowerInvariant() switch
        {
            "auto" => Localization.L.Auto,
            "zh-cn" or "zh" => "zh-CN",
            "en" or "en-us" => "en",
            _ => Localization.L.Auto,
        };
        if (language == Localization.L.Auto && !string.Equals(Language, Localization.L.Auto, StringComparison.OrdinalIgnoreCase))
            problems.Add(F("Language={0} 不认识（可以是 auto、zh-CN、en），已改为跟随系统", Language));

        var config = this with
        {
            Version = CurrentVersion,
            Language = language,
            Recognition = recognition,
            Bindings = bindings,
            Overview = Overview with
            {
                TravelMm = Clamp(Overview.TravelMm, 5, 100, "Overview.TravelMm"),
                BackdropDim = Clamp(Overview.BackdropDim, 0, 1, "Overview.BackdropDim"),
                CardRadius = Clamp(Overview.CardRadius, 0, 32, "Overview.CardRadius"),
                SearchHotkey = FixHotkey(Overview.SearchHotkey, OverviewConfig.DefaultSearchHotkey, "Overview.SearchHotkey"),
                HiddenTrayApps = Overview.HiddenTrayApps?.Where(e => !string.IsNullOrWhiteSpace(e)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray() ?? [],
                SearchExtraApps = Overview.SearchExtraApps?.Where(e => !string.IsNullOrWhiteSpace(e)).Select(e => e.Trim())
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToArray() ?? [],
                Spring = FixSpring(Overview.Spring, "Overview.Spring"),
            },
            Switcher = Switcher with
            {
                MmPerWindow = Clamp(Switcher.MmPerWindow, 5, 100, "Switcher.MmPerWindow"),
                Spring = FixSpring(Switcher.Spring, "Switcher.Spring"),
            },
            Drag = Drag with
            {
                PixelsPerMm = Clamp(Drag.PixelsPerMm, 1, 80, "Drag.PixelsPerMm"),
                Acceleration = Clamp(Drag.Acceleration, 0, 4, "Drag.Acceleration"),
            },
            Mouse = Mouse with { Sensitivity = Clamp(Mouse.Sensitivity, 0.25, 4, "Mouse.Sensitivity") },
            Desktops = Desktops with
            {
                TravelMm = Clamp(Desktops.TravelMm, 10, 150, "Desktops.TravelMm"),
                Spring = FixSpring(Desktops.Spring, "Desktops.Spring"),
            },
            HotCorners = HotCorners with
            {
                DwellMs = Clamp(HotCorners.DwellMs, 0, 2000, "HotCorners.DwellMs"),
                AreaDip = Clamp(HotCorners.AreaDip, 1, 40, "HotCorners.AreaDip"),
            },
            ExcludedProcesses = ExcludedProcesses
                .Select(p => p.Trim())
                .Select(p => p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? p[..^4] : p)
                .Where(p => p.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList(),
        };
        return (config, problems);
    }

    public bool IsExcluded(string processName)
        => ExcludedProcesses.Any(p => string.Equals(p, processName, StringComparison.OrdinalIgnoreCase));
}
