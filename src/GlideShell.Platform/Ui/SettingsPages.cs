using GlideShell.Core.Configuration;
using GlideShell.Core.Geometry;
using GlideShell.Core.Gestures;
using GlideShell.Platform.Diagnostics;
using GlideShell.Platform.Native;
using GlideShell.Platform.Updates;
using GlideShell.Platform.Ui.Settings;
using Icons = GlideShell.Platform.Ui.Settings.FluentTheme.Icons;
using static GlideShell.Core.Localization.L;

namespace GlideShell.Platform.Ui;

/// <summary>设置窗口的各页内容：每页一个函数，用 <see cref="PageBuilder"/> 从上往下排。文字面向第一次用的人：说清楚做什么、在哪里用。</summary>
public sealed partial class SettingsWindow
{
    private const int PageCount = 7;

    private static string PageTitle(int page) => page switch
    {
        0 => T("首页"),
        1 => T("触摸板手势"),
        2 => T("总览与桌面"),
        3 => T("鼠标与触发角"),
        4 => T("排除的程序"),
        5 => T("诊断"),
        _ => T("关于"),
    };

    private static string PageIcon(int page) => page switch
    {
        0 => Icons.Home,
        1 => Icons.Touch,
        2 => Icons.TaskView,
        3 => Icons.Mouse,
        4 => Icons.Block,
        5 => Icons.Health,
        _ => Icons.Info,
    };

    private void BuildPage(PageBuilder b)
    {
        b.Title(PageTitle(_page));
        if (_problems.Count > 0) b.InfoBar(T("这些设置有冲突，暂时没有生效：") + string.Join("；", _problems));
        switch (_page)
        {
            case 0: HomePage(b); break;
            case 1: GesturesPage(b); break;
            case 2: OverviewPage(b); break;
            case 3: MousePage(b); break;
            case 4: ExcludedPage(b); break;
            case 5: DiagnosticsPage(b); break;
            default: AboutPage(b); break;
        }
    }

    // ---------- 首页 ----------

    private void HomePage(PageBuilder b)
    {
        b.Paragraph(T("GlideShell 让触摸板手势真正跟手：手指走多少，画面走多少；停住就停住，往回滑就倒退，松手才决定去留。下面是你现在的手势。"));
        b.Section(T("你的手势"));
        var tiles = new List<(int Fingers, bool Horizontal, string Title, string Sub)>();
        for (int i = 0; i < SettingsModel.Slots.Count; i++)
        {
            var slot = SettingsModel.Slots[i];
            tiles.Add((slot.Fingers, slot.Axis == GestureAxis.Horizontal, slot.Name, Describe(slot, _model.Actions[i])));
        }
        double s = b.S, gap = 8 * s, w = (b.Width - gap) / 2, h = 84 * s;
        for (int i = 0; i < tiles.Count; i++)
        {
            var (fingers, horizontal, title, sub) = tiles[i];
            double x = b.Left + (i % 2) * (w + gap), y = b.Y + (i / 2) * (h + gap);
            b.Items.Add(new Item(ItemKind.Card, $"tile{i}") { Rect = new RectD(x, y, w, h), Text = title, Sub = sub, Indent = 76 * s });
            b.Items.Add(new Item(ItemKind.Gesture, $"tileg{i}") { Rect = new RectD(x + 16 * s, y + (h - 48 * s) / 2, 64 * s, 48 * s), Fingers = fingers, Horizontal = horizontal });
        }
        b.Y += 2 * (h + gap);
        b.Card("homemouse", Icons.Mouse, T("鼠标"), _model.MouseButton == MouseDragButton.None
            ? T("没有开启按键手势")
            : _model.AppWindows
                ? F("按住{0}拖动：左右切换桌面，上拉总览，下拉应用窗口", ButtonName(_model.MouseButton))
                : F("按住{0}拖动：左右切换桌面，上拉总览", ButtonName(_model.MouseButton)),
            Button("goMouse", T("设置"), () => Page = 3), b.ButtonWidthDip(T("设置")));
        b.Gap(6);
        b.Paragraph(T("小提示：在窗口总览里点某个窗口下面的标题，可以只看这个程序的窗口；三指左右滑可以在窗口之间切换。"), "tip");

        b.Section(T("常用"));
        b.Card("autostart", Icons.Power, T("开机时启动"), T("登录 Windows 后自动在后台运行"),
            Toggle("autostartT", () => _model.Autostart, v => _model = _model with { Autostart = v }), 96);
        b.Card("fullscreen", Icons.Monitor, T("全屏时暂停"), T("游戏、视频、演示占满整个屏幕（全屏或无边框全屏）时不接管手势；窗口只是最大化时照常使用"),
            Toggle("fullscreenT", () => _model.PauseInFullscreen, v => _model = _model with { PauseInFullscreen = v }), 96);
        // 标题两种语言都写：选错了语言也找得到这里
        var languages = SettingsModel.LanguageChoices;
        b.Card("language", Icons.Language, "语言 / Language", T("设置窗口、托盘菜单和通知的语言。日志始终是中文"),
            new Item(ItemKind.Dropdown, "languageD")
            {
                Options = languages.Select(SettingsModel.LanguageLabel).ToList(),
                Index = () => Math.Max(0, languages.ToList().IndexOf(_model.Language)),
                SetIndex = k => _model = _model with { Language = languages[k] },
            }, 240);
    }

