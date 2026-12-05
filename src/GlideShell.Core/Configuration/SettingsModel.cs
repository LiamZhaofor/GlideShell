using GlideShell.Core.Gestures;
using static GlideShell.Core.Localization.L;

namespace GlideShell.Core.Configuration;

/// <summary>设置窗口里可以配置的一个手势位置（几指、哪个方向）。</summary>
public readonly record struct GestureSlot(int Fingers, GestureAxis Axis, string Label)
{
    /// <summary>按当前界面语言显示的名字。</summary>
    public string Name => T(Label);
}

/// <summary>灵敏度预设：同时调整滑动阈值和各动作的行程（越灵敏，手指走得越短）。</summary>
public sealed record SensitivityPreset(string Label, double SlopMm, double OverviewTravelMm, double MmPerWindow, double DesktopTravelMm)
{
    /// <summary>按当前界面语言显示的名字（<see cref="Label"/> 是中文原文）。</summary>
    public string Name => T(Label);

    public static IReadOnlyList<SensitivityPreset> All { get; } =
    [
        new(N("高"), 1.5, 24, 18, 45),
        new(N("标准"), 2.0, 30, 22, 55),
        new(N("低"), 3.0, 38, 28, 68),
    ];

    public GlideShellConfig ApplyTo(GlideShellConfig c) => c with
    {
        Recognition = c.Recognition with { SlopMm = SlopMm, TapMaxMoveMm = Math.Min(c.Recognition.TapMaxMoveMm, SlopMm) },
        Overview = c.Overview with { TravelMm = OverviewTravelMm },
        Switcher = c.Switcher with { MmPerWindow = MmPerWindow },
        Desktops = c.Desktops with { TravelMm = DesktopTravelMm },
    };

    public bool Matches(GlideShellConfig c) => ApplyTo(c) == c;

    /// <summary>配置对应的预设；手改过、不属于任何预设时返回 null（「自定义」）。</summary>
    public static SensitivityPreset? Of(GlideShellConfig c) => All.FirstOrDefault(p => p.Matches(c));
}

/// <summary>
/// 设置窗口编辑的状态，与界面控件一一对应；和 <see cref="GlideShellConfig"/> 互相转换。
/// 窗口只改这个模型，保存时 <see cref="ApplyTo"/> 回配置——界面以外的字段（弹簧、5 指绑定等）原样保留。
/// </summary>
public sealed record SettingsModel
{
    /// <summary>界面里可配置的四个位置。5 指手势只能在配置文件里写。</summary>
    public static IReadOnlyList<GestureSlot> Slots { get; } =
    [
        new(3, GestureAxis.Vertical, N("三指上下滑")),
        new(3, GestureAxis.Horizontal, N("三指左右滑")),
        new(4, GestureAxis.Vertical, N("四指上下滑")),
        new(4, GestureAxis.Horizontal, N("四指左右滑")),
    ];

    /// <summary>与 <see cref="Slots"/> 同序。<see cref="GestureAction.None"/> = 留给系统。</summary>
    public required GestureAction[] Actions { get; init; }

    public bool ThreeFingerDrag { get; init; }
    public bool PauseInFullscreen { get; init; }
    public double SlopMm { get; init; }
    public double OverviewTravelMm { get; init; }
    public double MmPerWindow { get; init; }
    public double DesktopTravelMm { get; init; }
    public double BackdropDim { get; init; }
    public bool SharedThumbnails { get; init; }
    public double DragPixelsPerMm { get; init; }
    public double DragAcceleration { get; init; }
    public required IReadOnlyList<string> ExcludedProcesses { get; init; }
    public bool GroupByApp { get; init; }

    /// <summary>桌面条一直展开成缩略图（#15，有两个以上桌面时）。</summary>
    public bool ExpandDesktopBar { get; init; }
    public bool TrayApps { get; init; }
    public bool Search { get; init; }

