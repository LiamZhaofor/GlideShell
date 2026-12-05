using GlideShell.Core.Geometry;
using GlideShell.Core.Overview;
using GlideShell.Platform.Native;
using GlideShell.Platform.Shell;
using GlideShell.Platform.Ui;
using GlideShell.Platform.VirtualDesktops;

namespace GlideShell.Platform.Overview;

/// <summary>
/// 一块显示器的总览覆盖层：非分层（不用 WS_EX_LAYERED，避免整窗混合的开销）、置顶、永不激活
/// （WS_EX_NOACTIVATE + MA_NOACTIVATE：点击不抢焦点，键盘由低级钩子处理）。只覆盖工作区，任务栏保持可见。
/// 窗口自身只画黑底、标题、悬停框与桌面条的桌面名（偶尔重绘）；每帧变化的内容全部是 DWM 缩略图，由渲染线程更新。
/// 共享缩略图模式下合成树分两支：下面是窗口（<see cref="Layer"/>），上面是桌面条（<see cref="DesktopBarView"/>），
/// 放大进入别的桌面时那个桌面的缩略图要盖住全部窗口。
/// 总览里可以翻页（每个桌面一页窗口）：打开时所在桌面的那一页就是 <see cref="Layer"/>（带壁纸，壁纸不动），
/// 其余桌面各一层不带壁纸的缩略图；翻页时各页窗口的矩形整体横向平移。
/// 拖动窗口时它的缩略图分组临时挂到最上面一支（在桌面条上面，拖到桌面条上时不被缩略图挡住），放下落定后放回原来的层次。
/// </summary>
internal sealed unsafe partial class OverlayWindow : NativeWindow
{
    private readonly Action<OverlayWindow, OverlayMouse, double, double> _onMouse;
    private bool _releasingCapture;
    private OverlayComposition? _dragRoot; // 最上面：拖动中的窗口
    private nint _lifted; // 挂在 _dragRoot 下的分组视觉
    private nint _closeVisual; // 关闭按钮（挂在 _dragRoot 下，按需创建）
    private RectD? _closeButton; // 正在显示的关闭按钮（屏幕坐标）
    private volatile IThumbnailLayer _layer;
    private OverlayComposition? _composition; // 共享缩略图视觉模式下才创建
    private OverlayComposition? _content; // 其下：窗口缩略图
    private OverlayComposition? _decorRoot; // 窗口上面：标题、图标、悬停框、关闭按钮（合成层里画，可逐帧动画）
    private WindowDecor? _decor; // 有 Direct2D 与 D3D11 时才有；否则标题等用 GDI 画
    private OverlayComposition? _barRoot; // 其下：桌面条（在窗口上面）
    private OverlayComposition? _barGlassRoot; // 桌面条上面：桌面名底下的毛玻璃
    private OverlayComposition? _barDecorRoot; // 再上面：桌面名、高亮、「×」「+」
    private BarDecor? _barDecor;
    private OverlayComposition? _dockGlassRoot; // 桌面条上面：后台程序栏底下的毛玻璃
    private OverlayComposition? _dockRoot; // 再上面：后台程序栏（图标、名字、高亮、提示）
    private DockDecor? _dockDecor;
    private OverlayComposition? _searchGlassRoot; // 后台程序栏上面：搜索面板的暗幕与毛玻璃
    private OverlayComposition? _searchRoot; // 再上面：搜索面板
    private SearchDecor? _searchDecor;
    // 从后台程序栏飞出来的窗口（挂在最上面一支）：有自己的弹簧，落定时与真实窗口重合。
    // 周期 0.42 秒、不回弹：约 0.32 秒走完 95%，与 macOS 打开窗口的速度相当（跟着总览收起的 0.35 秒略回弹的弹簧太快，0.5 秒又太慢）
    private static readonly GlideShell.Core.Motion.SpringParameters FlightSpring = new(0.42, 1.0);
    private volatile SharedThumbnailLayer? _flight;
    private RectD _flightFrom, _flightTo;
    private GlideShell.Core.Motion.SpringAnimation _flightAnim;
    private double _flightTravel; // 起点到终点四条边里移动最远的那条（像素）：剩下不到 1.5 像素就直接落定
    private readonly RectD[] _flightRect = new RectD[1];
    private readonly double[] _flightOpacity = new double[1], _flightActive = new double[1];
    // 总览里右键后台程序栏弹出的托盘菜单（挂在最上面一支）：真实菜单在覆盖层下面，这里画它的缩略图（淡入、阴影），
    // 淡入完再在覆盖层上开洞露出真实菜单（见 ShowMenu）
    private sealed record MenuLayer(SharedThumbnailLayer Layer, nint[] Windows, RectD[] Rects, long[] ShownUs, double[] Opacity, double[] Active, double RadiusPx);
    private volatile MenuLayer? _menu;
    private string _holes = ""; // 当前开的洞（比较用）
    private const double MenuFadeUs = 120_000;
    private SharedThumbnailBackend? _shared;
    private readonly DesktopBarView _bar = new();
    private DesktopState _desktops = DesktopState.Empty;
    private bool _barVisible;
    private bool _barExpanded;
    private DesktopBarHit _barHovered = DesktopBarHit.Nothing;
    private OverviewScene _scene = OverviewScene.Empty; // 当前页（标题、悬停框按它画）
    private IReadOnlyList<int> _members = [];
    private readonly Dictionary<Guid, SharedThumbnailLayer> _pageCache = []; // 非起始页的缩略图层，按桌面缓存、跨会话复用
    private volatile Pages? _pages; // 本次会话的各页（没有多页时为 null）

    /// <summary>本次会话的各页。下标 = 桌面下标；<see cref="Home"/> 那一页用 <see cref="Layer"/>，其余用 <see cref="Layers"/>。</summary>
    private sealed class Pages(int home, IThumbnailLayer?[] layers, OverviewScene[] scenes, IReadOnlyList<int>[] members, RectD[][] scratch)
    {
        public int Home { get; } = home;
        public IThumbnailLayer?[] Layers { get; } = layers;
        public OverviewScene[] Scenes { get; } = scenes;
        public IReadOnlyList<int>[] Members { get; } = members;
        public RectD[][] Scratch { get; } = scratch; // 渲染线程：平移后的矩形
        public volatile int Current = home;
    }
    private bool _labelsVisible;
    private int _hovered = -1;

    public OverlayWindow(MonitorInfo monitor, Action<OverlayWindow, OverlayMouse, double, double> onMouse)
    {
        Monitor = monitor;
        _onMouse = onMouse;
        _layer = ThumbnailLayer.Empty(monitor.WorkArea);
        var wa = monitor.WorkArea;
        Create("GlideShell.Overlay", User32.WS_POPUP,
            User32.WS_EX_TOPMOST | User32.WS_EX_TOOLWINDOW_U | User32.WS_EX_NOACTIVATE_U,
            (int)wa.Left, (int)wa.Top, (int)wa.Width, (int)wa.Height);
    }

    public MonitorInfo Monitor { get; }

    /// <summary>窗口卡片的圆角半径（窗口原尺寸下的 DIP，配置 overview.cornerRadius），随卡片缩放；悬停框、占位卡片跟着它。</summary>
    public double CornerRadiusDip { get; set; } = GlideShell.Core.Configuration.OverviewConfig.DefaultCardRadius;

    /// <summary>指针在某个窗口的标题行上（点它切换总览 / 应用窗口视图）：显示手形指针。</summary>
    public bool LabelHovered { get; set; }

    public IThumbnailLayer Layer => _layer;