    // ---------- 触摸板手势 ----------

    private void GesturesPage(PageBuilder b)
    {
        b.Paragraph(T("每个手势可以交给 GlideShell，也可以选「系统默认」留给 Windows 原来的功能。"));
        if (!_env.DesktopsAvailable) b.InfoBar(T("这台电脑的系统版本不支持 GlideShell 切换虚拟桌面，四指左右滑仍由 Windows 处理。"));

        b.Section(T("手势"));
        for (int i = 0; i < SettingsModel.Slots.Count; i++)
        {
            var slot = SettingsModel.Slots[i];
            var choices = SettingsModel.Choices(slot, _model.ThreeFingerDrag);
            var labels = choices.Select(a => SettingsModel.ActionLabel(a) + (a == GestureAction.SwitchDesktops && !_env.DesktopsAvailable ? T("（不可用）") : "")).ToList();
            int index = i;
            var dropdown = new Item(ItemKind.Dropdown, $"slot{i}")
            {
                Options = labels, Enabled = choices.Count > 1,
                Index = () => IndexOf(choices, _model.Actions[index]),
                SetIndex = k => _model = _model.WithAction(slot, choices[k]),
            };
            var card = b.Card($"slotc{i}", "", slot.Name, Describe(slot, _model.Actions[i]), dropdown, 240, indentDip: 76);
            b.Items.Add(new Item(ItemKind.Gesture, $"slotg{i}")
            {
                Rect = new RectD(card.Rect.Left + 16 * b.S, card.Rect.CenterY - 24 * b.S, 64 * b.S, 48 * b.S), Fingers = slot.Fingers,
                Horizontal = slot.Axis == GestureAxis.Horizontal,
            });
        }
        b.Card("drag", Icons.Move, T("三指拖移"), T("三指滑动等于按住左键拖动（像 Mac 的三指拖移）。开启后三指只用来拖动，窗口总览改为四指上下滑。"),
            Toggle("dragT", () => _model.ThreeFingerDrag, v => _model = _model.WithThreeFingerDrag(v)), 96);
        b.Card("tap", Icons.Mouse, T("三指轻点 = 鼠标中键"), T("三指轻轻点一下等于按鼠标中键（在新标签页打开链接、关闭标签页）。开着时 Windows 自己的三指轻点暂停，不会点两次"),
            Toggle("tapT", () => _model.ThreeFingerTapMiddleClick, v => _model = _model with { ThreeFingerTapMiddleClick = v }), 96);
        // 捏拢 / 散开（#3）暂时不在界面里提供：真机上和三指上下滑分不干净，见 PinchConfig

        b.Section(T("灵敏度"));
        var presets = SensitivityPreset.All;
        b.Card("preset", Icons.Speed, T("手指要滑多远"),
            _model.Preset is null ? T("当前是自定义的数值（在下面「细调」里改过）。选一档可以恢复。") : T("越灵敏，滑得越短就能完成动作。不确定就选「标准」。"),
            new Item(ItemKind.Segmented, "presetS")
            {
                Options = presets.Select(p => p.Name).ToList(),
                Index = () => _model.Preset is { } p ? presets.ToList().IndexOf(p) : -1,
                SetIndex = k => _model = _model.WithPreset(presets[k]),
            }, 240);
        bool fine = _expanded.Contains("fine");
        b.Card("fine", Icons.Settings, T("细调"), T("分别调整各个手势要滑多远，以及三指拖移的指针速度"), expander: true, expanded: fine);
        if (fine)
        {
            SliderCard(b, "slop", T("起步距离"), T("手指移动多远才开始跟（越小越灵敏，太小容易误触）"), 1, 8, 0.5, v => $"{v:0.0} mm",
                () => _model.SlopMm, v => _model = _model with { SlopMm = v });
            SliderCard(b, "ovTravel", T("总览：滑满"), T("滑多远窗口总览完全展开"), 10, 60, 1, v => $"{v:0} mm",
                () => _model.OverviewTravelMm, v => _model = _model with { OverviewTravelMm = v });
            SliderCard(b, "perWindow", T("切换一个窗口"), T("三指左右滑多远切过一个窗口"), 10, 50, 1, v => $"{v:0} mm",
                () => _model.MmPerWindow, v => _model = _model with { MmPerWindow = v });
            SliderCard(b, "dtTravel", T("切换桌面：滑满"), T("四指左右滑多远整整切过一个桌面"), 20, 100, 1, v => $"{v:0} mm",
                () => _model.DesktopTravelMm, v => _model = _model with { DesktopTravelMm = v });
            SliderCard(b, "dragSpeed", T("拖移：指针速度"), T("三指拖移时，手指每移动 1 毫米指针走多远"), 4, 40, 1, v => $"{v:0} px/mm",
                () => _model.DragPixelsPerMm, v => _model = _model with { DragPixelsPerMm = v }, _model.ThreeFingerDrag);
            SliderCard(b, "dragAccel", T("拖移：加速"), T("手指滑得越快，指针走得越远"), 0, 2, 0.1, v => $"{v:0.0}",
                () => _model.DragAcceleration, v => _model = _model with { DragAcceleration = v }, _model.ThreeFingerDrag);
        }
    }