    /// <summary>单独弹出搜索框的快捷键（<see cref="Hotkey"/> 的写法，空串 = 不用）。</summary>
    public string SearchHotkey { get; init; } = "";
    public IReadOnlyList<string> HiddenTrayApps { get; init; } = [];

    /// <summary>手动添加到搜索里的程序（文件完整路径）。</summary>
    public IReadOnlyList<string> SearchExtraApps { get; init; } = [];
    public bool AppWindows { get; init; }
    public bool TakeOverDesktopHotkeys { get; init; }

    /// <summary>显示桌面用系统的动画（等于点任务栏的「显示桌面」按钮）。</summary>
    public bool NativeShowDesktop { get; init; }

    public bool TakeOverAltTab { get; init; }

    public bool CheckUpdates { get; init; }

    /// <summary>发现新版本后在空闲时自动安装（默认关）。</summary>
    public bool AutoInstallUpdates { get; init; }

    public bool ThreeFingerTapMiddleClick { get; init; }
    public HotCornerAction[] HotCorners { get; init; } = new HotCornerAction[4]; // 左上、右上、左下、右下
    public double CardRadius { get; init; }
    public MouseDragButton MouseButton { get; init; }
    public double MouseSensitivity { get; init; }

    /// <summary>中键单击桌面做什么（#5）。</summary>
    public MouseTapAction MouseMiddleClick { get; init; }

    /// <summary>总览里关闭按钮的位置（#4）。</summary>
    public Overview.CloseButtonPlacement CloseButton { get; init; }

    /// <summary>总览里中键 / 右键点窗口卡片（#4）。</summary>
    public Overview.WindowClickAction OverviewMiddleClick { get; init; }
    public Overview.WindowClickAction OverviewRightClick { get; init; }

    public static IReadOnlyList<MouseTapAction> MouseTapChoices { get; } = [MouseTapAction.None, MouseTapAction.ShowDesktop];

    public static string MouseTapLabel(MouseTapAction a) => a switch
    {
        MouseTapAction.ShowDesktop => T("显示桌面"),
        _ => T("不接管（中键原来的功能）"),
    };

    public static IReadOnlyList<Overview.CloseButtonPlacement> CloseButtonChoices { get; } =
        [Overview.CloseButtonPlacement.Left, Overview.CloseButtonPlacement.Right, Overview.CloseButtonPlacement.Hidden];

    public static string CloseButtonLabel(Overview.CloseButtonPlacement p) => p switch
    {
        Overview.CloseButtonPlacement.Right => T("右上角"),
        Overview.CloseButtonPlacement.Hidden => T("不显示"),
        _ => T("左上角"),
    };

    public static IReadOnlyList<Overview.WindowClickAction> WindowClickChoices { get; } = [Overview.WindowClickAction.None, Overview.WindowClickAction.Close];

    public static string WindowClickLabel(Overview.WindowClickAction a) => a switch
    {
        Overview.WindowClickAction.Close => T("关闭窗口"),
        _ => T("不做什么"),
    };

    /// <summary>界面语言选项：<see cref="Localization.L.Auto"/>（跟随系统）、"zh-CN"、"en"。</summary>
    public string Language { get; init; } = Localization.L.Auto;

    public static IReadOnlyList<string> LanguageChoices { get; } = [Localization.L.Auto, "zh-CN", "en"];

    /// <summary>语言选项的名字，不翻译：「跟随系统」两种语言都写上，选错了语言也认得出来。</summary>
    public static string LanguageLabel(string language) => language switch
    {
        "zh-CN" => "简体中文",
        "en" => "English",
        _ => "跟随系统 / Follow system",
    };

    public static IReadOnlyList<MouseDragButton> MouseButtonChoices { get; } =
        [MouseDragButton.None, MouseDragButton.Back, MouseDragButton.Forward, MouseDragButton.Middle];