    public bool IsShown { get; private set; }

    /// <summary>
    /// UI 线程：为本屏的窗口注册缩略图（不可见），尽量复用上一次的注册。
    /// <paramref name="shared"/> 非空时用共享缩略图视觉；那条路失败就退回经典缩略图并返回失败的 HRESULT（0 = 正常）。
    /// </summary>
    public int Prepare(OverviewScene scene, IReadOnlyList<int> members, SharedThumbnailBackend? shared, DecorResources? decor = null)
    {
        Unlift();
        _scene = scene;
        _members = members;
        _hovered = -1;
        _labelsVisible = false;
        var windows = members.Select(i => (i, (nint)scene.Windows[i].Id)).ToList();
        int sharedFailure = 0;
        IThumbnailLayer? next = null;
        if (shared is not null)
        {
            if (_layer is ThumbnailLayer classic)
            {
                classic.Unregister(); // 换后端：旧注册不能复用
                _layer = ThumbnailLayer.Empty(Monitor.WorkArea);
            }
            _composition ??= OverlayComposition.Create(shared, Handle, out sharedFailure);
            // 先建的分支在下面：窗口一支、桌面条一支
            if (_composition is not null) _content ??= _composition.CreateBranch(out sharedFailure);
            if (_content is not null) _decorRoot ??= _composition!.CreateBranch(out sharedFailure);
            if (_decorRoot is not null) _barRoot ??= _composition!.CreateBranch(out sharedFailure);
            if (_barRoot is not null) _barGlassRoot ??= _composition!.CreateBranch(out sharedFailure);
            if (_barGlassRoot is not null) _barDecorRoot ??= _composition!.CreateBranch(out sharedFailure);
            if (_barDecorRoot is not null) _dockGlassRoot ??= _composition!.CreateBranch(out sharedFailure);
            if (_dockGlassRoot is not null) _dockRoot ??= _composition!.CreateBranch(out sharedFailure);
            if (_dockRoot is not null) _searchGlassRoot ??= _composition!.CreateBranch(out sharedFailure);
            if (_searchGlassRoot is not null) _searchRoot ??= _composition!.CreateBranch(out sharedFailure);
            if (_searchRoot is not null) _dragRoot ??= _composition!.CreateBranch(out sharedFailure);
            if (_dragRoot is not null)
                next = SharedThumbnailLayer.Register(shared, _content!, Handle, Monitor.WorkArea, Monitor.DpiScale, windows, _layer as SharedThumbnailLayer, out sharedFailure);
            _shared = shared;
            if (next is null && sharedFailure == 0) sharedFailure = unchecked((int)0x80004005);
        }
        if (next is null)
        {
            if (_layer is SharedThumbnailLayer old)
            {
                old.Unregister();
                _layer = ThumbnailLayer.Empty(Monitor.WorkArea);
            }
            next = ThumbnailLayer.Register(Handle, Monitor.WorkArea, windows, _layer as ThumbnailLayer);
        }
        _layer = next;
        if (decor is not null && _decorRoot is not null && _layer is SharedThumbnailLayer) _decor ??= new WindowDecor(decor, _decorRoot, Monitor);
        if (_decor is not null) _decor.CloseButtonPlacement = _closePlacement;
        if (decor is not null && _barDecorRoot is not null && _layer is SharedThumbnailLayer) _barDecor ??= new BarDecor(decor, _barDecorRoot, _barGlassRoot!, Handle, Monitor);
        if (_barDecor is not null) _barDecor.RemoveShown = _closePlacement != CloseButtonPlacement.Hidden;
        if (decor is not null && _dockRoot is not null && _layer is SharedThumbnailLayer) _dockDecor ??= new DockDecor(decor, _dockRoot, _dockGlassRoot!, Handle, Monitor);
        if (decor is not null && _searchRoot is not null && _layer is SharedThumbnailLayer) _searchDecor ??= new SearchDecor(decor, _searchRoot, _searchGlassRoot!, Handle, Monitor);
        _searchDecor?.HideAll();
        Dock = null;
        DockHovered = false;
        _dockDecor?.HideAll();
        if (_layer is not SharedThumbnailLayer)
        {
            _decor?.HideAll();
            _barDecor?.HideAll();
        }
        PrepareDecor();
        User32.InvalidateRect(Handle, null, 1);
        return sharedFailure;
    }

    /// <summary>合成层装饰在用（共享缩略图模式下）：GDI 不再画标题、悬停框与占位卡片。</summary>
    private bool DecorActive => _decor is not null && _layer is SharedThumbnailLayer;

    /// <summary>能画后台程序栏（共享缩略图与合成层装饰都可用；经典缩略图模式下没有这一栏）。</summary>
    public bool DockAvailable => _dockDecor is not null && _layer is SharedThumbnailLayer;

    /// <summary>本次会话的后台程序栏几何（没有显示时为 null）。</summary>
    public TrayDockGeometry? Dock { get; private set; }

    /// <summary>指针在后台程序栏的某个程序上：显示手形指针。</summary>
    public bool DockHovered { get; set; }

    /// <summary>
    /// UI 线程：显示后台程序栏（<paramref name="geometry"/> 为 null 或没有程序时不显示）。
    /// <paramref name="apps"/> 与几何的前 <see cref="TrayDockGeometry.Count"/> 个对应。
    /// <paramref name="animateIn"/>：总览已经展开好了，栏用弹簧从任务栏后面升起；否则跟总览的展开进度走。
    /// </summary>
    public void PrepareDock(TrayDockGeometry? geometry, IReadOnlyList<TrayApp> apps, bool animateIn)
    {
        if (!DockAvailable) geometry = null;
        Dock = geometry is { Count: > 0 } ? geometry : null;
        DockHovered = false;
        _dockDecor?.Prepare(Dock, apps, animateIn);
    }

    /// <summary>
    /// UI 线程：栏里第 <paramref name="index"/> 个程序没了：它淡出、其余收拢（<paramref name="next"/> 是少了它之后的几何，
    /// <paramref name="apps"/> 是剩下的程序）。收拢不了（放不下而缩小过的栏）就直接重摆。
    /// </summary>
    public void RemoveDockApp(int index, TrayDockGeometry next, IReadOnlyList<TrayApp> apps)
    {
        if (Dock is null || _dockDecor is null) return;
        DockHovered = false;
        if (_dockDecor.RemoveAt(index, next)) Dock = next;
        else PrepareDock(next, apps, animateIn: false);
    }

    /// <summary>UI 线程：总览开着时撤走后台程序栏（立刻不再响应鼠标，画面沉回任务栏后面）。</summary>
    public void RetractDock()
    {
        Dock = null;
        DockHovered = false;
        _dockDecor?.Retract();
    }

    /// <summary>能画搜索面板（共享缩略图与合成层装饰都可用）。</summary>
    public bool SearchAvailable => _searchDecor is not null && _layer is SharedThumbnailLayer;

    /// <summary>UI 线程：显示 / 更新搜索面板（见 <see cref="SearchDecor.Show"/>）。</summary>
    public void ShowSearch(string query, IReadOnlyList<GlideShell.Core.Search.SearchResult> results, int selected,
        Func<GlideShell.Core.Search.SearchEntry, AppId?> iconOf) => _searchDecor?.Show(query, results, selected, iconOf);

    /// <summary>UI 线程：搜索结果里选中第 <paramref name="index"/> 行。</summary>
    public void SelectSearch(int index) => _searchDecor?.Select(index);

    /// <summary>UI 线程：收起搜索面板（淡出）。</summary>
    public void HideSearch() => _searchDecor?.Hide();