    // ---------- 总览与桌面 ----------

    private void OverviewPage(PageBuilder b)
    {
        b.Paragraph(T("窗口总览把所有窗口平铺开（像 Mac 的调度中心）：顶部是各个虚拟桌面，点窗口切过去，拖窗口到上面的桌面就移过去。"));
        b.Section(T("窗口总览"));
        b.Card("appWindows", Icons.Apps, T("只看当前程序的窗口"), T("没打开总览时，触摸板下滑或按住鼠标键往下拖：只平铺当前程序的窗口（像 Mac 的 App Exposé）。往上始终是所有窗口"),
            Toggle("appWindowsT", () => _model.AppWindows, v => _model = _model with { AppWindows = v }), 96);
        b.Card("groupByApp", Icons.ViewAll, T("同一程序的窗口排在一起"), T("默认按窗口原来的位置就近排"),
            Toggle("groupByAppT", () => _model.GroupByApp, v => _model = _model with { GroupByApp = v }), 96);
        b.Card("expandBar", Icons.TaskView, T("一直显示各桌面的缩略图"),
            T("顶部的桌面条一直展开，不用把指针移上去；窗口排在它下面。只有一个桌面时桌面条仍收在顶边，指针碰到顶边才出来"),
            Toggle("expandBarT", () => _model.ExpandDesktopBar, v => _model = _model with { ExpandDesktopBar = v }, _env.DesktopsAvailable), 96,
            enabled: _env.DesktopsAvailable);
        b.Card("trayApps", Icons.Apps, T("底部显示后台程序"), T("托盘里的程序排在总览底部：点一下等于单击托盘图标，右键弹出托盘菜单"),
            Toggle("trayAppsT", () => _model.TrayApps, v => _model = _model with { TrayApps = v }), 96);
        if (_env.TrayApps is { } trayApps)
        {
            bool pick = _expanded.Contains("trayPick");
            b.Card("trayPick", Icons.ViewAll, T("选择显示哪些程序"), T("关掉的程序不出现在总览底部（它的托盘图标照旧）"), expander: true, expanded: pick, enabled: _model.TrayApps);
            if (pick && _model.TrayApps) TrayAppList(b, trayApps);
            else _trayChoices = null; // 收起后下次展开重新列（托盘里的程序会变）
        }
        b.Card("search", Icons.Search, T("打字搜索程序"), T("总览里直接打字找程序并打开：拼音、首字母都行（wx 找到微信），Esc 回到窗口"),
            Toggle("searchT", () => _model.Search, v => _model = _model with { Search = v }), 96);
        b.Card("searchKey", Icons.Keyboard, T("打开搜索的快捷键"),
            T("在任何程序里按下就弹出搜索框（不进总览），再按一次收起；全屏的游戏、视频里不响应。点右边的框再按下新的组合键，Backspace 清除"),
            HotkeyBox("searchKeyB", () => _model.SearchHotkey, v => _model = _model with { SearchHotkey = v }, _model.Search), 168,
            enabled: _model.Search);
        bool appsOpen = _expanded.Contains("searchApps");
        int extra = _model.SearchExtraApps.Count;
        b.Card("searchApps", Icons.Apps, T("手动添加的程序"),
            extra == 0 ? T("开始菜单里没有的程序，添加到这里也能搜到、打开") : F("已添加 {0} 个。开始菜单里没有的程序，添加到这里也能搜到、打开", extra),
            expander: true, expanded: appsOpen, enabled: _model.Search);
        if (appsOpen && _model.Search) SearchAppList(b);
        SliderCard(b, "dim", T("背景变暗"), T("总览展开后桌面背景暗多少"), 0, 1, 0.05, v => $"{v * 100:0}%",
            () => _model.BackdropDim, v => _model = _model with { BackdropDim = v }, icon: Icons.Color);
        SliderCard(b, "corner", T("窗口圆角"), T("窗口在总览、切换条里变成卡片时的圆角，大小卡片一样圆。0 = 直角"), 0, 32, 1, v => v == 0 ? T("直角") : $"{v:0}",
            () => _model.CardRadius, v => _model = _model with { CardRadius = v }, icon: Icons.Desktop);
        var closeChoices = SettingsModel.CloseButtonChoices;
        b.Card("closeButton", Icons.Unavailable, T("关闭按钮"), T("指针停在窗口上时显示的「×」放在哪个角。选「不显示」时，顶部桌面名旁边删桌面的「×」也不显示"),
            new Item(ItemKind.Dropdown, "closeButtonD")
            {
                Options = closeChoices.Select(SettingsModel.CloseButtonLabel).ToList(),
                Index = () => IndexOf(closeChoices, _model.CloseButton),
                SetIndex = k => _model = _model with { CloseButton = closeChoices[k] },
            }, 240);
        var clickChoices = SettingsModel.WindowClickChoices;
        var clickLabels = clickChoices.Select(SettingsModel.WindowClickLabel).ToList();
        b.Card("ovMiddle", Icons.Mouse, T("中键点窗口"), T("在总览里用鼠标中键点窗口（和浏览器里中键关标签页一样）。选「关闭窗口」时，中键点顶部的桌面会删除那个桌面，窗口并入旁边的桌面"),
            new Item(ItemKind.Dropdown, "ovMiddleD")
            {
                Options = clickLabels,
                Index = () => IndexOf(clickChoices, _model.OverviewMiddleClick),
                SetIndex = k => _model = _model with { OverviewMiddleClick = clickChoices[k] },
            }, 240);
        b.Card("ovRight", Icons.Mouse, T("右键点窗口"), T("在总览里用鼠标右键点窗口（后台程序栏上的右键照常弹托盘菜单）。选「关闭窗口」时，右键点顶部的桌面也会删除它"),
            new Item(ItemKind.Dropdown, "ovRightD")
            {
                Options = clickLabels,
                Index = () => IndexOf(clickChoices, _model.OverviewRightClick),
                SetIndex = k => _model = _model with { OverviewRightClick = clickChoices[k] },
            }, 240);

        b.Section(T("键盘"));
        b.Card("altTab", Icons.Keyboard, T("Alt+Tab 用切换条"), T("按住 Alt、每按一次 Tab 选下一个窗口，松开 Alt 切过去；快速按一下直接回到上一个窗口"),
            Toggle("altTabT", () => _model.TakeOverAltTab, v => _model = _model with { TakeOverAltTab = v }), 96);
        b.Card("desktopKeys", Icons.Keyboard, T("键盘切换桌面也跟手"), T("Ctrl+Win+←/→ 用 GlideShell 的切换动画；总览开着时改为在总览里翻页"),
            Toggle("desktopKeysT", () => _model.TakeOverDesktopHotkeys, v => _model = _model with { TakeOverDesktopHotkeys = v }, _env.DesktopsAvailable), 96,
            enabled: _env.DesktopsAvailable);
        b.Card("nativeDesktop", Icons.Desktop, T("显示桌面用系统的动画"),
            T("四指下滑显示桌面、触发角显示桌面时，按 Windows 自己的方式收起窗口（等于点任务栏最右边的按钮）；关掉则窗口跟着手指滑出屏幕"),
            Toggle("nativeDesktopT", () => _model.NativeShowDesktop, v => _model = _model with { NativeShowDesktop = v }), 96);

        bool adv = _expanded.Contains("ovAdv");
        b.Card("ovAdv", Icons.Settings, T("高级"), T("出现画面问题时才需要改"), expander: true, expanded: adv);
        if (adv)
            b.Card("shared", "", T("共享缩略图"), T("高刷新率屏幕上更流畅、能画出与系统一致的窗口阴影。总览或切换时画面异常可以关掉试试"),
                Toggle("sharedT", () => _model.SharedThumbnails, v => _model = _model with { SharedThumbnails = v }), 96);
    }