    public static string MouseButtonLabel(MouseDragButton b) => b switch
    {
        MouseDragButton.Back => T("侧键：后退"),
        MouseDragButton.Forward => T("侧键：前进"),
        MouseDragButton.Middle => T("中键（按下滚轮）"),
        _ => T("不使用"),
    };

    /// <summary>开机启动不在配置文件里（是注册表 Run 项），由宿主读写。</summary>
    public bool Autostart { get; init; }

    public static string ActionLabel(GestureAction action) => action switch
    {
        GestureAction.Overview => T("窗口总览"),
        GestureAction.SwitchWindows => T("切换窗口"),
        GestureAction.SwitchDesktops => T("切换虚拟桌面"),
        GestureAction.Drag => T("三指拖移"),
        GestureAction.ShowDesktop => T("显示桌面（上滑总览）"),
        _ => T("系统默认（不接管）"),
    };

    /// <summary>某个位置可选的动作。开启三指拖移后三指两个方向固定为拖移。</summary>
    public static string HotCornerLabel(HotCornerAction action) => action switch
    {
        HotCornerAction.Overview => T("窗口总览"),
        HotCornerAction.AppWindows => T("应用窗口"),
        HotCornerAction.ShowDesktop => T("显示桌面"),
        _ => T("无"),
    };

    public static IReadOnlyList<HotCornerAction> HotCornerChoices { get; } =
        [HotCornerAction.None, HotCornerAction.Overview, HotCornerAction.AppWindows, HotCornerAction.ShowDesktop];

    /// <summary>四个角的名字（按当前界面语言，每次现取）。</summary>
    public static IReadOnlyList<string> HotCornerNames => [T("左上角"), T("右上角"), T("左下角"), T("右下角")];

    public SettingsModel WithHotCorner(int corner, HotCornerAction action)
    {
        var corners = (HotCornerAction[])HotCorners.Clone();
        corners[corner] = action;
        return this with { HotCorners = corners };
    }

    public static IReadOnlyList<GestureAction> Choices(GestureSlot slot, bool threeFingerDrag)
    {
        if (threeFingerDrag && slot.Fingers == 3) return [GestureAction.Drag];
        return slot.Axis == GestureAxis.Vertical
            ? [GestureAction.None, GestureAction.Overview, GestureAction.ShowDesktop]
            : [GestureAction.None, GestureAction.Overview, GestureAction.SwitchWindows, GestureAction.SwitchDesktops];
    }

    public static SettingsModel FromConfig(GlideShellConfig c, bool autostart = false)
    {
        var map = c.EffectiveMap;
        return new SettingsModel
        {
            // 关掉了四指切桌面（Desktops.Enabled=false）时那一格实际归系统
            Actions = Slots.Select(s => map.Resolve(s.Fingers, s.Axis) is var a && a == GestureAction.SwitchDesktops && !c.Desktops.Enabled
                ? GestureAction.None : a).ToArray(),
            ThreeFingerDrag = c.ThreeFingerDrag,
            PauseInFullscreen = c.PauseInFullscreen,
            SlopMm = c.Recognition.SlopMm,
            OverviewTravelMm = c.Overview.TravelMm,
            MmPerWindow = c.Switcher.MmPerWindow,
            DesktopTravelMm = c.Desktops.TravelMm,
            BackdropDim = c.Overview.BackdropDim,
            SharedThumbnails = c.Overview.SharedThumbnails,
            DragPixelsPerMm = c.Drag.PixelsPerMm,
            DragAcceleration = c.Drag.Acceleration,
            ExcludedProcesses = [.. c.ExcludedProcesses],
            Autostart = autostart,
            GroupByApp = c.Overview.GroupByApp,
            ExpandDesktopBar = c.Overview.ExpandDesktopBar,
            TrayApps = c.Overview.TrayApps,
            Search = c.Overview.Search,
            SearchHotkey = c.Overview.SearchHotkey,
            HiddenTrayApps = [.. c.Overview.HiddenTrayApps],
            SearchExtraApps = [.. c.Overview.SearchExtraApps],
            AppWindows = c.Overview.AppWindows,
            TakeOverDesktopHotkeys = c.Desktops.TakeOverHotkeys,
            NativeShowDesktop = c.Desktops.NativeShowDesktop,
            TakeOverAltTab = c.Switcher.TakeOverAltTab,
            CheckUpdates = c.Updates.Check,
            AutoInstallUpdates = c.Updates.AutoInstall,
            ThreeFingerTapMiddleClick = c.ThreeFingerTapMiddleClick,
            HotCorners = [c.HotCorners.TopLeft, c.HotCorners.TopRight, c.HotCorners.BottomLeft, c.HotCorners.BottomRight],
            CardRadius = c.Overview.CardRadius,
            MouseButton = c.Mouse.Button,
            MouseSensitivity = c.Mouse.Sensitivity,
            MouseMiddleClick = c.Mouse.MiddleClick,
            CloseButton = c.Overview.CloseButton,
            OverviewMiddleClick = c.Overview.MiddleClick,
            OverviewRightClick = c.Overview.RightClick,
            Language = c.Language,
        };
    }