    /// <summary>UI 线程：指针下的搜索结果（-1 = 没有）。</summary>
    public int SearchHit(double x, double y) => _searchDecor?.HitTest(x, y) ?? -1;

    /// <summary>UI 线程：指针在搜索面板上。</summary>
    public bool SearchContains(double x, double y) => _searchDecor?.Contains(x, y) ?? false;

    /// <summary>UI 线程：后台程序栏里悬停 / 键盘选中的程序（-1 = 没有）。</summary>
    public void SetDockHover(int index) => _dockDecor?.SetHover(index);

    /// <summary>UI 线程：后台程序栏里正在打开的程序（图标弹跳，等它的窗口出来；-1 = 没有）。</summary>
    public void SetDockLaunching(int index) => _dockDecor?.SetLaunching(index);

    /// <summary>
    /// UI 线程：刚打开的窗口 <paramref name="hwnd"/> 从 <paramref name="from"/>（栏里它的图标处）飞到 <paramref name="to"/>（它的真实位置），
    /// 从 <paramref name="startUs"/> 起按自己的弹簧飞（与总览收起同时开始，比它慢一些）。与总览里的窗口同一套缩略图、阴影与圆角，
    /// 落定时与真实窗口重合，撤层无跳变。共享缩略图不可用时返回 false。
    /// </summary>
    public bool BeginFlight(nint hwnd, RectD from, RectD to, long startUs)
    {
        EndFlight();
        if (_dragRoot is null || _shared is null || _layer is not SharedThumbnailLayer) return false;
        var layer = SharedThumbnailLayer.Register(_shared, _dragRoot, Handle, Monitor.WorkArea, Monitor.DpiScale, [(0, hwnd)], null, out _, withWallpaper: false);
        if (layer is null) return false;
        _flightFrom = from;
        _flightTo = to;
        _flightAnim = new GlideShell.Core.Motion.SpringAnimation(FlightSpring, 0, 1, 0, startUs);
        _flightTravel = Math.Max(Math.Max(Math.Abs(to.Left - from.Left), Math.Abs(to.Top - from.Top)),
            Math.Max(Math.Abs(to.Right - from.Right), Math.Abs(to.Bottom - from.Bottom)));
        _flight = layer;
        return true;
    }

    /// <summary>有窗口正在从后台程序栏飞出来（还没落定）。</summary>
    public bool Flying => _flight is not null && FlightProgress(HostClockNow()).Progress < 1;

    private static long HostClockNow() => GlideShell.Platform.HostClock.NowUs();

    /// <summary>飞行进度（0 = 图标处，1 = 落定）：剩下的距离不到 1.5 像素就算落定（弹簧尾巴上看不出的蠕动不用等）。</summary>
    private (double Progress, bool Done) FlightProgress(long nowUs)
    {
        var (value, _, settled) = _flightAnim.Sample(nowUs);
        double s = Math.Clamp(value, 0, 1);
        if (settled || (1 - s) * _flightTravel < 1.5) return (1, true);
        return (s, false);
    }

    /// <summary>锁外调用：按 <paramref name="nowUs"/> 摆放飞行中的窗口（不提交）。返回 HRESULT。</summary>
    private int ApplyFlight(SharedThumbnailLayer flight, long nowUs, double radius)
    {
        // 从图标长成真实窗口：开头几帧很小、淡入；圆角从卡片的过渡到窗口自己的；活动阴影逐渐加上（它会是前台窗口）
        double s = FlightProgress(nowUs).Progress;
        _flightRect[0] = RectD.Lerp(_flightFrom, _flightTo, s);
        _flightOpacity[0] = Math.Clamp(s * 4, 0, 1);
        _flightActive[0] = s;
        return flight.Apply(_flightRect, _flightOpacity, _flightActive, 0, commit: false, 1 - s, radius);
    }

    /// <summary>
    /// UI 线程：总览已经收起、渲染线程不再画了，飞行还没落定时由这里接着画一帧并提交。返回是否已经落定。
    /// </summary>
    public bool StepFlight(long nowUs)
    {
        if (_flight is not { } flight || _shared is not { } backend) return true;
        ApplyFlight(flight, nowUs, CornerRadiusDip * Monitor.DpiScale);
        backend.Commit();
        return FlightProgress(nowUs).Done;
    }

    /// <summary>UI 线程：撤掉飞行中的窗口（撤层后）。</summary>
    public void EndFlight()
    {
        var flight = _flight;
        _flight = null;
        flight?.Unregister();
    }

    /// <summary>
    /// UI 线程：显示总览里弹出的托盘菜单。<paramref name="popups"/> 是各级菜单窗口（打开顺序，后开的在上面）与它们此刻的位置、弹出时刻；
    /// <paramref name="holes"/> 为 true 的在覆盖层上开洞（真实菜单露出来、鼠标点得到）。空列表 = 撤掉。
    /// 菜单窗口集合变了才重新注册缩略图，位置变了只更新矩形。
    /// </summary>
    public void ShowMenu(IReadOnlyList<(nint Window, RectD Rect, long ShownUs, bool Hole)> popups, double radiusPx)
    {
        var old = _menu;
        if (popups.Count == 0 || _dragRoot is null || _shared is null || _layer is not SharedThumbnailLayer)
        {
            _menu = null;
            old?.Layer.Unregister();
            SetHoles(popups.Where(p => p.Hole).Select(p => p.Rect).ToList(), radiusPx);
            return;
        }
        var windows = popups.Select(p => p.Window).ToArray();
        var layer = old is not null && old.Windows.SequenceEqual(windows) ? old.Layer : null;
        if (layer is null)
        {
            // 列表第一个在最上层：后开的子菜单在上面
            var order = windows.Select((h, i) => (i, h)).Reverse().ToList();
            layer = SharedThumbnailLayer.Register(_shared, _dragRoot, Handle, Monitor.WorkArea, Monitor.DpiScale, order, null, out _, withWallpaper: false);
        }
        if (old is not null && old.Layer != layer) old.Layer.Unregister();
        _menu = layer is null ? null : new MenuLayer(layer, windows, popups.Select(p => p.Rect).ToArray(), popups.Select(p => p.ShownUs).ToArray(),
            new double[windows.Length], new double[windows.Length], radiusPx);
        SetHoles(popups.Where(p => p.Hole).Select(p => p.Rect).ToList(), radiusPx);
    }

    /// <summary>锁外（渲染线程）：摆放托盘菜单的缩略图（不提交）。</summary>
    private int ApplyMenu(MenuLayer menu, long nowUs)
    {
        for (int i = 0; i < menu.Windows.Length; i++)
        {
            double t = Math.Clamp((nowUs - menu.ShownUs[i]) / MenuFadeUs, 0, 1);
            menu.Opacity[i] = 1 - (1 - t) * (1 - t);
        }
        return menu.Layer.Apply(menu.Rects, menu.Opacity, menu.Active, 0, commit: false, menu.RadiusPx > 0 ? 1 : -1, menu.RadiusPx);
    }