    // ---------- 鼠标与触发角 ----------

    private void MousePage(PageBuilder b)
    {
        b.Section(T("按住鼠标键拖动"));
        b.Paragraph(_model.AppWindows
            ? T("像 Mac Mouse Fix 一样：按住一个鼠标键拖动，左右切换桌面（桌面跟着指针走），上拉打开总览，下拉只看当前程序的窗口。只点一下仍是这个键原来的功能。")
            : T("像 Mac Mouse Fix 一样：按住一个鼠标键拖动，左右切换桌面（桌面跟着指针走），上拉打开总览。只点一下仍是这个键原来的功能。"));
        var buttons = SettingsModel.MouseButtonChoices;
        b.Card("mouseButton", Icons.Mouse, T("按住的键"), T("侧键一般在鼠标左侧拇指的位置。开着时移动鼠标会占一点 CPU（回报率越高越多），不用就选「不使用」"),
            new Item(ItemKind.Dropdown, "mouseButtonD")
            {
                Options = buttons.Select(SettingsModel.MouseButtonLabel).ToList(),
                Index = () => IndexOf(buttons, _model.MouseButton),
                SetIndex = k => _model = _model with { MouseButton = buttons[k] },
            }, 240);
        SliderCard(b, "mouseSens", T("灵敏度"), T("1.0× 时拖过一个屏幕宽切过一个桌面"), 0.5, 2, 0.1, v => $"{v:0.0}×",
            () => _model.MouseSensitivity, v => _model = _model with { MouseSensitivity = v }, _model.MouseButton != MouseDragButton.None, Icons.Speed);

        b.Section(T("单击"));
        var tapChoices = SettingsModel.MouseTapChoices;
        b.Card("mouseMiddle", Icons.Desktop, T("中键点桌面"), T("在桌面（壁纸）上点一下中键做什么（像 Mac 的「点按墙纸显示桌面」）。点在别的程序上，中键照常"),
            new Item(ItemKind.Dropdown, "mouseMiddleD")
            {
                Options = tapChoices.Select(SettingsModel.MouseTapLabel).ToList(),
                Index = () => IndexOf(tapChoices, _model.MouseMiddleClick),
                SetIndex = k => _model = _model with { MouseMiddleClick = tapChoices[k] },
            }, 240);

        b.Section(T("触发角"));
        b.Paragraph(T("指针移到屏幕的某个角上停一下就触发。点下面屏幕四个角上的按钮来设置。暂停、全屏或排除的程序在前台时不触发。"));
        double s = b.S, w = Math.Min(b.Width, 520 * s), h = 300 * s;
        var screen = new RectD(b.Left + (b.Width - w) / 2, b.Y, w, h);
        b.Items.Add(new Item(ItemKind.Screen, "screen") { Rect = screen });
        var display = ItemPainter.ScreenArea(screen, s);
        var inner = new RectD(display.Left, display.Top, display.Width, display.Height - 14 * s); // 任务栏上面
        var actions = SettingsModel.HotCornerChoices;
        var labels = actions.Select(SettingsModel.HotCornerLabel).ToList();
        double cw = Math.Min(170 * s, inner.Width / 2 - 16 * s), ch = 30 * s, m = 10 * s;
        for (int c = 0; c < 4; c++)
        {
            int corner = c;
            double x = c % 2 == 0 ? inner.Left + m : inner.Right - m - cw, y = c < 2 ? inner.Top + m : inner.Bottom - m - ch;
            b.Items.Add(new Item(ItemKind.Corner, $"corner{c}")
            {
                Rect = new RectD(x, y, cw, ch), Text = SettingsModel.HotCornerNames[c], Options = labels,
                Index = () => IndexOf(actions, _model.HotCorners[corner]),
                SetIndex = k => _model = _model.WithHotCorner(corner, actions[k]),
            });
        }
        b.Y += h + 8 * s;
    }