    public static GestureSlot SlotOf(int fingers, GestureAxis axis) => Slots[IndexOf(fingers, axis)];

    public GestureAction ActionAt(GestureSlot slot) => Actions[IndexOf(slot)];

    public SettingsModel WithAction(GestureSlot slot, GestureAction action)
    {
        var actions = (GestureAction[])Actions.Clone();
        actions[IndexOf(slot)] = action;
        return this with { Actions = actions };
    }

    /// <summary>
    /// 切换三指拖移（macOS 同款取舍）：开启时三指两个方向都给拖移，原来三指上下的总览挪到四指上下（替掉显示桌面）；
    /// 关闭时三指恢复为默认的总览 / 切换窗口，四指上下恢复为显示桌面。
    /// </summary>
    public SettingsModel WithThreeFingerDrag(bool on)
    {
        if (on == ThreeFingerDrag) return this;
        var actions = (GestureAction[])Actions.Clone();
        int v3 = IndexOf(3, GestureAxis.Vertical), h3 = IndexOf(3, GestureAxis.Horizontal), v4 = IndexOf(4, GestureAxis.Vertical);
        if (on)
        {
            // 四指上下默认是显示桌面（上滑也能打开总览）：让给总览
            if (actions[v3] == GestureAction.Overview && actions[v4] is GestureAction.None or GestureAction.ShowDesktop) actions[v4] = GestureAction.Overview;
            actions[v3] = actions[h3] = GestureAction.Drag;
        }
        else
        {
            actions[v3] = GestureAction.Overview;
            actions[h3] = GestureAction.SwitchWindows;
            if (actions[v4] == GestureAction.Overview) actions[v4] = GestureAction.ShowDesktop;
        }
        return this with { ThreeFingerDrag = on, Actions = actions };
    }

    public SettingsModel WithPreset(SensitivityPreset p) => this with
    {
        SlopMm = p.SlopMm,
        OverviewTravelMm = p.OverviewTravelMm,
        MmPerWindow = p.MmPerWindow,
        DesktopTravelMm = p.DesktopTravelMm,
    };

    /// <summary>当前数值对应的预设；不属于任何预设时返回 null。</summary>
    public SensitivityPreset? Preset => SensitivityPreset.All.FirstOrDefault(p =>
        p.SlopMm == SlopMm && p.OverviewTravelMm == OverviewTravelMm && p.MmPerWindow == MmPerWindow && p.DesktopTravelMm == DesktopTravelMm);

    /// <summary>恢复默认设置；排除的程序、手动添加到搜索的程序与开机启动属于用户数据，保留。</summary>
    public SettingsModel Defaults() => FromConfig(new GlideShellConfig(), Autostart) with { ExcludedProcesses = ExcludedProcesses, SearchExtraApps = SearchExtraApps };