    /// <summary>
    /// 在覆盖层上给 <paramref name="rects"/>（屏幕坐标）开洞：窗口区域减去这些（圆角）矩形，洞里看到、点到的是下面的真实窗口。空列表 = 还原。
    /// </summary>
    private void SetHoles(List<RectD> rects, double radiusPx)
    {
        var wa = Monitor.WorkArea;
        string key = string.Join(";", rects.Select(r => $"{r.Left:F0},{r.Top:F0},{r.Width:F0},{r.Height:F0}"));
        if (key == _holes) return;
        _holes = key;
        if (rects.Count == 0)
        {
            SetWindowRgn(Handle, 0, 1);
            return;
        }
        nint region = CreateRectRgn(0, 0, (int)Math.Ceiling(wa.Width), (int)Math.Ceiling(wa.Height));
        int d = (int)Math.Round(radiusPx * 2);
        foreach (var r in rects)
        {
            int l = (int)Math.Round(r.Left - wa.Left), t = (int)Math.Round(r.Top - wa.Top), rr = (int)Math.Round(r.Right - wa.Left), b = (int)Math.Round(r.Bottom - wa.Top);
            nint hole = d > 0 ? CreateRoundRectRgn(l, t, rr + 1, b + 1, d, d) : CreateRectRgn(l, t, rr, b);
            CombineRgn(region, region, hole, 4 /* RGN_DIFF */);
            Gdi32.DeleteObject(hole);
        }
        if (SetWindowRgn(Handle, region, 1) == 0) Gdi32.DeleteObject(region); // 成功后区域归系统
    }

    [System.Runtime.InteropServices.LibraryImport("user32.dll")]
    private static partial int SetWindowRgn(nint hwnd, nint region, int redraw);

    [System.Runtime.InteropServices.LibraryImport("gdi32.dll")]
    private static partial nint CreateRectRgn(int left, int top, int right, int bottom);

    [System.Runtime.InteropServices.LibraryImport("gdi32.dll")]
    private static partial nint CreateRoundRectRgn(int left, int top, int right, int bottom, int widthEllipse, int heightEllipse);

    [System.Runtime.InteropServices.LibraryImport("gdi32.dll")]
    private static partial int CombineRgn(nint dest, nint src1, nint src2, int mode);

    /// <summary>桌面条的文字与装饰在合成层里画（共享缩略图模式下）。</summary>
    private bool BarDecorActive => _barDecor is not null && _layer is SharedThumbnailLayer && _bar.HasThumbnails;

    /// <summary>按本次会话的各页（没有多页时只有当前一页）准备合成层装饰。</summary>
    private void PrepareDecor()
    {
        if (!DecorActive) return;
        _decor!.CardRadiusDip = CornerRadiusDip;
        if (_pages is { } pages)
            _decor!.Prepare(pages.Scenes, pages.Members, (k, i) => (k == pages.Home ? _layer : pages.Layers[k])?.ShowsContent(i) ?? false);
        else
            _decor!.Prepare([_scene], [_members], (_, i) => _layer.ShowsContent(i));
    }

    /// <summary>装饰里的页号：没有多页时只有第 0 页。</summary>
    private int DecorPage(int page) => _pages is null ? 0 : page;

    /// <summary>当前显示的是打开总览时所在桌面那一页（或者不分页）。</summary>
    public bool OnHomePage => _pages is not { } p || p.Current == p.Home;

    /// <summary>本次会话有没有多页（共享缩略图模式下才有）。</summary>
    public bool HasPages => _pages is not null;

    /// <summary>
    /// UI 线程：为其余桌面的页注册缩略图（不可见；当前桌面那一页已由 <see cref="Prepare"/> 注册）。
    /// <paramref name="members"/>[k] 是第 k 页里画在本屏的窗口（场景下标）。只在共享缩略图模式下可用；失败返回 HRESULT。
    /// </summary>
    public int PreparePages(IReadOnlyList<OverviewScene> scenes, int home, IReadOnlyList<IReadOnlyList<int>> members, IReadOnlyList<Guid> desktops)
    {
        Unlift();
        _pages = null;
        if (_layer is not SharedThumbnailLayer || _shared is null || _content is null) return 0;
        foreach (var id in _pageCache.Keys.Where(id => !desktops.Contains(id)).ToList())
        {
            _pageCache[id].Unregister();
            _pageCache.Remove(id);
        }
        var layers = new IThumbnailLayer?[scenes.Count];
        var scratch = new RectD[scenes.Count][];
        for (int k = 0; k < scenes.Count; k++)
        {
            scratch[k] = new RectD[scenes[k].Count];
            if (k == home) continue;
            var windows = members[k].Select(i => (i, (nint)scenes[k].Windows[i].Id)).ToList();
            _pageCache.TryGetValue(desktops[k], out var previous);
            var layer = SharedThumbnailLayer.Register(_shared, _content, Handle, Monitor.WorkArea, Monitor.DpiScale, windows, previous, out int hr, withWallpaper: false);
            if (layer is null)
            {
                _pageCache.Remove(desktops[k]);
                return hr == 0 ? unchecked((int)0x80004005) : hr;
            }
            _pageCache[desktops[k]] = layer;
            layers[k] = layer;
        }
        _pages = new Pages(home, layers, [.. scenes], [.. members], scratch);
        PrepareDecor();
        return 0;
    }

    /// <summary>UI 线程：翻到了第 <paramref name="page"/> 页（标题、悬停框、提层与重排都改按这一页）。</summary>
    public void SetCurrentPage(int page)
    {
        if (_pages is not { } pages || page < 0 || page >= pages.Scenes.Length) return;
        pages.Current = page;
        _scene = pages.Scenes[page];
        _members = pages.Members[page];
        _hovered = -1;
        User32.InvalidateRect(Handle, null, 1);
    }

    /// <summary>UI 线程：桌面条上的当前桌面变了（翻页后），重画高亮。</summary>
    public void SetBarCurrent(int index)
    {
        _desktops = _desktops with { CurrentIndex = index };
        _barDecor?.SetState(index, _barHovered);
        User32.InvalidateRect(Handle, null, 1);
    }

    /// <summary>UI 线程：本次会话不分页（应用窗口视图）。</summary>
    public void ClearPages()
    {
        Unlift();
        HidePages();
        bool had = _pages is not null;
        _pages = null;
        if (had) PrepareDecor();
    }

    /// <summary>UI 线程：第 <paramref name="page"/> 页（没有多页时为 -1）的场景换了（窗口移走后补位，下标不变）。</summary>
    public void ReplaceScene(int page, OverviewScene scene)
    {
        if (_pages is { } pages && page >= 0 && page < pages.Scenes.Length)
        {
            pages.Scenes[page] = scene;
            if (page == pages.Current) _scene = scene;
        }
        else if (page < 0) _scene = scene;
        if (DecorActive) _decor!.ReplaceScene(DecorPage(page), scene);
        User32.InvalidateRect(Handle, null, 1);
    }

    /// <summary>
    /// UI 线程：第 <paramref name="page"/> 页加入了一个窗口（拖到了那个桌面），<paramref name="scene"/> 是加入后的场景，
    /// 新窗口是最后一个。本屏画不画它按 <paramref name="mine"/>。失败返回 HRESULT（那一页就不显示它）。
    /// </summary>
    public int AddPageWindow(int page, OverviewScene scene, bool mine)
    {
        if (_pages is not { } pages || page < 0 || page >= pages.Scenes.Length) return 0;
        int index = scene.Count - 1;
        pages.Scenes[page] = scene;
        pages.Scratch[page] = new RectD[scene.Count];
        if (!mine) return 0;
        var layer = (page == pages.Home ? _layer : pages.Layers[page]) as SharedThumbnailLayer;
        var next = layer?.AddWindow(Handle, index, (nint)scene.Windows[index].Id, Monitor.DpiScale, out int hr);
        if (next is null) return layer is null ? 0 : unchecked((int)0x80004005);
        pages.Members[page] = [.. pages.Members[page], index];
        SwapLayer(layer!, next);
        if (DecorActive) _decor!.AddWindow(page, scene, next.ShowsContent(index));
        return 0;
    }