    // ---------- 排除的程序 ----------

    private void ExcludedPage(PageBuilder b)
    {
        b.Paragraph(T("这些程序在前台时，GlideShell 不接管手势，交给 Windows 处理。适合远程桌面、虚拟机、自己处理手势的游戏或绘图软件。"));
        b.Card("fullscreen2", Icons.Monitor, T("全屏时暂停"), T("游戏、视频、演示占满整个屏幕（全屏或无边框全屏）时不接管手势；窗口只是最大化时照常使用"),
            Toggle("fullscreen2T", () => _model.PauseInFullscreen, v => _model = _model with { PauseInFullscreen = v }), 96);

        b.Section(T("排除的程序"));
        if (_model.ExcludedProcesses.Count == 0) b.Paragraph(T("还没有排除任何程序。"), "empty");
        foreach (string app in _model.ExcludedProcesses)
        {
            string name = app;
            b.Card($"ex:{app}", Icons.Apps, app, "", Button($"exRemove:{app}", T("移除"), () =>
            {
                _model = _model with { ExcludedProcesses = _model.ExcludedProcesses.Where(a => !a.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList() };
                Changed();
            }, Icons.Delete), b.ButtonWidthDip(T("移除"), icon: true));
        }

        b.Section(T("添加"));
        b.Card("addRunning", Icons.Add, T("从正在运行的程序里选"), T("列出现在开着窗口的程序"), Button("addRunningB", T("选择…"), PickRunning), b.ButtonWidthDip(T("选择…")));
        // 手动输入：自己画的输入框 + 「添加」按钮
        double s = b.S, editW = 220, buttonW = b.ButtonWidthDip(T("添加"));
        var box = new Item(ItemKind.EditBox, "editBox") { Text = T("例如 mstsc") };
        var card = b.Card("addManual", Icons.Document, T("输入进程名"), T("不带 .exe，例如远程桌面是 mstsc"), box, editW + 8 + buttonW);
        var area = box.Rect;
        box.Rect = new RectD(area.Left, area.Top, editW * s, area.Height);
        b.Items.Add(new Item(ItemKind.AccentButton, "addManualB")
        {
            Rect = new RectD(area.Right - buttonW * s, area.Top, buttonW * s, area.Height), Text = T("添加"), Click = AddTyped,
        });
        _ = card;
    }

    private void PickRunning()
    {
        IReadOnlyList<string> running;
        try
        {
            running = _env.RunningApps();
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            running = [];
        }
        var candidates = running.Where(a => !_model.ExcludedProcesses.Contains(a, StringComparer.OrdinalIgnoreCase)).ToList();
        if (candidates.Count == 0) candidates = [T("（没有可添加的程序）")];
        var anchor = Find("addRunningB") is { } btn ? OnScreen(btn) : new RectD(0, 0, 0, 0);
        int k = ShowMenu(candidates, -1, anchor.Left, anchor.Bottom + 4 * S);
        if (k < 0 || running.Count == 0 || !running.Contains(candidates[k])) return;
        AddExcluded(candidates[k]);
    }

    private void AddExcluded(string name)
    {
        if (_model.ExcludedProcesses.Contains(name, StringComparer.OrdinalIgnoreCase)) return;
        _model = _model with { ExcludedProcesses = [.. _model.ExcludedProcesses, name] };
        Changed();
    }

    // ---------- 关于 ----------

    private void AboutPage(PageBuilder b)
    {
        b.Card("app", Icons.Touch, "GlideShell", (_env.Version.Length > 0 ? F("版本 {0} · ", _env.Version) : "") + T("让 Windows 触摸板手势真正跟手"));
        b.Card("autostart2", Icons.Power, T("开机时启动"), T("登录 Windows 后自动在后台运行"),
            Toggle("autostart2T", () => _model.Autostart, v => _model = _model with { Autostart = v }), 96);

        b.Section(T("更新"));
        b.Card("checkUpdates", Icons.Sync, T("自动检查更新"), T("每天向 GitHub 查一次有没有新版本，有的话在托盘通知。只查版本号，不发送其他数据；关掉后完全不联网"),
            Toggle("checkUpdatesT", () => _model.CheckUpdates, v => _model = _model with { CheckUpdates = v }), 96);
        b.Card("autoInstall", Icons.Download, T("自动安装更新"), T("发现新版本后，等电脑空闲（键盘鼠标两分钟没动、没有全屏程序）时在后台下载、校验并安装，完成后自动重新启动，设置会保留。需要先开启「自动检查更新」；用 winget 或装在 Program Files 的不适用"),
            Toggle("autoInstallT", () => _model.AutoInstallUpdates, v => _model = _model with { AutoInstallUpdates = v }), 96);
        if (_env.UpdateStatus is { } updateStatus && _env.CheckUpdates is { } check)
        {
            var st = updateStatus();
            var up = _env.UpgradeStatus?.Invoke();
            bool available = st.State == UpdateState.Available && st.Latest is not null;
            bool oneClick = available && _env.StartUpgrade is not null && st.Latest!.Package is not null;
            bool busy = up is { Busy: true };
            string label = busy ? T("升级中") : oneClick ? T("升级") : available ? T("下载") : st.State == UpdateState.Checking ? T("正在检查") : T("检查");
            var button = new Item(available ? ItemKind.AccentButton : ItemKind.Button, "updateB")
            {
                Text = label,
                Click = oneClick ? _env.StartUpgrade! : available ? _env.OpenUpdatePage ?? check : check,
                Enabled = st.State != UpdateState.Checking && !busy,
            };
            b.Card("updateNow", available ? Icons.Download : Icons.Info, available ? F("有新版本 {0}", st.Latest!.Version.ToString(3)) : T("检查更新"),
                UpdateText(st, up, oneClick), button, b.ButtonWidthDip(label));
            if (available && (oneClick || up is { Stage: UpgradeStage.Failed }) && _env.OpenUpdatePage is { } page)
                b.Card("updatePage", Icons.Document, T("更新说明"), T("在 GitHub 上看这一版改了什么，也可以从那里手动下载"), Button("updatePageB", T("打开"), page),
                    b.ButtonWidthDip(T("打开")));
        }

        b.Section(T("更多"));
        b.Card("config", Icons.Document, T("配置文件"), T("弹簧参数等不常用的选项在配置文件里，保存后立即生效"),
            Button("configB", T("打开"), _env.OpenConfigFile), b.ButtonWidthDip(T("打开")));
        if (_env.OpenLogs is { } logs)
            b.Card("logs", Icons.Folder, T("日志"), T("遇到问题时可以把日志发给开发者"), Button("logsB", T("打开"), logs), b.ButtonWidthDip(T("打开")));
        b.Card("defaults", Icons.Reset, T("恢复默认设置"), T("所有设置回到刚安装时的样子（排除的程序和开机启动保留）"),
            Button("defaultsB", T("恢复默认"), ResetDefaults), b.ButtonWidthDip(T("恢复默认")));
    }

    // ---------- 诊断 ----------

    private void DiagnosticsPage(PageBuilder b)
    {
        b.Paragraph(T("GlideShell 依赖几项系统能力（触摸板原始输入、虚拟桌面接口、共享缩略图等），这里逐项列出它们在你的电脑上是否正常。遇到问题时生成一份诊断报告贴到 GitHub Issue，就能看到你的机器上发生了什么。"));
        if (_env.CreateDiagnosticReport is { } report)
            b.Card("report", Icons.Document, T("生成诊断报告"),
                T("版本、系统、触摸板、显示器、下面的自检结果、配置和最近的日志。只保存在本机并复制到剪贴板，不会上传；贴出去之前可以先看一眼"),
                Button("reportB", T("生成"), report, accent: true), b.ButtonWidthDip(T("生成")));
        if (_env.OpenLogs is { } logs)
            b.Card("logs2", Icons.Folder, T("日志"), T("每次启动、手势、渲染统计都记在这里"), Button("logs2B", T("打开"), logs), b.ButtonWidthDip(T("打开")));

        b.Section(T("兼容自检"));
        var checks = _env.Compatibility?.Invoke() ?? [];
        for (int i = 0; i < checks.Count; i++)
        {
            var c = checks[i];
            string icon = c.Level switch
            {
                CheckLevel.Ok => Icons.Ok,
                CheckLevel.Warning => Icons.Warning,
                CheckLevel.Unavailable => Icons.Unavailable,
                _ => Icons.Info,
            };
            b.Card($"chk{i}", icon, c.Name, $"{c.LevelText} · {c.Detail}");
        }
    }

    private string UpdateText(UpdateStatus st, UpgradeStatus? up, bool oneClick)
    {
        string current = _env.Version.Length > 0 ? F("当前版本 {0}", _env.Version) : T("当前版本");
        if (st.State == UpdateState.Available && up is { } u && u.Stage != UpgradeStage.Idle)
            return u.Stage switch
            {
                UpgradeStage.Downloading => F("正在下载… {0:0}%", u.Progress * 100),
                UpgradeStage.Verifying => T("正在校验下载的文件…"),
                UpgradeStage.Installing => T("正在安装，GlideShell 马上会退出并自动重新启动…"),
                _ => F("升级失败：{0}。可以再试一次，或者打开更新说明手动下载", u.Error),
            };
        return st.State switch
        {
            UpdateState.Checking => T("正在向 GitHub 查询…"),
            UpdateState.UpToDate => F("{0}，已经是最新的（{1:HH:mm} 检查）", current, st.CheckedAt),
            UpdateState.Available when oneClick => F("{0}。点「升级」自动下载、校验并安装，GlideShell 会自动重新启动，设置会保留", current),
            UpdateState.Available when _env.UpgradeUnavailable is { } why => $"{current}。{why}",
            UpdateState.Available => F("{0}。点「下载」打开下载页面，下载后双击 Install.cmd 即可升级，设置会保留", current),
            UpdateState.Failed => F("检查失败：{0}", st.Error),
            _ => F("{0}，还没有检查过", current),
        };
    }

    private void ResetDefaults()
    {
        int r = User32.MessageBoxW(Handle, T("所有设置都会回到刚安装时的样子（排除的程序和开机启动保留）。继续吗？"), T("恢复默认设置"),
            0x00000004 /* MB_YESNO */ | 0x00000030 /* MB_ICONWARNING */);
        if (r != 6 /* IDYES */) return;
        _model = _model.Defaults();
        _anim.Clear();
        Changed();
    }

    // ---------- 小工具 ----------

    private void SliderCard(PageBuilder b, string key, string title, string sub, double min, double max, double step, Func<double, string> format,
        Func<double> get, Action<double> set, bool enabled = true, string icon = "")
        => b.Card(key, icon, title, sub, new Item(ItemKind.Slider, key + "S")
        {
            Min = min, Max = max, Step = step, Format = format, Value = get, SetValue = set, Enabled = enabled,
        }, 300, enabled: enabled);

    private IReadOnlyList<Shell.TrayAppChoice>? _trayChoices; // 展开「选择显示哪些程序」时列一次（要给资源管理器发消息），收起后下次再列

    /// <summary>托盘里的每个程序一行开关（关 = 不出现在后台程序栏）；已经关掉、但此刻没在运行的也列出来，好再打开。</summary>
    /// <summary>「手动添加的程序」展开后：每个程序一行（名字、路径、移除），最后一行「浏览…」添加。</summary>
    private void SearchAppList(PageBuilder b)
    {
        foreach (string path in _model.SearchExtraApps)
        {
            string p = path;
            b.Card("sa:" + p, "", Shell.AppLauncher.DisplayName(p), File.Exists(p) ? p : F("{0}（找不到这个文件）", p),
                Button("saRemove:" + p, T("移除"), () =>
                {
                    _model = _model with { SearchExtraApps = _model.SearchExtraApps.Where(x => !x.Equals(p, StringComparison.OrdinalIgnoreCase)).ToList() };
                    Changed();
                }, Icons.Delete), b.ButtonWidthDip(T("移除"), icon: true));
        }
        b.Card("saAdd", "", T("添加程序"), T("选一个 exe、快捷方式或脚本"), Button("saAddB", T("浏览…"), AddSearchApp, Icons.Add), b.ButtonWidthDip(T("浏览…"), icon: true));
    }

    private void AddSearchApp()
    {
        string? path = OpenFileDialog.PickProgram(Handle, T("选择要添加到搜索的程序"), T("程序"), T("所有文件"));
        if (path is null || _model.SearchExtraApps.Contains(path, StringComparer.OrdinalIgnoreCase)) return;
        _model = _model with { SearchExtraApps = [.. _model.SearchExtraApps, path] };
        Changed();
    }

    private void TrayAppList(PageBuilder b, Func<IReadOnlyList<Shell.TrayAppChoice>> list)
    {
        try
        {
            _trayChoices ??= list();
        }
        catch (Exception)
        {
            _trayChoices = [];
        }
        if (_trayChoices.Count == 0)
        {
            b.Card("trayNone", "", T("托盘里现在没有程序"), "");
            return;
        }
        foreach (var app in _trayChoices)
        {
            string exe = app.Exe;
            b.Card("tray:" + exe, "", app.Name, Path.GetFileName(exe) + (app.Running ? "" : T("（没在运行）")),
                Toggle("trayT:" + exe, () => !_model.HiddenTrayApps.Contains(exe, StringComparer.OrdinalIgnoreCase),
                    v => _model = _model with
                    {
                        HiddenTrayApps = v
                            ? _model.HiddenTrayApps.Where(e => !string.Equals(e, exe, StringComparison.OrdinalIgnoreCase)).ToList()
                            : [.. _model.HiddenTrayApps, exe],
                    }), 96);
        }
    }

    private static Item Toggle(string key, Func<bool> get, Action<bool> set, bool enabled = true)
        => new(ItemKind.Toggle, key) { On = get, SetOn = set, Enabled = enabled };

    private static Item Button(string key, string text, Action click, string icon = "", bool accent = false)
        => new(accent ? ItemKind.AccentButton : ItemKind.Button, key) { Text = text, Click = click, Icon = icon };

    private static string ButtonName(MouseDragButton b) => b switch
    {
        MouseDragButton.Back => T("侧键「后退」"),
        MouseDragButton.Forward => T("侧键「前进」"),
        MouseDragButton.Middle => T("中键"),
        _ => "",
    };

    /// <summary>某个手势位置绑定的动作做什么（一句话，给第一次用的人看）。</summary>
    private string Describe(GestureSlot slot, GestureAction action) => action switch
    {
        GestureAction.Overview when slot.Axis == GestureAxis.Vertical => _model.AppWindows
            ? T("上滑：窗口总览；下滑：只看当前程序的窗口")
            : T("上滑：窗口总览"),
        GestureAction.Overview => T("左右滑：窗口总览"),
        GestureAction.SwitchWindows => T("左右滑：在窗口之间切换，松手切过去"),
        GestureAction.SwitchDesktops => _env.DesktopsAvailable ? T("左右滑：切换虚拟桌面，桌面跟着手指走") : T("切换虚拟桌面（这台电脑不支持，仍由 Windows 处理）"),
        GestureAction.ShowDesktop => T("下滑：显示桌面；上滑：把窗口拉回来（桌面没显示时打开总览）"),
        GestureAction.Drag => T("滑动：按住左键拖动"),
        _ => T("交给 Windows 原来的手势"),
    };

    private static int IndexOf<T>(IReadOnlyList<T> list, T a) where T : struct, Enum
    {
        for (int i = 0; i < list.Count; i++)
            if (EqualityComparer<T>.Default.Equals(list[i], a)) return i;
        return -1;
    }
}