    /// <summary>把界面状态写回配置（界面以外的字段保留），并做与加载时相同的范围修正。</summary>
    public (GlideShellConfig Config, IReadOnlyList<string> Problems) ApplyTo(GlideShellConfig c)
    {
        var bindings = Slots.Select((s, i) => new GestureBinding(s.Fingers, s.Axis, Actions[i]))
            .Where(b => b.Action != GestureAction.None)
            .Concat((c.Bindings ?? []).Where(b => b.Fingers > 4)) // 界面管不到的 5 指绑定原样保留
            .ToList();
        var defaults = ThreeFingerDrag ? GestureMap.WithThreeFingerDrag : GestureMap.Default;
        bool isDefault = bindings.Count == defaults.Bindings.Count && bindings.All(defaults.Bindings.Contains);

        var updated = c with
        {
            // 与默认映射一致时不写自定义映射，以后默认映射调整时自动跟上
            Bindings = isDefault ? null : bindings,
            ThreeFingerDrag = ThreeFingerDrag,
            ThreeFingerTapMiddleClick = ThreeFingerTapMiddleClick,
            PauseInFullscreen = PauseInFullscreen,
            Recognition = c.Recognition with { SlopMm = SlopMm, TapMaxMoveMm = Math.Min(c.Recognition.TapMaxMoveMm, SlopMm) },
            Overview = c.Overview with
            {
                TravelMm = OverviewTravelMm, BackdropDim = BackdropDim, SharedThumbnails = SharedThumbnails, GroupByApp = GroupByApp, AppWindows = AppWindows,
                ExpandDesktopBar = ExpandDesktopBar,
                CardRadius = CardRadius, TrayApps = TrayApps, Search = Search, SearchHotkey = SearchHotkey, HiddenTrayApps = [.. HiddenTrayApps], SearchExtraApps = [.. SearchExtraApps],
                CloseButton = CloseButton, MiddleClick = OverviewMiddleClick, RightClick = OverviewRightClick,
            },
            Mouse = c.Mouse with { Button = MouseButton, Sensitivity = MouseSensitivity, MiddleClick = MouseMiddleClick },
            Switcher = c.Switcher with { MmPerWindow = MmPerWindow, TakeOverAltTab = TakeOverAltTab },
            // 界面用「系统默认」表达不接管切桌面，旧的 Enabled 开关统一置为 true，免得两处说法不一致
            Desktops = c.Desktops with { TravelMm = DesktopTravelMm, Enabled = true, TakeOverHotkeys = TakeOverDesktopHotkeys, NativeShowDesktop = NativeShowDesktop },
            HotCorners = c.HotCorners with { TopLeft = HotCorners[0], TopRight = HotCorners[1], BottomLeft = HotCorners[2], BottomRight = HotCorners[3] },
            Drag = c.Drag with { PixelsPerMm = DragPixelsPerMm, Acceleration = DragAcceleration },
            ExcludedProcesses = [.. ExcludedProcesses],
            Updates = c.Updates with { Check = CheckUpdates, AutoInstall = AutoInstallUpdates },
            Language = Language,
        };
        return updated.Sanitize();
    }

    /// <summary>保存前的检查（例如同一个动作的映射冲突）；空列表表示可以保存。</summary>
    public IReadOnlyList<string> Validate()
        => new GestureMap(Slots.Select((s, i) => new GestureBinding(s.Fingers, s.Axis, Actions[i])).Where(b => b.Action != GestureAction.None).ToList())
            .Validate(ThreeFingerDrag);

    private static int IndexOf(GestureSlot slot) => IndexOf(slot.Fingers, slot.Axis);

    private static int IndexOf(int fingers, GestureAxis axis)
    {
        for (int i = 0; i < Slots.Count; i++)
            if (Slots[i].Fingers == fingers && Slots[i].Axis == axis) return i;
        throw new ArgumentOutOfRangeException(nameof(fingers), $"{fingers} 指 {axis} 不是可配置的位置");
    }
}