    /// <summary>某一层加了窗口、换成了接管它全部视觉的新层：所有引用它的地方（当前页、各页、页缓存）都换过去。</summary>
    private void SwapLayer(SharedThumbnailLayer old, SharedThumbnailLayer next)
    {
        if (ReferenceEquals(_layer, old)) _layer = next;
        if (_pages is { } pages)
            for (int k = 0; k < pages.Layers.Length; k++)
                if (ReferenceEquals(pages.Layers[k], old)) pages.Layers[k] = next;
        foreach (var (id, cached) in _pageCache.ToList())
            if (ReferenceEquals(cached, old)) _pageCache[id] = next;
    }

    /// <summary>当前显示的关闭按钮（屏幕坐标，没有为 null）。</summary>
    public RectD? CloseButtonRect => _closeButton;

    /// <summary>
    /// 关闭按钮放在左上还是右上（#4），或不显示（#18：装饰层也不画，<see cref="SetCloseButton"/> 按 null 处理）。
    /// 选「不显示」时桌面条上桌面的「×」也不画（#14，与窗口同一个设置）。
    /// </summary>
    public CloseButtonPlacement CloseButtonPlacement
    {
        get => _closePlacement;
        set
        {
            if (value == _closePlacement) return;
            _closePlacement = value;
            if (_decor is not null) _decor.CloseButtonPlacement = value;
            if (_barDecor is not null) _barDecor.RemoveShown = value != CloseButtonPlacement.Hidden;
            if (Handle != 0) User32.InvalidateRect(Handle, null, 1); // GDI 退路画的桌面「×」（句柄为 0 会重画所有窗口）
        }
    }

    private CloseButtonPlacement _closePlacement = CloseButtonPlacement.Left;

    /// <summary>
    /// UI 线程：在 <paramref name="tile"/>（悬停窗口的平铺位）左上 / 右上角显示关闭按钮，null = 不显示。
    /// 共享缩略图模式下按钮是最上面一支里的图片视觉（盖在窗口缩略图上）；经典模式用 GDI 画（只露出窗口外的部分）。
    /// </summary>
    public void SetCloseButton(RectD? tile)
    {
        var button = tile is { } t && _closePlacement != CloseButtonPlacement.Hidden ? CloseButton.Rect(t, Monitor.DpiScale, _closePlacement) : (RectD?)null;
        if (button == _closeButton) return;
        _closeButton = button;
        if (_dragRoot is not null && _shared is not null && _layer is SharedThumbnailLayer && !DecorActive)
        {
            if (_closeVisual == 0 && button is { } b)
            {
                int size = (int)Math.Round(b.Width);
                if (_shared.CreateImageVisual(_dragRoot, size, CloseButton.Render(size), out _closeVisual) < 0) _closeVisual = 0;
            }
            if (_closeVisual != 0)
                _shared.PlaceImageVisual(_closeVisual, (button?.Left ?? 0) - Monitor.WorkArea.Left, (button?.Top ?? 0) - Monitor.WorkArea.Top, button is null ? 0 : 1);
        }
        User32.InvalidateRect(Handle, null, 1);
    }

    /// <summary>
    /// UI 线程：开始拖动当前页的某个窗口，把它挂到最上面一支（不是共享缩略图时什么也不做）。
    /// 不是本屏的窗口也挂上：拖着它可以经过、放到别的屏上——先把它加进本屏的缩略图层（不算本屏的成员，不画标题），
    /// 平时它在别的屏的位置上，本屏裁掉看不见。
    /// </summary>
    public void Lift(int sceneIndex)
    {
        Unlift();
        if (_dragRoot is null || CurrentLayer is not SharedThumbnailLayer layer || sceneIndex < 0 || sceneIndex >= _scene.Count) return;
        if (!layer.Contains(sceneIndex))
        {
            var next = layer.AddWindow(Handle, sceneIndex, (nint)_scene.Windows[sceneIndex].Id, Monitor.DpiScale, out _);
            if (next is null) return;
            SwapLayer(layer, next);
            layer = next;
        }
        _lifted = layer.Lift(sceneIndex, _dragRoot);
    }

    /// <summary>UI 线程：拖动落定，放回原来的层次（找它所在的那一层；那一层已经不在了就只摘下来）。</summary>
    public void Unlift()
    {
        if (_lifted == 0 || _dragRoot is null) return;
        nint group = _lifted;
        _lifted = 0;
        IEnumerable<IThumbnailLayer?> layers = [_layer, .. _pages?.Layers ?? [], .. _pageCache.Values];
        foreach (var layer in layers)
            if (layer is SharedThumbnailLayer shared && shared.PutBack(group, _dragRoot)) return;
        _shared?.Detach(_dragRoot, group);
    }

    /// <summary>当前页的缩略图层（提层、重排用）。</summary>
    private IThumbnailLayer CurrentLayer => _pages is { } p && p.Current != p.Home ? p.Layers[p.Current] ?? _layer : _layer;

    private void ReplaceCurrentLayer(IThumbnailLayer layer)
    {
        if (_pages is { } p && p.Current != p.Home)
        {
            var old = p.Layers[p.Current];
            p.Layers[p.Current] = layer;
            // 缓存里也换成新层（旧层的视觉已经转交给它）
            if (layer is SharedThumbnailLayer replaced)
                foreach (var (id, cached) in _pageCache.ToList())
                    if (ReferenceEquals(cached, old)) _pageCache[id] = replaced;
            return;
        }
        _layer = layer;
    }

    /// <summary>本次会话的桌面条几何（没有桌面条时为 null）。</summary>
    public DesktopBarGeometry? Bar => _bar.Geometry;

    /// <summary>
    /// UI 线程：准备桌面条。<paramref name="geometry"/> 为 null 时不显示桌面条；共享缩略图不可用时只画桌面名。
    /// <paramref name="windows"/> 是各桌面在本屏的窗口（Z 序，最上层在前）。返回失败的 HRESULT（0 = 正常）。
    /// </summary>
    public int PrepareBar(DesktopBarGeometry? geometry, DesktopState desktops, IReadOnlyList<OverviewWindow> windows, nint foreground)
    {
        _desktops = desktops;
        _barHovered = DesktopBarHit.Nothing;
        if (geometry is null) _bar.HideAll(); // 总览开着时换成应用窗口视图：桌面条的缩略图要藏起来
        User32.InvalidateRect(Handle, null, 1); // 桌面增删后名字要重画
        bool shared = _layer is SharedThumbnailLayer && _shared is not null && _barRoot is not null;
        if (_barDecor is not null)
        {
            if (shared) _barDecor.Prepare(geometry, desktops, CornerRadiusDip * DesktopBarView.RadiusRatio);
            else _barDecor.HideAll();
        }
        return _bar.Prepare(shared ? _shared : null, shared ? _barRoot : null, Handle, Monitor, geometry, desktops, windows, foreground, CornerRadiusDip);
    }

    /// <summary>有可供拖动的桌面缩略图，且名字与框由合成层画（GDI 退路的 PaintBar 不按拖动预览的槽位画，不支持拖动）。</summary>
    public bool CanDragDesktops => BarDecorActive;

    /// <summary>UI 线程：开始拖动第 <paramref name="index"/> 个桌面，把它挪到其余缩略图上面。</summary>
    public void BeginDesktopDrag(int index) => _bar.BringToFront(index);

    /// <summary>UI 线程：点了第 <paramref name="index"/> 个桌面，它要放大进入，挪到其余桌面上面。</summary>
    public void BeginZoom(int index) => _bar.BringToFront(index);

    /// <summary>
    /// 渲染线程：摆好本帧的窗口与桌面条（共享缩略图模式下一次 Commit，同一帧生效）。返回第一个失败的 HRESULT。
    /// <paramref name="rects"/> 等是当前页（按进度飞行）；有多页时其余各页取 <paramref name="pageRects"/> 等（已在平铺位），
    /// 每页按翻页位置整体横向平移。
    /// </summary>
    /// <param name="labels">窗口标题的整体不透明度（随展开进度淡入；显示桌面时为 0）。</param>
    /// <param name="corner">当前页窗口变成圆角卡片的程度（展开进度；负数 = 不裁圆角，例如显示桌面）。其余各页已在平铺位，按 1。</param>
    public int Render(long nowUs, ReadOnlySpan<RectD> rects, ReadOnlySpan<double> opacity, ReadOnlySpan<double> active, double wallpaper, in OverviewFrame frame,
        double labels, double corner, RectD[][]? pageRects = null, double[][]? pageOpacity = null, double[][]? pageActive = null)
    {
        double radius = CornerRadiusDip * Monitor.DpiScale;
        var decor = DecorActive ? _decor : null;
        if (_layer is SharedThumbnailLayer home && _shared is { } backend && (_bar.HasThumbnails || _pages is not null || decor is not null))
        {
            int hr = 0;
            decor?.BeginFrame(nowUs);
            if (_pages is { } pages && pageRects is not null && pageOpacity is not null && pageActive is not null)
            {
                double gap = 48 * Monitor.DpiScale, width = Monitor.WorkArea.Width;
                for (int k = 0; k < pages.Scenes.Length && k < pageRects.Length; k++)
                {
                    bool current = k == pages.Current;
                    var src = current ? rects : pageRects[k];
                    var op = current ? opacity : pageOpacity[k];
                    var ac = current ? active : pageActive[k];
                    var dst = pages.Scratch[k];
                    int n = Math.Min(dst.Length, Math.Min(src.Length, Math.Min(op.Length, ac.Length)));
                    double dx = OverviewController.PageOffset(k, frame.PagePosition, width, gap);
                    for (int i = 0; i < n; i++) dst[i] = src[i].Offset(dx, 0);
                    var layer = k == pages.Home ? home : pages.Layers[k] as SharedThumbnailLayer;
                    int r = layer?.Apply(dst.AsSpan(0, n), op[..n], ac[..n], k == pages.Home ? wallpaper : 0, commit: false,
                        current ? corner : corner >= 0 ? 1 : -1, radius) ?? 0;
                    if (hr == 0) hr = r;
                    decor?.Apply(k, pages.Scenes[k], dst.AsSpan(0, n), op[..n], labels, current ? frame.DragIndex : -1);
                }
            }
            else
            {
                hr = home.Apply(rects, opacity, active, wallpaper, commit: false, corner, radius);
                decor?.Apply(0, _scene, rects, opacity, labels, frame.DragIndex);
            }
            _bar.Apply(frame);
            if (BarDecorActive) _barDecor!.Apply(frame, labels, nowUs, wallpaper);
            if (DockAvailable) _dockDecor!.Apply(frame, nowUs, wallpaper);
            if (SearchAvailable) _searchDecor!.Apply(nowUs, wallpaper);
            if (_flight is { } flight)
            {
                int r = ApplyFlight(flight, nowUs, radius);
                if (hr == 0) hr = r;
            }
            if (_menu is { } menu)
            {
                int r = ApplyMenu(menu, nowUs);
                if (hr == 0) hr = r;
            }
            int committed = backend.Commit();
            return hr != 0 ? hr : committed;
        }
        return _layer.Apply(rects, opacity, active, wallpaper);
    }

    /// <summary>UI 线程：桌面条显隐、展开与悬停的桌面变化时才重绘。</summary>
    public void SetBarDecorations(bool visible, bool expanded, DesktopBarHit hovered)
    {
        if (visible == _barVisible && expanded == _barExpanded && hovered == _barHovered) return;
        _barVisible = visible;
        _barExpanded = expanded;
        _barHovered = hovered;
        _barDecor?.SetState(_desktops.CurrentIndex, hovered);
        User32.InvalidateRect(Handle, null, 1);
    }

    /// <summary>UI 线程：把某个场景窗口的缩略图提到最上层（不是本屏的窗口时什么也不做）。</summary>
    public void RaiseWindow(int sceneIndex)
    {
        Unlift();
        if (_members.Contains(sceneIndex)) ReplaceCurrentLayer(CurrentLayer.BringToTop(Handle, sceneIndex));
    }

    /// <summary>UI 线程：按真实桌面当前的 Z 序重排本屏缩略图的层次（撤层前用）。</summary>
    public void Restack(IReadOnlyList<nint> topFirst)
    {
        Unlift();
        ReplaceCurrentLayer(CurrentLayer.Restack(Handle, topFirst));
    }

    /// <summary>会话结束：隐藏缩略图但保留注册，下次打开时复用。</summary>
    public void Release()
    {
        Unlift();
        EndFlight();
        ShowMenu([], 0);
        _decor?.HideAll();
        _barDecor?.HideAll();
        _dockDecor?.HideAll();
        _searchDecor?.HideAll();
        Dock = null;
        _layer.HideAll();
        HidePages();
        _pages = null;
        _bar.HideAll();
        _barVisible = false;
        _scene = OverviewScene.Empty;
        _members = [];
    }

    /// <summary>彻底注销（覆盖层销毁前）。</summary>
    public void ReleaseAll()
    {
        Unlift();
        _decor?.Dispose();
        _decor = null;
        _barDecor?.Dispose();
        _barDecor = null;
        EndFlight();
        ShowMenu([], 0);
        _dockDecor?.Dispose();
        _dockDecor = null;
        _searchDecor?.Dispose();
        _searchDecor = null;
        Dock = null;
        var old = _layer;
        _layer = ThumbnailLayer.Empty(Monitor.WorkArea);
        old.Unregister();
        _pages = null;
        foreach (var layer in _pageCache.Values) layer.Unregister();
        _pageCache.Clear();
        _bar.Dispose();
        _scene = OverviewScene.Empty;
        _members = [];
    }

    public override void Dispose()
    {
        _bar.Dispose();
        _decor?.Dispose();
        _decor = null;
        _barDecor?.Dispose();
        _barDecor = null;
        _dockDecor?.Dispose();
        _dockDecor = null;
        _searchDecor?.Dispose();
        _searchDecor = null;
        _content?.Dispose(); // 分支先于根释放
        _decorRoot?.Dispose();
        _barRoot?.Dispose();
        _barGlassRoot?.Dispose();
        _barDecorRoot?.Dispose();
        _dockGlassRoot?.Dispose();
        _dockRoot?.Dispose();
        _searchGlassRoot?.Dispose();
        _searchRoot?.Dispose();
        if (_closeVisual != 0) Dcomp.Release((void*)_closeVisual);
        _closeVisual = 0;
        _dragRoot?.Dispose();
        _content = _decorRoot = _barRoot = _barGlassRoot = _barDecorRoot = _dockGlassRoot = _dockRoot = _searchGlassRoot = _searchRoot = _dragRoot = null;
        _composition?.Dispose();
        _composition = null;
        base.Dispose();
    }

    public void ShowOverlay()
    {
        var wa = Monitor.WorkArea;
        User32.SetWindowPos(Handle, User32.HWND_TOPMOST, (int)wa.Left, (int)wa.Top, (int)wa.Width, (int)wa.Height,
            User32.SWP_NOACTIVATE | User32.SWP_SHOWWINDOW);
        IsShown = true;
    }

    public void HideOverlay()
    {
        // 先藏窗口再藏缩略图：反过来的话中间可能合成出一帧「覆盖层还在、缩略图没了」的黑底
        User32.ShowWindow(Handle, User32.SW_HIDE);
        Unlift();
        SetCloseButton(null);
        EndFlight();
        _decor?.HideAll();
        _barDecor?.HideAll();
        _dockDecor?.HideAll();
        _searchDecor?.HideAll();
        Dock = null;
        _layer.HideAll();
        HidePages();
        _bar.HideAll();
        IsShown = false;
    }

    private void HidePages()
    {
        if (_pages is not { } pages) return;
        foreach (var layer in pages.Layers) layer?.HideAll();
    }

    /// <summary>UI 线程：标题显隐 / 悬停窗口变化时才重绘（不是每帧）。</summary>
    public void SetDecorations(bool labelsVisible, int hoveredSceneIndex)
    {
        if (labelsVisible == _labelsVisible && hoveredSceneIndex == _hovered) return;
        _labelsVisible = labelsVisible;
        _hovered = hoveredSceneIndex;
        if (DecorActive)
        {
            // 悬停框与关闭按钮只在展开落定时出现（拖动、翻页、桌面条展开时不画）；标题由渲染线程按进度画
            _decor!.SetHover(DecorPage(_pages?.Current ?? 0), labelsVisible && _members.Contains(hoveredSceneIndex) ? hoveredSceneIndex : -1);
            return;
        }
        User32.InvalidateRect(Handle, null, 1);
    }

    protected override nint? WndProc(uint msg, nint wParam, nint lParam)
    {
        switch (msg)
        {
            case User32.WM_MOUSEACTIVATE:
                return User32.MA_NOACTIVATE;
            case User32.WM_SETCURSOR:
                User32.SetCursor(User32.LoadCursorW(0, _hovered >= 0 || LabelHovered || DockHovered ? User32.IDC_HAND : User32.IDC_ARROW));
                return 1;
            case User32.WM_MOUSEMOVE:
                Mouse(OverlayMouse.Move, lParam);
                return 0;
            case User32.WM_LBUTTONDOWN:
                User32.SetCapture(Handle); // 拖出覆盖层（或拖过别的屏）也收得到移动与松开
                Mouse(OverlayMouse.Down, lParam);
                return 0;
            case User32.WM_LBUTTONUP:
                if (User32.GetCapture() == Handle)
                {
                    _releasingCapture = true;
                    User32.ReleaseCapture();
                    _releasingCapture = false;
                }
                Mouse(OverlayMouse.Up, lParam);
                return 0;
            case 0x0204 /* WM_RBUTTONDOWN */:
                return 0;
            case 0x0205 /* WM_RBUTTONUP */:
                Mouse(OverlayMouse.RightUp, lParam);
                return 0;
            case 0x0207 /* WM_MBUTTONDOWN */:
                return 0;
            case 0x0208 /* WM_MBUTTONUP */:
                Mouse(OverlayMouse.MiddleUp, lParam);
                return 0;
            case User32.WM_CAPTURECHANGED:
                if (!_releasingCapture) _onMouse(this, OverlayMouse.Lost, 0, 0); // 被别人抢走（例如系统弹窗）：按取消处理
                return 0;
            case User32.WM_ERASEBKGND:
                return 1; // WM_PAINT 里整体画
            case User32.WM_PAINT:
                Paint();
                return 0;
        }
        return null;
    }

    private void Mouse(OverlayMouse kind, nint lParam)
        => _onMouse(this, kind, Monitor.WorkArea.Left + (short)(lParam & 0xFFFF), Monitor.WorkArea.Top + (short)((lParam >> 16) & 0xFFFF));

    private void Paint()
    {
        User32.PAINTSTRUCT ps;
        nint hdc = User32.BeginPaint(Handle, &ps);
        try
        {
            nint black = Gdi32.CreateSolidBrush(0);
            User32.FillRect(hdc, &ps.rcPaint, black);
            Gdi32.DeleteObject(black);
            PaintBar(hdc);
            if (!_labelsVisible || DecorActive) return;

            var origin = Monitor.WorkArea;
            nint font = Gdi32.CreateFontW(-(int)Math.Round(14 * Monitor.DpiScale), 0, 0, 0, Gdi32.FW_NORMAL, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");
            nint oldFont = Gdi32.SelectObject(hdc, font);
            Gdi32.SetBkMode(hdc, Gdi32.TRANSPARENT);
            nint card = Gdi32.CreateSolidBrush(Gdi32.Rgb(40, 40, 46));
            nint hover = Gdi32.CreateSolidBrush(Gdi32.Rgb(160, 200, 255));
            foreach (int i in _members)
            {
                if (!_scene.IsPresent(i)) continue; // 已移到别的桌面，或应用窗口视图里其他程序的窗口
                var w = _scene.Windows[i];
                var slot = _scene.Slots[i];
                var tile = Local(slot.Tile, origin);
                if (w.IsMinimized && !_layer.ShowsContent(i))
                {
                    // DWM 没有留下这个最小化窗口的画面（例如启动即最小化）：画一张卡片占位
                    User32.FillRect(hdc, &tile, card);
                    Gdi32.SetTextColor(hdc, Gdi32.Rgb(150, 150, 158));
                    User32.DrawTextW(hdc, "已最小化", -1, &tile, User32.DT_CENTER | User32.DT_VCENTER | User32.DT_SINGLELINE | User32.DT_NOPREFIX);
                }
                if (i == _hovered)
                {
                    var frame = tile;
                    for (int k = 0; k < 3; k++)
                    {
                        frame.Left -= 1; frame.Top -= 1; frame.Right += 1; frame.Bottom += 1;
                        User32.FrameRect(hdc, &frame, hover);
                    }
                    // 经典缩略图模式下关闭按钮用 GDI 画（盖在窗口上的那部分会被缩略图挡住）
                    if (_closeButton is { } cb && _layer is not SharedThumbnailLayer)
                    {
                        var b = Local(cb, origin);
                        nint disc = Gdi32.CreateSolidBrush(Gdi32.Rgb(58, 58, 62));
                        nint oldBrush = Gdi32.SelectObject(hdc, disc);
                        nint oldPen = Gdi32.SelectObject(hdc, Gdi32.GetStockObject(Gdi32.NULL_PEN));
                        Gdi32.RoundRect(hdc, b.Left, b.Top, b.Right + 1, b.Bottom + 1, b.Right - b.Left, b.Bottom - b.Top);
                        Gdi32.SelectObject(hdc, oldPen);
                        Gdi32.SelectObject(hdc, oldBrush);
                        Gdi32.DeleteObject(disc);
                        Gdi32.SetTextColor(hdc, Gdi32.Rgb(255, 255, 255));
                        User32.DrawTextW(hdc, "×", -1, &b, User32.DT_CENTER | User32.DT_VCENTER | User32.DT_SINGLELINE | User32.DT_NOPREFIX);
                    }
                }
                var label = Local(slot.Label, origin);
                Gdi32.SetTextColor(hdc, Gdi32.Rgb(225, 225, 230));
                User32.DrawTextW(hdc, w.Title, -1, &label,
                    User32.DT_CENTER | User32.DT_VCENTER | User32.DT_SINGLELINE | User32.DT_END_ELLIPSIS | User32.DT_NOPREFIX);
            }
            Gdi32.DeleteObject(card);
            Gdi32.DeleteObject(hover);
            Gdi32.SelectObject(hdc, oldFont);
            Gdi32.DeleteObject(font);
        }
        finally
        {
            User32.EndPaint(Handle, &ps);
        }
    }

    /// <summary>
    /// 桌面条的桌面名（GDI，画在半透明的壁纸缩略图下面，跟窗口标题一样）。收起时是一排名字，当前桌面带底色；
    /// 展开时名字在缩略图下面，当前桌面的缩略图带白框，悬停的带蓝框。收在顶边的桌面条收起时什么也不画。
    /// </summary>
    private void PaintBar(nint hdc)
    {
        if (BarDecorActive) return;
        if (!_barVisible || _bar.Geometry is not { } g || g.Count != _desktops.Count) return;
        if (!_barExpanded && !g.ShowsNames) return;
        var origin = Monitor.WorkArea;
        double dpi = Monitor.DpiScale;
        nint font = Gdi32.CreateFontW(-(int)Math.Round(13 * dpi), 0, 0, 0, Gdi32.FW_SEMIBOLD, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");
        nint oldFont = Gdi32.SelectObject(hdc, font);
        Gdi32.SetBkMode(hdc, Gdi32.TRANSPARENT);
        nint pill = Gdi32.CreateSolidBrush(Gdi32.Rgb(78, 78, 86));
        nint hoverPill = Gdi32.CreateSolidBrush(Gdi32.Rgb(52, 52, 60));
        nint current = Gdi32.CreateSolidBrush(Gdi32.Rgb(235, 235, 240));
        nint hover = Gdi32.CreateSolidBrush(Gdi32.Rgb(160, 200, 255));
        nint oldPen = Gdi32.SelectObject(hdc, Gdi32.GetStockObject(Gdi32.NULL_PEN));
        int radius = (int)Math.Round(14 * dpi);
        nint symbolFont = Gdi32.CreateFontW(-(int)Math.Round(16 * dpi), 0, 0, 0, Gdi32.FW_SEMIBOLD, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");
        const uint Flags = User32.DT_CENTER | User32.DT_VCENTER | User32.DT_SINGLELINE | User32.DT_END_ELLIPSIS | User32.DT_NOPREFIX;
        for (int i = 0; i < g.Count; i++)
        {
            bool isCurrent = i == _desktops.CurrentIndex;
            bool isHovered = _barHovered.Index == i && _barHovered.Part is DesktopBarPart.Desktop or DesktopBarPart.Remove;
            if (!_barExpanded)
            {
                var r = Local(g.Pills[i], origin);
                if (isCurrent || isHovered)
                {
                    nint old = Gdi32.SelectObject(hdc, isCurrent ? pill : hoverPill);
                    Gdi32.RoundRect(hdc, r.Left, r.Top, r.Right + 1, r.Bottom + 1, radius, radius);
                    Gdi32.SelectObject(hdc, old);
                }
                Gdi32.SetTextColor(hdc, isCurrent || isHovered ? Gdi32.Rgb(240, 240, 245) : Gdi32.Rgb(185, 185, 195));
                User32.DrawTextW(hdc, _desktops.Names[i], -1, &r, Flags);
            }
            else
            {
                if (isCurrent || isHovered)
                {
                    var frame = Local(g.Thumbs[i], origin);
                    for (int k = 0; k < (isHovered ? 4 : 2); k++) // 画在半透明壁纸下面会被压暗：悬停框加粗才看得清
                    {
                        frame.Left -= 1; frame.Top -= 1; frame.Right += 1; frame.Bottom += 1;
                        User32.FrameRect(hdc, &frame, isHovered ? hover : current);
                    }
                }
                var label = Local(g.Labels[i], origin);
                // 悬停的桌面：名字右端出现「×」（删除，窗口并入相邻桌面）；名字给它让出位置。关闭按钮选了「不显示」就不画（#14）
                bool removable = isHovered && g.Count >= 2 && _closePlacement != CloseButtonPlacement.Hidden;
                var x = Local(g.RemoveButton(i), origin);
                if (removable) label.Right = x.Left - 2;
                Gdi32.SetTextColor(hdc, isCurrent || isHovered ? Gdi32.Rgb(240, 240, 245) : Gdi32.Rgb(185, 185, 195));
                User32.DrawTextW(hdc, _desktops.Names[i], -1, &label, Flags);
                if (removable)
                {
                    if (_barHovered.Part == DesktopBarPart.Remove)
                    {
                        nint old = Gdi32.SelectObject(hdc, pill);
                        Gdi32.RoundRect(hdc, x.Left, x.Top, x.Right + 1, x.Bottom + 1, x.Right - x.Left, x.Bottom - x.Top);
                        Gdi32.SelectObject(hdc, old);
                    }
                    Gdi32.SetTextColor(hdc, _barHovered.Part == DesktopBarPart.Remove ? Gdi32.Rgb(255, 255, 255) : Gdi32.Rgb(225, 225, 232));
                    Gdi32.SelectObject(hdc, symbolFont); // 正文字号的「×」画在半透明壁纸下太小太淡
                    User32.DrawTextW(hdc, "×", -1, &x, Flags);
                    Gdi32.SelectObject(hdc, font);
                }
            }
        }

        // 末尾的「+」：新建桌面
        bool addHovered = _barHovered.Part == DesktopBarPart.Add;
        var add = Local(_barExpanded ? g.AddTile : g.AddPill, origin);
        if (addHovered || _barExpanded)
        {
            nint old = Gdi32.SelectObject(hdc, addHovered ? pill : hoverPill);
            Gdi32.RoundRect(hdc, add.Left, add.Top, add.Right + 1, add.Bottom + 1, radius, radius);
            Gdi32.SelectObject(hdc, old);
        }
        nint plusFont = Gdi32.CreateFontW(-(int)Math.Round((_barExpanded ? 26 : 16) * dpi), 0, 0, 0, Gdi32.FW_NORMAL, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");
        Gdi32.SelectObject(hdc, plusFont);
        Gdi32.SetTextColor(hdc, addHovered ? Gdi32.Rgb(255, 255, 255) : Gdi32.Rgb(185, 185, 195));
        User32.DrawTextW(hdc, "+", -1, &add, Flags);
        Gdi32.SelectObject(hdc, font);
        Gdi32.DeleteObject(plusFont);
        Gdi32.SelectObject(hdc, oldPen);
        Gdi32.DeleteObject(symbolFont);
        Gdi32.DeleteObject(pill);
        Gdi32.DeleteObject(hoverPill);
        Gdi32.DeleteObject(current);
        Gdi32.DeleteObject(hover);
        Gdi32.SelectObject(hdc, oldFont);
        Gdi32.DeleteObject(font);
    }

    private static User32.RECT Local(RectD r, RectD origin) => new()
    {
        Left = (int)Math.Round(r.Left - origin.Left), Top = (int)Math.Round(r.Top - origin.Top),
        Right = (int)Math.Round(r.Right - origin.Left), Bottom = (int)Math.Round(r.Bottom - origin.Top),
    };
}

/// <summary>覆盖层上的鼠标事件（坐标为屏幕物理像素）。</summary>
internal enum OverlayMouse
{
    Move,
    Down,
    Up,

    /// <summary>鼠标捕获被别人抢走：正在进行的按下 / 拖动按取消处理。</summary>
    Lost,

    /// <summary>右键松开（触摸板双指轻点）。</summary>
    RightUp,

    /// <summary>中键松开（#4：中键点窗口卡片关闭它）。</summary>
    MiddleUp,
}
