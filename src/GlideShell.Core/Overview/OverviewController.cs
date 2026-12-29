using GlideShell.Core.Configuration;
using GlideShell.Core.Geometry;
using GlideShell.Core.Gestures;
using GlideShell.Core.Motion;

namespace GlideShell.Core.Overview;

/// <summary>
/// 总览的宿主（覆盖层窗口、窗口枚举、缩略图）。控制器从输入线程和渲染线程调用这些方法，
/// 实现必须立刻返回：真正的工作投递到 UI 线程去做。
/// </summary>
public interface IOverviewHost
{
    /// <summary>后台准备场景：枚举窗口、布局、预注册缩略图（不可见）。完成后调用 <see cref="OverviewController.SetScene"/>。</summary>
    void Prewarm();

    /// <summary>预热作废（手势没有变成总览）：释放预热资源。</summary>
    void CancelPrewarm();

    /// <summary>显示覆盖层（不抢焦点），渲染线程开始按帧采样。</summary>
    void Show();

    /// <summary>展开落定：覆盖层接管键盘与鼠标。</summary>
    void Activate();

    /// <summary>
    /// 收起已经确定（松手决定收起、或点击 / Enter）：宿主可以趁收起动画还在播，提前把 <paramref name="focusWindowId"/> 切到前台，
    /// 动画落定时真实桌面就已经是最终的样子，撤层不用再等。动画中途被新手势接住也没关系（窗口已经在前台）。
    /// </summary>
    void Closing(long? focusWindowId);

    /// <summary>收起落定：隐藏覆盖层。<paramref name="focusWindowId"/> 非空时把它置前（最小化的先还原），否则还原原来的前台窗口。</summary>
    void Hide(long? focusWindowId);

    /// <summary>
    /// 点了桌面条上的另一个桌面：立刻在覆盖层下面切换真实桌面。覆盖层随后播放「放大进入那个桌面」，
    /// 落定时照常调用 <see cref="Hide"/>（focusWindowId 为 null），宿主负责把焦点交给新桌面最上层的窗口。
    /// </summary>
    void SwitchDesktop(int desktopIndex);

    /// <summary>
    /// 总览里四指横滑决定换到第 <paramref name="desktopIndex"/> 个桌面那一页（松手就决定，翻页动画还在播）：
    /// 宿主立刻在覆盖层下面切换真实桌面，总览留在新桌面上（macOS 调度中心）。
    /// </summary>
    void PageChanged(int desktopIndex);

    /// <summary>
    /// 拖动排序的落定动画结束了（渲染线程，或被手势 / 翻页打断时的那个线程；每次拖动只发一次，撤层时不发）。
    /// 系统排好了的停在新顺序上：宿主在 UI 线程调用 <see cref="OverviewController.FinishSettledDesktopMove"/>，返回 true 时紧接着按新顺序重建桌面条；
    /// 没排成的已经自己结束。两种情况下，拖动期间跳过的桌面条刷新此时都可以补上。
    /// </summary>
    void DesktopReorderSettled();
}

/// <summary>总览的两种形态。</summary>
public enum OverviewMode
{
    /// <summary>窗口总览：当前桌面的全部窗口（macOS 调度中心）。</summary>
    All,

    /// <summary>应用窗口视图：只平铺当前程序的窗口，其余窗口原地淡出（macOS App Exposé）。</summary>
    App,

    /// <summary>
    /// 显示桌面：窗口跟手滑出屏幕（进度 1 = 全部推出去），落定后宿主把它们真正最小化并撤层；
    /// 桌面已显示时从进度 1 开始往回拉，落到 0 时宿主把它们还原。背景不变暗，没有标题与桌面条。
    /// </summary>
    Desktop,
}

/// <summary>拖动排序桌面这一帧的样子（各桌面的位置用 <see cref="DesktopBarReorder.Layout"/> 算）。</summary>
/// <param name="Source">被拖的桌面（原下标）。</param>
/// <param name="X">指针位置（屏幕坐标；松手后是松手处）。</param>
/// <param name="GrabX">按下处在缩略图里的相对位置（0 ~ 1）。</param>
/// <param name="Fly">松手后被拖的缩略图从松手处飞到它槽位的进度（0 ~ 1）；-1 = 还跟着指针。</param>
/// <param name="Motion">各桌面显示槽位的弹簧，按 <paramref name="TimeUs"/> 取样。</param>
public readonly record struct DesktopBarDragFrame(int Source, double X, double Y, double GrabX, double GrabY, double Fly, DesktopReorderMotion Motion, long TimeUs)
{
    /// <summary>第 <paramref name="index"/> 个桌面这一帧的槽位（可带小数）；桌面数对不上（列表刚变过）时按原位。</summary>
    public double SlotOf(int index, int count)
        => Motion.Count == count && count > 0 ? Math.Clamp(Motion.SlotAt(index, TimeUs), 0, count - 1) : index;
}

/// <summary>
/// 在总览里关掉的窗口（<see cref="OverviewController.RemoveWindow"/>）原位缩小淡出：从关掉那一刻它所在的位置 <paramref name="From"/>
/// 缩到 0.8 倍并淡出（临界阻尼弹簧，约半秒落定）。每个窗口按自己关掉的时刻 <paramref name="StartUs"/> 走，连着关几个窗口时同时淡出、
/// 不用等上一个落定（以前要等，后关的窗口在这期间留着一个空缩略图和标题）。
/// 一开始就变淡（约 150ms 淡完），不先停在不透明：窗口关掉时缩略图多半已经空了，或者只剩残留的一部分
/// （Windows 终端留下一条黑色标题栏），停着不动就是一块残影（#20）。
/// </summary>
public readonly record struct ClosedWindowFade(long WindowId, RectD From, long StartUs)
{
    private static readonly SpringParameters FadeSpring = new(0.3, 1.0);

    /// <summary>弹簧进度到这里时完全透明（这个弹簧约 145ms 走到 0.8）。</summary>
    private const double TransparentAt = 0.8;

    /// <summary>这一刻是否已经落定（缩小淡出完了）。</summary>
    public bool IsSettledAt(long hostUs) => new SpringAnimation(FadeSpring, 0, 1, 0, StartUs).Sample(hostUs).Settled;

    /// <summary>这一刻的矩形与不透明度（零分配）；落定后停在缩小后的位置，完全透明。</summary>
    public (RectD Rect, double Opacity) At(long hostUs)
    {
        double p = Math.Clamp(new SpringAnimation(FadeSpring, 0, 1, 0, StartUs).Sample(hostUs).Value, 0, 1);
        return (RectD.Lerp(From, From.ScaleAroundCenter(0.8), p), 1 - OverviewVisuals.SmoothStep(0, TransparentAt, p));
    }
}

/// <summary><see cref="OverviewController.RemoveWindow"/> 移走窗口后某一页的新场景（<paramref name="Page"/> = 桌面下标；不分页时为 -1）。</summary>
public readonly record struct RemovedPage(int Page, OverviewScene Scene);

/// <summary>
/// <see cref="OverviewController.RemoveWindow"/> 的结果。<paramref name="Pages"/>：移走了它的各页与新场景（宿主按它更新覆盖层）；
/// <paramref name="Current"/>：其中当前页的新场景（当前页里没有它时为 null）；
/// <paramref name="Retry"/>：这时移不了（正在拖动或放下别的窗口、正在翻页），宿主过一会儿再试。默认值 = 场景里已经没有它了，不用再试。
/// </summary>
public readonly record struct WindowRemoval(bool Retry, IReadOnlyList<RemovedPage>? Pages, OverviewScene? Current)
{
    /// <summary>这次移走了它（至少一页）。</summary>
    public bool Removed => Pages is { Count: > 0 };
}

/// <summary>渲染线程每帧取到的总览状态。</summary>
/// <param name="BarExpansion">桌面条展开程度（0 收起 ~ 1 展开）。</param>
/// <param name="ZoomDesktop">点击后正在放大进入的桌面（-1 = 没有）。</param>
/// <param name="Zoom">放大进入的进度（0 ~ 1）：目标桌面缩略图从桌面条放大到全屏，其余内容随之淡出。</param>
/// <param name="PagePosition">翻页位置（桌面下标，可带小数）：第 k 页横向偏移 (k − 位置) × (屏宽 + 间隙)。</param>
/// <param name="Relayout">当前页重排进度（窗口移到别的桌面后其余窗口补位；1 = 没有在重排）。</param>
/// <param name="DragIndex">正在拖动 / 放下的窗口（当前页场景下标，-1 = 没有）。</param>
/// <param name="DragRect">它这一帧的矩形（<paramref name="DragReturn"/> ≥ 0 时是飞回的起点）。</param>
/// <param name="DragReturn">没放到别的桌面、正在飞回的进度（0 ~ 1）：从 <paramref name="DragRect"/> 插值到它本来的位置；-1 = 不是在飞回。</param>
/// <param name="DesktopDrag">正在拖动 / 等待系统排序 / 播放落位动画的桌面缩略图；null = 没有。</param>
/// <param name="ClosedWindows">
/// 在总览里关掉的窗口的淡出（它们已移出场景，按窗口 id 对应；null = 没有），按 <paramref name="TimeUs"/> 取样。
/// 淡出途中不画阴影，见 <see cref="OverviewController.ActiveShadowWeights"/>（#20）。
/// </param>
/// <param name="ClosingWindows">
/// 在总览里点了关、还没发现关掉的窗口（null = 没有）：已经不画阴影——程序收到关闭命令后几毫秒就可能隐藏窗口，
/// 发现之前缩略图已经空了，阴影照画就露出垫在窗口下面的阴影图（#20）。
/// </param>
/// <param name="TimeUs">这一帧的时间（主机时钟，微秒）。</param>
/// <param name="BarPinned">
/// 桌面条一直展开（<see cref="DesktopBarStyle.Expanded"/>，#15）：窗口区域本来就排在整条下面，展开时窗口不往下缩，
/// 标题、关闭按钮、中键关窗照常（<see cref="BarReveal"/> 为 0）。
/// </param>
public readonly record struct OverviewFrame(
    double Progress,
    double BackdropOpacity,
    double LabelOpacity,
    TransitionPhase Phase,
    bool Visible,
    long? EmphasizedWindow,
    double BarExpansion = 0,
    int ZoomDesktop = -1,
    double Zoom = 0,
    double PagePosition = 0,
    double Relayout = 1,
    int DragIndex = -1,
    RectD DragRect = default,
    double DragOpacity = 1,
    double DragReturn = -1,
    DesktopBarDragFrame? DesktopDrag = null,
    ClosedWindowFade[]? ClosedWindows = null,
    long[]? ClosingWindows = null,
    long TimeUs = 0,
    bool BarPinned = false)
{
    /// <summary>有窗口在拖动或放下途中（标题、悬停框不画）。</summary>
    public bool Dragging => DragIndex >= 0;

    /// <summary>
    /// 桌面条因为指针移上去而展开的程度（0 ~ 1）：窗口区域随它往下缩，标题、关闭按钮先收起，后台程序栏变淡。
    /// 一直展开的桌面条不算（<see cref="BarPinned"/>）。
    /// </summary>
    public double BarReveal => BarPinned ? 0 : BarExpansion;

    /// <summary>
    /// 这一帧能不能用中键 / 右键点窗口卡片关窗：展开到标题显出来了、桌面条收起（一直展开的不算）、没在放大进入别的桌面、没在翻页、
    /// 没有拖动中的窗口，也不是显示桌面（<paramref name="page"/>：当前页的桌面下标，不分页为 -1）。
    /// 补位途中（<see cref="Relayout"/> &lt; 1，例如刚关掉一个、其余窗口还在移过去）也可以：按卡片此刻画在哪里命中。
    /// </summary>
    public bool CardsClickable(int page, OverviewMode mode) =>
        LabelOpacity >= 0.5 && BarReveal < 0.02 && ZoomDesktop < 0 && (page < 0 || Math.Abs(PagePosition - page) < 0.01) && !Dragging &&
        mode != OverviewMode.Desktop;

    /// <summary>
    /// 悬停框、关闭按钮与 GDI 画的窗口标题显不显示：同 <see cref="CardsClickable"/>，还要补位落定——它们不逐帧跟着窗口走
    /// （所以桌面条展开、翻页、放大进入别的桌面时窗口区域在动，也不显示）。共享缩略图下的标题由渲染线程逐帧跟着窗口画，不归它管。
    /// </summary>
    public bool LabelsShown(int page, OverviewMode mode) => CardsClickable(page, mode) && Relayout >= 0.999;

    /// <summary>窗口 <paramref name="windowId"/> 在总览里关掉后的淡出；不是关掉的窗口为 null（零分配）。</summary>
    public ClosedWindowFade? ClosedFadeOf(long windowId)
    {
        if (ClosedWindows is { } fades)
            for (int k = fades.Length - 1; k >= 0; k--)
                if (fades[k].WindowId == windowId) return fades[k];
        return null;
    }

    /// <summary>窗口 <paramref name="windowId"/> 在总览里点了关、还在等它关掉（零分配）。</summary>
    public bool IsClosing(long windowId)
    {
        if (ClosingWindows is { } closing)
            foreach (long id in closing)
                if (id == windowId) return true;
        return false;
    }
}

/// <summary>
/// 窗口总览：手势 → 连续进度（0 = 收起，1 = 展开）→ 画面。
/// <list type="bullet">
/// <item>朝展开方向（上 / 右）开始的手势才从收起态接管；展开态下反向滑动跟手收起，同向滑动是橡皮筋越界。</item>
/// <item>手指在板上只跟随；松手才按投影落点决定展开或收起，并以松手速度驱动弹簧。动画中可随时被新手势接管。</item>
/// <item>收起时指针下的窗口逐渐放大，松手后它成为前台（macOS 行为）。</item>
/// <item>桌面条：指针移到顶部展开；点另一个桌面时真实桌面立刻切换，覆盖层把那个桌面的缩略图放大到全屏后撤掉（macOS 调度中心）。</item>
/// <item>总览里四指横滑（<see cref="DesktopSwipe"/>）：留在总览里，窗口区域 1:1 跟手横向滑到相邻桌面那一页（各桌面各排一页），
/// 松手按投影决定停在哪一页，首尾橡皮筋；换页时真实桌面立刻切换（macOS 调度中心）。</item>
/// <item>收起态下沿收起方向滑（三指下滑）：应用窗口视图（<see cref="OverviewMode.App"/>），只平铺当前程序的窗口；
/// 它的展开方向是下、收起是上（macOS App Exposé）。宿主在 <see cref="IOverviewHost.Show"/> 里按 <see cref="Mode"/> 准备场景。</item>
/// <item>拖动窗口（<see cref="BeginDrag"/>）：窗口跟着指针走，移到桌面条上缩成缩略图大小；放到别的桌面上就飞进那个缩略图，
/// 其余窗口补位（<see cref="OverviewScene.Without"/>）；放在别处就飞回原位（macOS 调度中心）。</item>
/// </list>
/// 线程：IGestureTarget 方法在输入线程；<see cref="Sample"/> / <see cref="WindowRects"/> 在渲染线程；
/// <see cref="SetScene"/>、<see cref="SetHovered"/>、<see cref="Toggle"/> 等在 UI 线程。宿主回调都在锁外发出。
/// </summary>
public sealed class OverviewController : IGestureTarget
{
    private const double SettleEpsilon = 1e-3;
    private const long RelayoutVelocityStepUs = 1_000; // 估补位速度的差分步长

    private readonly IOverviewHost _host;
    private readonly Func<OverviewConfig> _config;
    private readonly object _gate = new();
    private readonly InteractiveTransition _transition;
    private readonly InteractiveTransition _bar = new(0, 1, 0) { Spring = new(0.28, 1.0) };
    private readonly InteractiveTransition _barPin = new(0, 1, 1) { Spring = new(0.28, 1.0) }; // 一直展开的桌面条「长出来」的程度：会话中途才换成这个样子时从 0 走到 1，平时停在 1
    private readonly InteractiveTransition _zoom = new(0, 1, 0) { Spring = new(0.32, 1.0) };
    private volatile OverviewScene _scene = OverviewScene.Empty;
    private volatile DesktopBarState _desktops = DesktopBarState.Empty;
    private int _zoomDesktop = -1;
    private readonly InteractiveTransition _pager = new(0, 0, 0) { OverscrollBelow = 0.12, OverscrollAbove = 0.12 };
    private volatile IReadOnlyList<OverviewScene> _pages = []; // 每个桌面一页（下标 = 桌面下标）；没有时只有 _scene
    private volatile int _page = -1; // 当前页（= 当前桌面）
    private bool _pagerTracking;
    private bool _pagerIgnoring;
    private int _pageAtBegin;
    private double _pageTravelMm = 55;
    private readonly InteractiveTransition _relayout = new(0, 1, 1) { Spring = new(0.32, 1.0) };
    private RelayoutSegment _segment = NoSegment; // 这一段补位（锁内改；中键 / 右键回看瞄准时的画面用）
    private RelayoutSegment? _previousSegment; // 这一段起步时上一段还在动：上一段（场景是起步前一刻的）；否则为 null
    private readonly InteractiveTransition _dragShrink = new(0, 1, 0) { Spring = new(0.25, 1.0) };
    private readonly InteractiveTransition _drop = new(0, 1, 0) { Spring = new(0.3, 1.0) };
    private DragStage _drag;
    private int _dragIndex = -1;
    private double _dragX, _dragY; // 指针位置
    private double _grabX, _grabY; // 按下处在窗口里的相对位置（0 ~ 1）
    private double _dragW, _dragH, _smallW, _smallH; // 平铺位大小 / 在桌面条上缩到的大小
    private RectD _dropFrom;
    private RectD? _dropInto; // 放到别的桌面：飞到这里并淡出；null = 飞回原位
    private ClosedWindowFade[] _closedFades = []; // 在总览里关掉、在原位淡出的窗口（UI 线程整体替换，渲染线程取样）
    private long[] _closeRequested = []; // 在总览里点了关、还没发现关掉的窗口：不画阴影（UI 线程整体替换，渲染线程取样）

    // 拖动桌面缩略图（UI 线程改；渲染线程取样）。_desktopDragSource ≥ 0 ⇔ _desktopStage ≠ None
    private DesktopDragStage _desktopStage;
    private int _desktopDragSource = -1, _desktopDragTarget = -1;
    private double _desktopDragX, _desktopDragY, _desktopDragGrabX, _desktopDragGrabY;
    private DesktopReorderMotion? _desktopMotion;
    private SpringAnimation _desktopFly; // 松手后被拖的缩略图飞到槽位：0 → 1
    private bool _desktopCommitted; // 系统已按新顺序排好：动画落定后要由宿主重建桌面条，不能在渲染线程自己结束预览
    private bool _desktopSettledSent; // 已通知宿主（只通知一次）

    private enum DragStage
    {
        None,
        Dragging,
        Dropping,
    }

    private enum DesktopDragStage
    {
        None,

        /// <summary>跟着指针，其余桌面实时让位。</summary>
        Dragging,

        /// <summary>松手了，被拖的缩略图飞向目标槽位，等系统排序返回。</summary>
        Moving,

        /// <summary>系统已返回（或取消了）：等动画落定后结束预览。</summary>
        Settling,
    }

    private volatile OverviewMode _mode;
    private bool _visible;
    private bool _prewarming;
    private bool _tracking;
    private bool _ignoring;
    private bool _closingGesture;
    private bool _openPending;
    private double _openTarget = 1;
    private double _travelMm = 30;
    private double _valueAtBegin;
    private long? _hovered;
    private long? _focusTarget;

    public OverviewController(IOverviewHost host, Func<OverviewConfig> config)
    {
        _host = host;
        _config = config;
        _transition = new InteractiveTransition(0, 1, 0) { Spring = config().Spring.ToParameters() };
        DesktopSwipe = new DesktopSwipeTarget(this);
        DesktopGesture = new DesktopGestureTarget(this);
    }

    /// <summary>
    /// 显示桌面手势（默认四指上下）：下滑显示桌面；桌面已显示时上滑把窗口拉回来，否则上滑打开窗口总览。
    /// 总览已展开时与总览手势一样（跟手收起 / 越界）。
    /// </summary>
    public IGestureTarget DesktopGesture { get; }

    /// <summary>宿主提供：此刻桌面是否处于「显示桌面」状态（上次显示桌面最小化的窗口都还最小化着）。输入线程调用，必须很快。</summary>
    public Func<bool>? DesktopShown { get; set; }

    /// <summary>总览展开时，切桌面的手势（四指横滑）改由它处理：在总览里跟手预览并切到相邻桌面。</summary>
    public IGestureTarget DesktopSwipe { get; }

    /// <summary>当前页的场景（有多页时随翻页变化；收起、选窗口、命中测试都按它）。</summary>
    public OverviewScene Scene
    {
        get
        {
            var pages = _pages;
            int page = _page;
            return page >= 0 && page < pages.Count ? pages[page] : _scene;
        }
    }

    /// <summary>各桌面的页（下标 = 桌面下标；没有多页时为空）。</summary>
    public IReadOnlyList<OverviewScene> Pages => _pages;

    /// <summary>当前页（= 当前桌面下标，-1 = 没有多页）。</summary>
    public int Page => _page;

    /// <summary>已经展开并停在展开态（没有手势在跟、没有在收起或放大进入别的桌面）。</summary>
    public bool IsSettledOpen
    {
        get
        {
            lock (_gate) return _visible && !_tracking && !_pagerTracking && _zoomDesktop < 0 && _transition.Target >= 1 - SettleEpsilon;
        }
    }

    /// <summary>本次（或上一次）展开的形态；只在收起态下随新的展开改变。</summary>
    public OverviewMode Mode => _mode;

    public bool IsVisible
    {
        get { lock (_gate) return _visible; }
    }

    /// <summary>某时刻的进度（只读，不推进动画状态；UI 线程做命中测试用）。</summary>
    public double ProgressAt(long hostUs) => _transition.Peek(hostUs);

    public DesktopBarState Desktops => _desktops;

    /// <summary>宿主预热完成后提供场景（整体替换）。</summary>
    public void SetScene(OverviewScene scene)
    {
        _scene = scene;
        _pages = [];
        _page = -1;
    }

    /// <summary>
    /// 宿主预热时提供每个桌面的页（<paramref name="pages"/>[<paramref name="current"/>] 就是当前桌面的场景）。
    /// 有两页以上时总览里四指横滑可以翻页。
    /// </summary>
    public void SetPages(IReadOnlyList<OverviewScene> pages, int current)
    {
        _scene = current >= 0 && current < pages.Count ? pages[current] : OverviewScene.Empty;
        _pager.SetRange(0, Math.Max(0, pages.Count - 1), 0);
        _pager.SnapTo(Math.Max(0, current));
        _pages = pages;
        _page = current;
    }

    /// <summary>宿主预热时提供桌面条内容（没有虚拟桌面服务时为 <see cref="DesktopBarState.Empty"/>）。</summary>
    public void SetDesktops(DesktopBarState desktops) => _desktops = desktops;

    /// <summary>某时刻桌面条的展开程度（只读，UI 线程命中测试用）。</summary>
    public double BarExpansionAt(long hostUs) => BarAt(hostUs);

    /// <summary>
    /// 桌面条此刻的展开程度：一直展开的样式（#15）跟着总览的展开进度走（随总览一起展开、收起，手势里也跟手），
    /// 其余样式按悬停的弹簧。
    /// </summary>
    private double BarAt(long hostUs) => EffectiveBar(_desktops.Style, _bar.Peek(hostUs), _transition.Peek(hostUs), _barPin.Peek(hostUs));

    private static double EffectiveBar(DesktopBarStyle style, double hover, double progress, double pin)
        => style == DesktopBarStyle.Expanded ? Math.Clamp(progress, 0, 1) * pin : hover;

    /// <summary>
    /// 锁内：换桌面条的内容与样子，展开程度在换的那一刻不跳。换成一直展开的：从此刻的展开程度长到整条；
    /// 从一直展开换成另外两种：指针在桌面条上（<paramref name="hovered"/>）就先展开着，离开再收起，否则现在就收起。
    /// </summary>
    private void SwitchBar(DesktopBarState next, bool hovered, long hostUs)
    {
        var old = _desktops;
        double shown = BarAt(hostUs);
        if (next.Count == 0) _bar.SnapTo(0);
        else if (old.Count == 0)
        {
            // 之前没有桌面条：从收起的样子开始
            _bar.SnapTo(0);
            if (next.Style == DesktopBarStyle.Expanded)
            {
                _barPin.SnapTo(0);
                _barPin.AnimateTo(1, hostUs);
            }
        }
        else if (next.Style == DesktopBarStyle.Expanded && old.Style != DesktopBarStyle.Expanded)
        {
            _barPin.SnapTo(shown / Math.Max(1e-3, Math.Clamp(_transition.Peek(hostUs), 0, 1)));
            _barPin.AnimateTo(1, hostUs);
            _bar.SnapTo(0);
        }
        else if (next.Style != DesktopBarStyle.Expanded && old.Style == DesktopBarStyle.Expanded)
        {
            _bar.SnapTo(shown);
            _bar.AnimateTo(hovered ? 1 : 0, hostUs);
        }
        _desktops = next;
    }

    /// <summary>
    /// 总览开着时桌面条该换个样子了（UI 线程，#25）：桌面从一个变成两个、或者删到只剩一个。窗口区域按 <paramref name="areas"/>（带新的桌面条几何）重新排版，
    /// 当前页从此刻画面上的位置过渡过去，其余各页不在屏幕上、直接排好；桌面条的展开程度也从此刻接着走。
    /// <paramref name="hovered"/>：指针此刻在桌面条上（刚点了「+」或「×」）。
    /// 正在跟手、收起、放大进入别的桌面、拖动桌面时不换（返回 false），宿主过一会儿再试。
    /// 各页与新的桌面列表对不上（刚增删过桌面）没有关系，宿主随后按新列表重排各页（<see cref="SetPages"/>）。
    /// </summary>
    public bool RestyleBar(DesktopBarState next, IReadOnlyList<OverviewArea> areas, bool hovered, long hostUs)
    {
        lock (_gate)
        {
            if (!CanRestyleBarLocked) return false;
            var before = Scene;
            double expansion = BarAt(hostUs);
            var (relayout, velocity) = RelayoutMotion(hostUs);
            SwitchBar(next, hovered, hostUs);
            var after = before.Rearrange(areas, expansion, relayout, animate: true);
            int current = _page;
            var pages = _pages;
            for (int k = 0; k < pages.Count; k++)
                if (k != current) ReplaceScene(k, pages[k].Rearrange(areas));
            ReplaceScene(current, after);
            RestartRelayout(before, after, velocity, hostUs);
            return true;
        }
    }

    /// <summary>此刻能不能换桌面条的样子（<see cref="RestyleBar"/>）。</summary>
    public bool CanRestyleBar
    {
        get { lock (_gate) return CanRestyleBarLocked; }
    }

    private bool CanRestyleBarLocked => _visible && !_tracking && !_pagerTracking && _zoomDesktop < 0 && _desktopDragSource < 0 &&
        _mode != OverviewMode.Desktop && _transition.Target >= 1 - SettleEpsilon;

    /// <summary>
    /// 收在顶边的桌面条（<see cref="DesktopBarStyle.Hidden"/>）正在展开或已经展开（指针碰到过顶边）：判断指针还在不在桌面条上时按展开后的整条算，
    /// 否则刚开始展开那一下只有顶边上很窄一条，指针跟着往下移就会又收回去。
    /// 其余样式照旧按此刻展开到哪里算（桌面名那一排展开途中指针移到下面的窗口上，桌面条收回，与以前一样）。
    /// </summary>
    public bool BarOpening
    {
        get { lock (_gate) return _desktops.Style == DesktopBarStyle.Hidden && _desktops.Count > 0 && _bar.Target >= 1; }
    }

    /// <summary>
    /// 指针进入 / 离开桌面条（UI 线程）。只在完全展开、没有在收起或放大进入桌面时展开；离开时总是收回。
    /// 一直展开的样式不随悬停变化。
    /// </summary>
    public void SetBarHovered(bool hovered, long hostUs)
    {
        lock (_gate)
        {
            if (_desktops.Style == DesktopBarStyle.Expanded) return;
            if (hovered && (!_visible || _tracking || _zoomDesktop >= 0 || _transition.Target < 1 - SettleEpsilon || _desktops.Count == 0)) return;
            if (_bar.Target == (hovered ? 1 : 0)) return;
            _bar.AnimateTo(hovered ? 1 : 0, hostUs);
        }
    }

    /// <summary>
    /// 点了桌面条上的第 <paramref name="index"/> 个桌面（UI 线程）。当前桌面：照常收起；
    /// 别的桌面：宿主立刻切换真实桌面，覆盖层播放放大进入，落定后撤层。
    /// </summary>
    public void GoToDesktop(int index, long hostUs)
    {
        bool current;
        lock (_gate)
        {
            if (!_visible || _zoomDesktop >= 0 || _desktopDragSource >= 0 || index < 0 || index >= _desktops.Count) return;
            current = index == _desktops.Current;
            if (!current)
            {
                _zoomDesktop = index;
                _focusTarget = null;
                _zoom.AnimateTo(1, hostUs);
            }
        }
        if (current) Close(null, hostUs);
        else _host.SwitchDesktop(index);
    }

    // ---------- 拖动桌面缩略图（UI 线程） ----------

    /// <summary>正在拖动桌面、松手后等待系统排序，或排序动画还没落定（桌面条还按预览顺序画）。</summary>
    public bool IsDesktopDragging
    {
        get { lock (_gate) return _desktopDragSource >= 0; }
    }

    /// <summary>开始拖动第 <paramref name="index"/> 个桌面；<paramref name="thumb"/> 是按下时的缩略图位置。</summary>
    public bool BeginDesktopDrag(int index, double x, double y, RectD thumb, long hostUs)
    {
        lock (_gate)
        {
            if (!_visible || _mode == OverviewMode.Desktop || _tracking || _pagerTracking || _zoomDesktop >= 0 || _drag != DragStage.None ||
                _desktopDragSource >= 0 || index < 0 || index >= _desktops.Count || thumb.IsEmpty || BarAt(hostUs) < 0.5) return false;
            if (_transition.Target < 1 - SettleEpsilon || _transition.Peek(hostUs) < 1 - 0.02) return false;
            if (_page >= 0 && Math.Abs(_pager.Peek(hostUs) - _page) > 0.01) return false;
            _desktopDragSource = _desktopDragTarget = index;
            _desktopDragX = x;
            _desktopDragY = y;
            _desktopDragGrabX = Math.Clamp((x - thumb.Left) / thumb.Width, 0, 1);
            _desktopDragGrabY = Math.Clamp((y - thumb.Top) / thumb.Height, 0, 1);
            _desktopStage = DesktopDragStage.Dragging;
            _desktopMotion = DesktopReorderMotion.Identity(_desktops.Count, hostUs);
            _desktopCommitted = _desktopSettledSent = false;
            _hovered = null;
            if (_bar.Target != 1) _bar.AnimateTo(1, hostUs);
            return true;
        }
    }

    /// <summary>拖动中更新指针与目标槽位；其他桌面按目标位置实时让位。</summary>
    public void DragDesktopTo(double x, double y, DesktopBarGeometry bar, long hostUs)
    {
        lock (_gate)
        {
            if (_desktopStage != DesktopDragStage.Dragging || _desktopMotion is not { } motion || bar.Count != _desktops.Count ||
                bar.Count != motion.Count) return;
            _desktopDragX = x;
            _desktopDragY = y;
            double width = bar.Thumbs[_desktopDragSource].Width;
            double center = x - _desktopDragGrabX * width + width / 2;
            int target = DesktopBarReorder.Target(bar, _desktopDragSource, center);
            if (target != _desktopDragTarget)
            {
                _desktopDragTarget = target;
                _desktopMotion = motion.Retarget(_desktopDragSource, target, hostUs, snap: _desktopDragSource);
            }
            if (_bar.Target != 1) _bar.AnimateTo(1, hostUs);
        }
    }

    /// <summary>
    /// 松手：被拖的缩略图开始飞向目标槽位，返回排序参数。宿主随后必须调用 <see cref="CompleteDesktopMove"/>
    /// （系统排序返回时；不排序时立刻以失败调用，缩略图飞回原位）。
    /// </summary>
    public DesktopBarMove? DropDesktop(long hostUs)
    {
        lock (_gate)
        {
            if (_desktopStage != DesktopDragStage.Dragging) return null;
            _desktopStage = DesktopDragStage.Moving;
            _desktopFly = new SpringAnimation(DesktopReorderMotion.FlySpring, 0, 1, 0, hostUs);
            return new DesktopBarMove(_desktopDragSource, _desktopDragTarget);
        }
    }

    /// <summary>
    /// 系统排序返回（UI 线程）。成功：动画落定后由 <see cref="IOverviewHost.DesktopReorderSettled"/> 通知宿主收尾；
    /// 返回 true 表示动画此刻已经落定、预览已结束，调用方紧接着按新顺序重建桌面条。
    /// 失败（或没有排序）：所有桌面弹回原位，落定后自行结束预览。过时的结果（已撤层、换了一次拖动）什么也不做。
    /// </summary>
    public bool CompleteDesktopMove(DesktopBarMove move, bool success, long hostUs)
    {
        lock (_gate)
        {
            if (_desktopStage != DesktopDragStage.Moving || _desktopDragSource != move.From || _desktopDragTarget != move.To ||
                _desktopMotion is not { } motion) return false;
            _desktopStage = DesktopDragStage.Settling;
            if (!success)
            {
                _desktopDragTarget = _desktopDragSource;
                _desktopMotion = motion.Retarget(_desktopDragSource, _desktopDragSource, hostUs);
                return false;
            }
            _desktopCommitted = true;
            if (!_desktopFly.Sample(hostUs).Settled || !motion.IsSettled(hostUs)) return false;
            ClearDesktopDrag();
            return true;
        }
    }

    /// <summary>拖动中取消（Esc、捕获丢失）：被拖的缩略图飞回原位，其余桌面弹回。</summary>
    public void CancelDesktopDrag(long hostUs)
    {
        if (DropDesktop(hostUs) is { } move) CompleteDesktopMove(move, success: false, hostUs);
    }

    /// <summary>
    /// 收到 <see cref="IOverviewHost.DesktopReorderSettled"/> 后（UI 线程）：结束已经由系统排好的预览。
    /// 返回 true 时调用方紧接着按新顺序重建桌面条（中间不能隔帧，否则会闪回旧顺序）。
    /// </summary>
    public bool FinishSettledDesktopMove()
    {
        lock (_gate)
        {
            if (_desktopStage != DesktopDragStage.Settling || !_desktopCommitted) return false;
            ClearDesktopDrag();
            return true;
        }
    }

    /// <summary>
    /// 按下时排序动画还没落定（UI 线程）：跳到终点、结束预览，这次按下照常处理。返回 false = 还在拖动或等系统排序，这次按下不接受。
    /// <paramref name="refresh"/> = 系统已按新顺序排好，调用方要紧接着重建桌面条。
    /// </summary>
    public bool SkipDesktopDragAnimation(out bool refresh)
    {
        lock (_gate)
        {
            refresh = false;
            if (_desktopStage == DesktopDragStage.None) return true;
            if (_desktopStage != DesktopDragStage.Settling) return false;
            refresh = _desktopCommitted;
            ClearDesktopDrag();
            return true;
        }
    }

    /// <summary>立刻结束拖动预览（撤层、场景作废）。</summary>
    public void FinishDesktopDrag()
    {
        lock (_gate) ClearDesktopDrag();
    }

    /// <summary>
    /// 落定动画途中来了手势 / 翻页（任意线程）：动画跳到终点，不让这次输入等它。没排成的直接结束预览（与不拖时的画面一致）；
    /// 排好了的停在新顺序上，像自然落定一样通知宿主收尾，返回 true：在宿主按新顺序重建之前，各页还是旧顺序。
    /// </summary>
    private bool SkipDesktopSettle(long hostUs)
    {
        bool notify, waiting;
        lock (_gate)
        {
            if (_desktopStage != DesktopDragStage.Settling || _desktopMotion is not { } motion) return false;
            notify = !_desktopSettledSent;
            waiting = _desktopCommitted;
            if (!waiting) ClearDesktopDrag();
            else
            {
                _desktopFly = new SpringAnimation(DesktopReorderMotion.FlySpring, 1, 1, 0, hostUs);
                _desktopMotion = motion.Snap(hostUs);
                _desktopSettledSent = true;
            }
        }
        if (notify) _host.DesktopReorderSettled();
        return waiting;
    }

    /// <summary>鼠标正拖着桌面，或松手后在等系统排序：别的输入要等它（落定动画不用等，见 <see cref="SkipDesktopSettle"/>）。</summary>
    private bool DesktopDragHolds => _desktopStage is DesktopDragStage.Dragging or DesktopDragStage.Moving;

    private void ClearDesktopDrag()
    {
        _desktopStage = DesktopDragStage.None;
        _desktopDragSource = _desktopDragTarget = -1;
        _desktopMotion = null;
        _desktopCommitted = _desktopSettledSent = false;
    }

    // ---------- 拖动窗口（UI 线程） ----------

    /// <summary>正在拖动或放下途中（关掉的窗口在淡出不算）。</summary>
    public bool IsDragging
    {
        get { lock (_gate) return _drag != DragStage.None; }
    }

    /// <summary>
    /// 开始拖动当前页的窗口 <paramref name="windowId"/>，指针在 (<paramref name="x"/>, <paramref name="y"/>)。
    /// <paramref name="small"/> 是它移到桌面条上时缩到的大小（只用宽高）。只在总览完全展开、没有手势 / 翻页 / 放大进入时可以开始。
    /// </summary>
    public bool BeginDrag(long windowId, double x, double y, RectD small, long hostUs)
    {
        lock (_gate)
        {
            // 关掉的窗口还在淡出、其余窗口还在补位时也可以拖：从此刻画面上的位置拖起（补位接着走）
            if (!_visible || _tracking || _pagerTracking || _zoomDesktop >= 0 || _drag != DragStage.None || _desktopDragSource >= 0) return false;
            if (_transition.Target < 1 - SettleEpsilon || _transition.Peek(hostUs) < 1 - 0.02) return false;
            if (_page >= 0 && Math.Abs(_pager.Peek(hostUs) - _page) > 0.01) return false;
            var scene = Scene;
            int index = scene.IndexOf(windowId);
            if (index < 0 || scene.IsRemoved(index)) return false;
            var tile = scene.Tile(index, BarAt(hostUs), _relayout.Peek(hostUs));
            _drag = DragStage.Dragging;
            _dragIndex = index;
            _dragX = x;
            _dragY = y;
            _grabX = Math.Clamp((x - tile.Left) / Math.Max(1, tile.Width), 0, 1);
            _grabY = Math.Clamp((y - tile.Top) / Math.Max(1, tile.Height), 0, 1);
            _dragW = tile.Width;
            _dragH = tile.Height;
            _smallW = Math.Min(small.Width, tile.Width);
            _smallH = Math.Min(small.Height, tile.Height);
            _dragShrink.SnapTo(0);
            _hovered = null;
            return true;
        }
    }

    /// <summary>拖动中指针移动；<paramref name="overBar"/>：指针在桌面条上（窗口缩小）。</summary>
    public void DragTo(double x, double y, bool overBar, long hostUs)
    {
        lock (_gate)
        {
            if (_drag != DragStage.Dragging) return;
            _dragX = x;
            _dragY = y;
            if (_dragShrink.Target != (overBar ? 1 : 0)) _dragShrink.AnimateTo(overBar ? 1 : 0, hostUs);
        }
    }

    /// <summary>
    /// 松开：<paramref name="into"/> 非空表示放到了别的桌面——窗口飞到那里（桌面条缩略图里它的位置）并淡出，
    /// 当前页移走它、其余窗口补位，返回移走后的当前页场景；为 null 时窗口飞回原位，返回 null。
    /// </summary>
    public OverviewScene? EndDrag(RectD? into, long hostUs)
    {
        lock (_gate)
        {
            if (_drag != DragStage.Dragging) return null;
            _dropFrom = DragRect(_dragShrink.Peek(hostUs));
            _dropInto = into;
            _drag = DragStage.Dropping;
            _drop.SnapTo(0);
            _drop.AnimateTo(1, hostUs);
            if (into is null) return null;
            var before = Scene;
            var (relayout, velocity) = RelayoutMotion(hostUs);
            var next = before.Without(_dragIndex, relayout);
            ReplaceScene(_page, next);
            RestartRelayout(before, next, velocity, hostUs);
            return next;
        }
    }

    /// <summary>
    /// 总览展开停稳时直接换成应用窗口视图（UI 线程）：<paramref name="focused"/> 是 <see cref="OverviewScene.Focus"/>（animate）的结果，
    /// 选中程序的窗口从现在的平铺位重排过去、其余淡出；之后按应用窗口视图收起（三指上滑）。
    /// 关掉的窗口还在淡出、其余窗口还在补位时也可以换：<paramref name="focused"/> 按 relayoutAt = <see cref="RelayoutAt"/>(<paramref name="hostUs"/>) 建，
    /// 从此刻画面上的位置重排过去，接着补位的势头。
    /// <paramref name="desktops"/>：应用窗口视图里的桌面条（#26；null = 没有桌面条）。桌面条从此刻的展开程度接着走，
    /// 所以 <paramref name="focused"/> 要按 barExpansion = <see cref="BarExpansionAt"/>(<paramref name="hostUs"/>) 建。
    /// 没有在拖动、翻页、放大进入时才换（宿主另外保证没有翻到别的桌面那一页）；返回是否换了。
    /// </summary>
    public bool FocusApp(OverviewScene focused, long hostUs, DesktopBarState? desktops = null)
    {
        lock (_gate)
        {
            if (!_visible || _tracking || _pagerTracking || _zoomDesktop >= 0 || _transition.Target < 1 - SettleEpsilon || _mode != OverviewMode.All ||
                _drag != DragStage.None || _desktopDragSource >= 0) return false;
            var before = Scene;
            var (_, velocity) = RelayoutMotion(hostUs);
            SwitchBar(desktops ?? DesktopBarState.Empty, hovered: false, hostUs);
            _mode = OverviewMode.App;
            _scene = focused;
            _pages = [];
            _page = -1;
            _hovered = null;
            RestartRelayout(before, focused, velocity, hostUs);
            return true;
        }
    }

    /// <summary>
    /// 应用窗口视图停稳时回到窗口总览（UI 线程）：<paramref name="all"/> 是 <see cref="OverviewScene.ReturnFrom"/> 的结果
    /// （relayoutAt = <see cref="RelayoutAt"/>(<paramref name="hostUs"/>)，barExpansion 同理，见 <see cref="FocusApp"/>）。
    /// <paramref name="desktops"/>：总览里的桌面条（null = 不变）。宿主随后重新提供各页（<see cref="SetPages"/>）。返回是否换了。
    /// </summary>
    public bool UnfocusApp(OverviewScene all, long hostUs, DesktopBarState? desktops = null)
    {
        lock (_gate)
        {
            if (!_visible || _tracking || _zoomDesktop >= 0 || _transition.Target < 1 - SettleEpsilon || _mode != OverviewMode.App || _drag != DragStage.None ||
                _desktopDragSource >= 0) return false;
            var before = Scene;
            var (_, velocity) = RelayoutMotion(hostUs);
            if (desktops is not null) SwitchBar(desktops, hovered: false, hostUs);
            _mode = OverviewMode.All;
            _scene = all;
            _pages = [];
            _page = -1;
            _hovered = null;
            RestartRelayout(before, all, velocity, hostUs);
            return true;
        }
    }

    /// <summary>
    /// 某时刻的补位进度（只读，UI 线程用）：补位途中换视图时，新场景按它建（<see cref="OverviewScene.Focus"/> /
    /// <see cref="OverviewScene.ReturnFrom"/> 的 relayoutAt），从此刻画面上的位置重排过去。
    /// </summary>
    public double RelayoutAt(long hostUs) => _relayout.Peek(hostUs);

    /// <summary>
    /// 中键 / 右键松开前大约多久在瞄准（微秒）：鼠标按下到松开、三指轻点落指到抬起（最长 200ms）都在这个量级。
    /// 见 <see cref="WindowToCloseAt"/>。
    /// </summary>
    public const long AimUs = 150_000;

    /// <summary>
    /// 中键 / 右键在 (<paramref name="x"/>, <paramref name="y"/>) 松开时关哪个窗口（UI 线程）：指针下此刻画着的窗口，而且 <see cref="AimUs"/> 之前指针下也是它。
    /// 补位途中卡片在移动，瞄准时指针下的窗口可能刚滑走、换成了滑过来的另一个（或者刚滑过来、之前那里是空处）——这一下不算，宁可不关也不关错。
    /// 补位落定后两个时刻一样，就是指针下的窗口。没有返回 null。
    /// 只看补位：展开进度与桌面条按此刻（中键 / 右键关窗本来就只在展开、桌面条收起时可用，见 <see cref="OverviewFrame.CardsClickable"/>）。
    /// </summary>
    public long? WindowToCloseAt(double x, double y, long hostUs)
    {
        lock (_gate)
        {
            var scene = Scene;
            double progress = _transition.Peek(hostUs), bar = BarAt(hostUs);
            int index = scene.HitTest(x, y, progress, bar, _relayout.Peek(hostUs));
            if (index < 0) return null;
            long id = scene.Windows[index].Id;
            return AimedAt(x, y, hostUs - AimUs, progress, bar) == id ? id : null;
        }
    }

    /// <summary>
    /// 锁内：<paramref name="aimUs"/> 时 (<paramref name="x"/>, <paramref name="y"/>) 处画着的窗口（没有为 null）。
    /// 补位在那之后重新起步过的：起步时其余窗口是静止的，就是起步那一刻的位置（这一段的进度 0）；起步时上一段还在动（接连关窗、补位途中换视图），
    /// 按上一段在那时的场景与进度算（每段都是同一个弹簧从 0 起步，按起步时刻与初速度就能算出任一时刻的进度）。
    /// 再往前推不出来（瞄准之后补位接连在动着重新起步了两次以上）时也为 null。
    /// </summary>
    private long? AimedAt(double x, double y, long aimUs, double progress, double bar)
    {
        var scene = Scene;
        double relayout = _relayout.Peek(aimUs); // 这一段起步之前的时刻得到起点 0
        if (aimUs < _segment.StartUs && _segment.FromMoving)
        {
            if (_previousSegment is not { } previous || (aimUs < previous.StartUs && previous.FromMoving)) return null;
            scene = previous.Scene;
            relayout = new SpringAnimation(_relayout.Spring, 0, 1, previous.V0, previous.StartUs).Sample(aimUs).Value;
        }
        int index = scene.HitTest(x, y, progress, bar, relayout);
        return index >= 0 ? scene.Windows[index].Id : null;
    }

    /// <summary>
    /// 左键在 (<paramref name="x"/>, <paramref name="y"/>) 按下（<paramref name="hostUs"/>）时点中了什么（UI 线程，按那一刻画面上的位置）：
    /// 卡片（Card），没点中卡片时是哪个窗口的标题行（Label）。都是窗口 id——松开时在那时的场景里按 id 找：
    /// 按住期间可能有窗口被移走、其余窗口重新补位，松开时再按位置找，可能找到别的窗口或空处（点空处会收起总览）。
    /// 先认卡片（同悬停）：落定后两者不重叠，补位途中别的窗口的标题行可能正扫过这张卡片。
    /// </summary>
    public (long? Card, long? Label) ClickTargetAt(double x, double y, long hostUs)
    {
        lock (_gate)
        {
            var scene = Scene;
            double relayout = _relayout.Peek(hostUs);
            int index = scene.HitTest(x, y, _transition.Peek(hostUs), BarAt(hostUs), relayout);
            if (index >= 0) return (scene.Windows[index].Id, null);
            int label = scene.LabelHitTest(x, y, relayout);
            return (null, label >= 0 ? scene.Windows[label].Id : null);
        }
    }

    /// <summary>
    /// 宿主给窗口 <paramref name="windowId"/> 发了关闭命令（UI 线程）：从这一刻起它不画阴影（<see cref="OverviewFrame.ClosingWindows"/>），
    /// 直到发现它关掉了（<see cref="RemoveWindow"/>）、关闭被取消（<see cref="CloseCancelled"/>）或者总览收起。
    /// 程序收到关闭命令后几毫秒就可能隐藏窗口（实测控制台窗口约 15ms、Windows 终端约 26ms），比宿主发现得早：
    /// 这期间缩略图已经空了，阴影照画就露出垫在窗口下面的那部分阴影图（#20）。
    /// </summary>
    public void CloseRequested(long windowId)
    {
        lock (_gate)
        {
            if (!_visible || Array.IndexOf(_closeRequested, windowId) >= 0) return;
            _closeRequested = [.. _closeRequested, windowId]; // 整体替换（渲染线程拿着的那份不变）
        }
    }

    /// <summary>窗口 <paramref name="windowId"/> 没有关掉（弹出了「是否保存」之类的对话框、或者迟迟不关）：照常画阴影（UI 线程）。</summary>
    public void CloseCancelled(long windowId)
    {
        lock (_gate) ForgetCloseRequest(windowId);
    }

    /// <summary>点了关、还没发现关掉的窗口（<see cref="CloseRequested"/>）。数组只整体替换、不会被改，可以直接遍历。</summary>
    public long[] PendingCloses
    {
        get { lock (_gate) return _closeRequested; }
    }

    /// <summary>锁内：不再把它当成正在关的窗口。</summary>
    private void ForgetCloseRequest(long windowId)
    {
        if (Array.IndexOf(_closeRequested, windowId) >= 0) _closeRequested = [.. _closeRequested.Where(id => id != windowId)];
    }

    /// <summary>
    /// 窗口 <paramref name="windowId"/> 已经关掉（总览里点了关闭按钮）：马上从各页移走它（UI 线程）。
    /// <list type="bullet">
    /// <item>当前页：在原位缩小淡出（<see cref="ClosedWindowFade"/>），其余窗口从此刻画面上的位置补位；正在补位时接着原来的势头走，不顿一下。
    /// 连着关几个窗口时各自马上移走、同时淡出，不用等上一个落定。</item>
    /// <item>应用窗口视图里其他程序的窗口（排除的，本来就看不见）：只标成移走，回到总览时它不再淡入一个空缩略图。</item>
    /// <item>别的页（固定到所有桌面的窗口每页都有）：那一页不在屏幕上，直接移走、排到新位置。</item>
    /// </list>
    /// 正在拖动或放下别的窗口、正在翻页（另一页还在屏幕上，宿主的当前页也可能还没跟上）时移不了，返回 <see cref="WindowRemoval.Retry"/>，宿主过一会儿再试；
    /// 三指收起、放大进入别的桌面不挡。场景里已经没有它时返回默认值。
    /// </summary>
    public WindowRemoval RemoveWindow(long windowId, long hostUs)
    {
        lock (_gate)
        {
            if (!_visible) return default;
            int current = _page;
            var pages = _pages;
            var scene = Scene;
            int index = scene.IndexOf(windowId);
            bool here = index >= 0 && !scene.IsRemoved(index), elsewhere = false;
            for (int k = 0; k < pages.Count && !elsewhere; k++)
                elsewhere = k != current && pages[k].IndexOf(windowId) is int j and >= 0 && pages[k].IsPresent(j);
            if (!here && !elsewhere)
            {
                ForgetCloseRequest(windowId);
                return default; // 早已移走，或者不在场景里：不用再试
            }
            if (_drag != DragStage.None || _pagerTracking || (current >= 0 && Math.Abs(_pager.Peek(hostUs) - current) > 0.01))
                return new WindowRemoval(true, null, null); // 等着重试的这段时间照样不画阴影
            ForgetCloseRequest(windowId); // 之后按淡出画（同样不画阴影）

            var removed = new List<RemovedPage>();
            OverviewScene? after = null;
            if (here)
            {
                if (scene.IsPresent(index))
                {
                    var (relayout, velocity) = RelayoutMotion(hostUs);
                    var tile = scene.Tile(index, BarAt(hostUs), relayout);
                    // 整体替换（渲染线程拿着的那份不变）；落定了的不再留着
                    _closedFades = [.. _closedFades.Where(f => f.WindowId != windowId && !f.IsSettledAt(hostUs)), new ClosedWindowFade(windowId, tile, hostUs)];
                    after = scene.Without(index, relayout);
                    ReplaceScene(current, after);
                    RestartRelayout(scene, after, velocity, hostUs);
                }
                else
                {
                    after = scene.MarkRemoved(index); // 应用窗口视图里其他程序的窗口：其余窗口不动
                    ReplaceScene(current, after);
                }
                removed.Add(new RemovedPage(current, after));
            }
            for (int k = 0; k < pages.Count; k++)
            {
                if (k == current) continue;
                var page = pages[k];
                int i = page.IndexOf(windowId);
                if (i < 0 || !page.IsPresent(i)) continue;
                var next = page.Without(i, animate: false);
                ReplaceScene(k, next);
                removed.Add(new RemovedPage(k, next));
            }
            if (_hovered == windowId) _hovered = null;
            return new WindowRemoval(false, removed, after);
        }
    }

    /// <summary>
    /// 第 <paramref name="page"/> 页（桌面下标）加入一个窗口（从别的页拖到了那个桌面），返回它在那一页的场景下标；没有多页时返回 -1。
    /// 那一页不在屏幕上，直接排到新位置。
    /// </summary>
    public int AddToPage(int page, OverviewWindow window)
    {
        lock (_gate)
        {
            if (page < 0 || page >= _pages.Count || page == _page) return -1;
            var next = _pages[page].With(window);
            ReplaceScene(page, next);
            return next.Count - 1;
        }
    }

    private void ReplaceScene(int page, OverviewScene scene)
    {
        if (page >= 0 && page < _pages.Count)
        {
            var pages = _pages.ToArray();
            pages[page] = scene;
            _pages = pages;
            if (page == _page) _scene = scene;
        }
        else _scene = scene;
    }

    /// <summary>
    /// 锁内：补位此刻的进度与速度（每秒）。速度用只读的 Peek 往后取两点做二阶前向差分（不取起步之前的值：起步前是常数，会把速度估小）；
    /// 快落定时按 0（往后取的点可能已经落定、跳到了终点）。
    /// </summary>
    private (double Value, double Velocity) RelayoutMotion(long hostUs)
    {
        double p = _relayout.Peek(hostUs);
        if (p >= 0.995 || _relayout.Phase != TransitionPhase.Animating) return (p, 0);
        double p1 = _relayout.Peek(hostUs + RelayoutVelocityStepUs), p2 = _relayout.Peek(hostUs + 2 * RelayoutVelocityStepUs);
        return (p, (4 * p1 - 3 * p - p2) / (2 * RelayoutVelocityStepUs / 1e6));
    }

    /// <summary>
    /// 锁内：场景从 <paramref name="before"/> 换成了 <paramref name="next"/>（next 的旧位置 = 此刻画面上的位置），补位从 0 重新走到 1。
    /// 换之前补位还在走（速度 <paramref name="velocity"/>）时，新的补位带上初速度，让各窗口在画面上的速度尽量接上（按位移方向取最小二乘），
    /// 不会先停一下再起步；初速度不超过弹簧角频率，临界阻尼弹簧就不会越过终点。
    /// </summary>
    private void RestartRelayout(OverviewScene before, OverviewScene next, double velocity, long hostUs)
    {
        double v0 = 0;
        if (velocity > 0 && before.Count == next.Count)
        {
            double dot = 0, norm = 0, e = BarAt(hostUs); // 两个场景的桌面条样子可能不同（刚换过）：都按画面上的位置比
            for (int i = 0; i < next.Count; i++)
            {
                if (!next.IsPresent(i) || !before.IsPresent(i)) continue;
                // 画面速度：换之前 = velocity × (a1 − a0)，换之后 = v0 × (b1 − b0)
                RectD a0 = before.Tile(i, e, 0), a1 = before.Tile(i, e, 1), b0 = next.Tile(i, e, 0), b1 = next.Tile(i, e, 1);
                dot += Dot(a1, a0, b1, b0);
                norm += Dot(b1, b0, b1, b0);
            }
            if (norm > 1e-6) v0 = Math.Clamp(velocity * dot / norm, 0, 0.99 * _relayout.Spring.AngularFrequency);
        }
        // 记下这一段（与还在动的上一段），中键 / 右键回看瞄准时的画面用（AimedAt）
        bool moving = _relayout.Phase == TransitionPhase.Animating && _relayout.Peek(hostUs) < 1;
        _previousSegment = moving ? _segment with { Scene = before } : null;
        _segment = new RelayoutSegment(next, hostUs, v0, moving);
        _relayout.SnapTo(0);
        _relayout.AnimateTo(1, hostUs, v0);
    }

    /// <summary>
    /// 补位的一段（<see cref="RestartRelayout"/>）：从 <paramref name="StartUs"/> 起场景是 <paramref name="Scene"/>，补位进度是初速度 <paramref name="V0"/>、
    /// 从 0 走到 1 的弹簧。<paramref name="FromMoving"/>：起步时上一段还在动（起步之前的画面要按上一段算）。
    /// </summary>
    private readonly record struct RelayoutSegment(OverviewScene Scene, long StartUs, double V0, bool FromMoving);

    /// <summary>没有在补位（或者补位属于离开了的那一页）：起步之前的画面就是现在这样。</summary>
    private static readonly RelayoutSegment NoSegment = new(OverviewScene.Empty, long.MinValue, 0, false);

    /// <summary>两段位移 (a1 − a0)、(b1 − b0) 的内积（左、上、宽、高四个分量）。</summary>
    private static double Dot(RectD a1, RectD a0, RectD b1, RectD b0)
        => (a1.Left - a0.Left) * (b1.Left - b0.Left) + (a1.Top - a0.Top) * (b1.Top - b0.Top)
         + (a1.Width - a0.Width) * (b1.Width - b0.Width) + (a1.Height - a0.Height) * (b1.Height - b0.Height);

    /// <summary>锁内：换了一页。补位、关掉的窗口的淡出都只属于离开的那一页，新的一页不在补位。</summary>
    private void LeavePage()
    {
        _relayout.SnapTo(1);
        _segment = NoSegment;
        _previousSegment = null;
        _closedFades = [];
    }

    private static bool AllSettled(ClosedWindowFade[] fades, long hostUs)
    {
        foreach (var fade in fades)
            if (!fade.IsSettledAt(hostUs)) return false;
        return true;
    }

    private RectD DragRect(double shrink)
    {
        double w = _dragW + (_smallW - _dragW) * shrink, h = _dragH + (_smallH - _dragH) * shrink;
        return new RectD(_dragX - _grabX * w, _dragY - _grabY * h, w, h);
    }

    /// <summary>指针下的窗口（UI 线程根据鼠标位置更新）。</summary>
    public void SetHovered(long? windowId)
    {
        lock (_gate) _hovered = windowId;
    }

    // ---------- 手势（输入线程） ----------

    public void Prepare(long hostUs)
    {
        bool prewarm;
        lock (_gate)
        {
            prewarm = !_visible && !_prewarming;
            if (prewarm) _prewarming = true;
        }
        if (prewarm) _host.Prewarm();
    }

    public void Unprepare(long hostUs)
    {
        bool cancel;
        lock (_gate)
        {
            cancel = !_visible && _prewarming;
            if (cancel) _prewarming = false;
        }
        if (cancel) _host.CancelPrewarm();
    }

    public void Begin(in GestureEvent e) => Begin(e, desktopGesture: false);

    /// <param name="desktopGesture">显示桌面手势：收起态下下滑 = 显示桌面，上滑 = 拉回窗口（桌面已显示时）或打开总览。</param>
    private void Begin(in GestureEvent e, bool desktopGesture)
    {
        bool show = false, cancelPrewarm = false;
        bool restore = desktopGesture && !_visible && e.Direction == GestureDirection.Up && DesktopShown?.Invoke() == true;
        SkipDesktopSettle(e.HostTimeUs); // 桌面排序的落定动画不挡手势：跳到终点（排好了的由宿主在 UI 线程按新顺序重建，与手势无关）
        lock (_gate)
        {
            if (_zoomDesktop >= 0 || _pagerTracking || _drag == DragStage.Dragging || DesktopDragHolds)
            {
                _ignoring = true; // 正在放大进入别的桌面 / 正在翻页 / 鼠标正拖着窗口或桌面（或在等系统排序），等它落定
                return;
            }
            OverviewMode? open = null; // 收起态下这次手势要展开的形态（null = 不接管）
            if (!_visible)
            {
                if (desktopGesture)
                    open = e.Axis != GestureAxis.Vertical ? null
                        : e.Direction == GestureDirection.Down || restore ? OverviewMode.Desktop
                        : OverviewMode.All;
                else if (IsOpeningDirection(e)) open = OverviewMode.All;
                else if (e.Axis == GestureAxis.Vertical && _config().AppWindows) open = OverviewMode.App;
            }
            if (!_visible && open is null)
            {
                // 收起态下朝「收起」方向滑、又没开应用窗口视图：不是总览手势，放弃预热
                _ignoring = true;
                cancelPrewarm = _prewarming;
                _prewarming = false;
            }
            else
            {
                _ignoring = false;
                _openPending = false;
                if (!_visible)
                {
                    _mode = open!.Value;
                    _visible = true;
                    _closeRequested = [];
                    _prewarming = false;
                    show = true;
                    if (restore) _transition.SnapTo(1); // 窗口此刻都在屏幕外：从「完全展开」往回拉
                }
                _tracking = true;
                _travelMm = Math.Max(1, _config().TravelMm);
                _transition.BeginTracking(e.HostTimeUs);
                _valueAtBegin = _transition.Peek(e.HostTimeUs);
                _closingGesture = _valueAtBegin > 0.5;
                _focusTarget = null;
                if (_bar.Target != 0) _bar.AnimateTo(0, e.HostTimeUs); // 手势接管：桌面条先收回
                if (_page >= 0) _pager.SnapTo(_page); // 翻页动画还没播完就开始收起：先停到当前页
            }
        }
        if (cancelPrewarm) _host.CancelPrewarm();
        if (show) _host.Show();
    }

    public void Update(in GestureEvent e)
    {
        lock (_gate)
        {
            if (!_tracking) return;
        }
        _transition.Track(OpenAxisMm(e) / _travelMm);
    }

    public void End(in GestureEvent e)
    {
        bool closing = false;
        long? focus = null;
        lock (_gate)
        {
            if (_ignoring)
            {
                _ignoring = false;
                return;
            }
            if (!_tracking) return;
            _tracking = false;

            if (e.Phase == GesturePhase.Cancelled)
            {
                // 异常中止：回到手势开始前的端点，不按速度判断
                _transition.CancelTracking(_valueAtBegin >= 0.5 ? 1 : 0, e.HostTimeUs);
            }
            else
            {
                double target = _transition.Release(OpenAxisVelocity(e) / _travelMm, e.HostTimeUs);
                if (target <= SettleEpsilon)
                {
                    _focusTarget = _closingGesture ? _hovered : null;
                    closing = true;
                    focus = _focusTarget;
                    if (focus is { } f) ForgetCloseRequest(f); // 选中的窗口照常带着阴影飞回去（见 Close）
                }
            }
            _closingGesture = false;
        }
        if (closing) _host.Closing(focus);
    }

    // ---------- 非手势（UI 线程：热键、点击、Esc） ----------

    /// <summary>热键 / 托盘：收起态展开，展开态（或正在展开）收起。</summary>
    public void Toggle(long hostUs)
    {
        bool open;
        lock (_gate)
        {
            if (_zoomDesktop >= 0) return;
            open = !_visible || _transition.Target <= SettleEpsilon;
        }
        if (open) Open(hostUs);
        else Close(null, hostUs);
    }

    public void Open(long hostUs) => Open(hostUs, OverviewMode.All);

    /// <summary>不用手势展开（热键、托盘、触发角）：<paramref name="mode"/> 为展开的形态。</summary>
    public void Open(long hostUs, OverviewMode mode)
    {
        bool show = false;
        lock (_gate)
        {
            _focusTarget = null;
            if (!_visible)
            {
                // 动画等覆盖层真正显示出来（OnShown）再开始，否则预热的那几十毫秒会吃掉动画开头
                _mode = mode;
                _visible = true;
                _closeRequested = [];
                _openPending = true;
                _openTarget = 1;
                show = true;
            }
            else
            {
                _transition.AnimateTo(1, hostUs);
            }
        }
        if (show)
        {
            _host.Prewarm();
            _host.Show();
        }
    }

    /// <summary>
    /// 触发角「显示桌面」：桌面已显示时把窗口拉回来（从进度 1 播到 0），否则显示桌面。总览开着时什么也不做。
    /// </summary>
    public void ToggleDesktop(long hostUs)
    {
        bool restore = DesktopShown?.Invoke() == true;
        lock (_gate)
        {
            if (_visible) return;
            _mode = OverviewMode.Desktop;
            _visible = true;
            _closeRequested = [];
            _openPending = true;
            _focusTarget = null;
            _openTarget = restore ? 0 : 1;
            if (restore) _transition.SnapTo(1);
        }
        _host.Prewarm();
        _host.Show();
    }

    /// <summary>宿主在覆盖层真正显示出来后调用（UI 线程）。热键展开的动画从这一刻开始。</summary>
    public void OnShown(long hostUs)
    {
        bool closing;
        lock (_gate)
        {
            if (!_openPending) return;
            _openPending = false;
            _transition.AnimateTo(_openTarget, hostUs);
            closing = _openTarget == 0;
        }
        if (closing) _host.Closing(null); // 不用手势拉回窗口：宿主现在就开始还原
    }

    /// <summary>
    /// 宿主：显示桌面落定、窗口已真正最小化、覆盖层已撤（UI 线程）。复位到收起态（不再走收起动画）。
    /// </summary>
    public void EndDesktop()
    {
        lock (_gate)
        {
            _visible = false;
            _tracking = false;
            _focusTarget = null;
            _closeRequested = [];
            _transition.SnapTo(0);
            _bar.SnapTo(0);
            _barPin.SnapTo(1);
        }
    }

    /// <summary>收起；<paramref name="focusWindowId"/> 为收起后置前的窗口（点击选择的那个）。</summary>
    public void Close(long? focusWindowId, long hostUs)
    {
        lock (_gate)
        {
            if (!_visible || _zoomDesktop >= 0 || _pagerTracking) return;
            if (_drag == DragStage.Dragging) // 拖动中按 Esc：窗口随收起飞回原位
            {
                _dropFrom = DragRect(_dragShrink.Peek(hostUs));
                _dropInto = null;
                _drag = DragStage.Dropping;
                _drop.SnapTo(0);
                _drop.AnimateTo(1, hostUs);
            }
            _focusTarget = focusWindowId;
            // 点了关、没关掉的窗口（例如窗口里弹了确认）被点来回答：收起时照常带着阴影飞回去，撤层那一刻与真实窗口一致
            if (focusWindowId is { } focus) ForgetCloseRequest(focus);
            _transition.AnimateTo(0, hostUs);
            if (_page >= 0) _pager.SnapTo(_page);
            if (_bar.Target != 0) _bar.AnimateTo(0, hostUs);
        }
        _host.Closing(focusWindowId);
    }

    // ---------- 渲染线程 ----------

    public OverviewFrame Sample(long hostUs)
    {
        var s = _transition.Sample(hostUs);
        var bar = _bar.Sample(hostUs);
        var pin = _barPin.Sample(hostUs);
        var zoom = _zoom.Sample(hostUs);
        var pager = _pager.Sample(hostUs);
        var relayout = _relayout.Sample(hostUs);
        var shrink = _dragShrink.Sample(hostUs);
        var drop = _drop.Sample(hostUs);
        var barStyle = _desktops.Style; // 只读一次：展开程度与 BarPinned 按同一个样子算
        bool hide = false, activate = false; // 落定后的宿主回调在锁外发出；不用委托，渲染线程零分配
        long? focus = null;
        bool visible;
        long? emphasized;
        int zoomDesktop;
        int dragIndex = -1;
        RectD dragRect = default;
        double dragOpacity = 1, dragReturn = -1;
        DesktopBarDragFrame? desktopDrag = null;
        bool reorderSettled = false;
        ClosedWindowFade[] closed;
        long[] closing;
        lock (_gate)
        {
            closed = _closedFades; // 撤层前先取：撤层那一帧还按淡出画（与放下一样）
            if (closed.Length > 0 && AllSettled(closed, hostUs)) _closedFades = []; // 都淡出完了就不再留着（这一帧还按它们画）
            closing = _closeRequested;
            zoomDesktop = _zoomDesktop;
            if (_desktopStage != DesktopDragStage.None && _desktopMotion is { } motion)
            {
                double fly = -1;
                if (_desktopStage != DesktopDragStage.Dragging)
                {
                    var f = _desktopFly.Sample(hostUs);
                    fly = Math.Clamp(f.Value, 0, 1);
                    // 解析弹簧：按时间判断落定，不依赖「刚落定」那一帧有没有取到
                    if (_desktopStage == DesktopDragStage.Settling && !_desktopSettledSent && f.Settled && motion.IsSettled(hostUs))
                    {
                        reorderSettled = _desktopSettledSent = true; // 通知宿主：新顺序要等它重建桌面条才能结束
                        if (!_desktopCommitted) ClearDesktopDrag(); // 弹回了原顺序：与不拖时的画面一致，直接结束（宿主只补刷新）
                    }
                }
                if (_desktopStage != DesktopDragStage.None)
                    desktopDrag = new DesktopBarDragFrame(_desktopDragSource, _desktopDragX, _desktopDragY, _desktopDragGrabX, _desktopDragGrabY,
                        fly, motion, hostUs);
            }
            if (_drag == DragStage.Dragging)
            {
                dragIndex = _dragIndex;
                dragRect = DragRect(shrink.Value);
            }
            else if (_drag == DragStage.Dropping)
            {
                dragIndex = _dragIndex;
                double t = Math.Clamp(drop.Value, 0, 1);
                if (_dropInto is { } into)
                {
                    dragRect = RectD.Lerp(_dropFrom, into, t);
                    dragOpacity = 1 - OverviewVisuals.SmoothStep(0.55, 1, t);
                }
                else
                {
                    dragRect = _dropFrom;
                    dragReturn = t;
                }
                if (drop.JustSettled) _drag = DragStage.None; // 这一帧还按落点画（与之后的画面一致）
            }
            if (_zoomDesktop >= 0)
            {
                if (zoom.JustSettled && zoom.Value >= 1 - SettleEpsilon && _visible)
                {
                    // 放大进入别的桌面：落定时撤层（真实桌面早已切过去），各状态复位，下次从收起态开始
                    _visible = false;
                    hide = true;
                    _zoomDesktop = -1;
                    _transition.SnapTo(0);
                    _bar.SnapTo(0);
                    _barPin.SnapTo(1);
                    _zoom.SnapTo(0);
                    _drag = DragStage.None;
                    _closedFades = [];
                    _closeRequested = [];
                    _relayout.SnapTo(1);
                }
            }
            else if (s.JustSettled && _visible && !_tracking)
            {
                if (s.Value <= SettleEpsilon)
                {
                    _visible = false;
                    focus = _focusTarget;
                    _focusTarget = null;
                    hide = true;
                    _bar.SnapTo(0);
                    _barPin.SnapTo(1);
                    _drag = DragStage.None;
                    _closedFades = [];
                    _closeRequested = [];
                    _relayout.SnapTo(1);
                }
                else if (s.Value >= 1 - SettleEpsilon)
                {
                    activate = true;
                }
            }
            if (hide)
            {
                ClearDesktopDrag();
                reorderSettled = false;
            }
            visible = _visible || hide || activate;
            emphasized = _focusTarget ?? (_closingGesture ? _hovered : null);
        }
        if (hide) _host.Hide(focus);
        else if (activate) _host.Activate();
        if (reorderSettled) _host.DesktopReorderSettled();
        return new OverviewFrame(s.Value, OverviewVisuals.BackdropOpacity(s.Value), OverviewVisuals.LabelOpacity(s.Value),
            s.Phase, visible, emphasized, EffectiveBar(barStyle, bar.Value, s.Value, pin.Value), zoomDesktop, zoomDesktop >= 0 ? zoom.Value : 0, _page >= 0 ? pager.Value : 0,
            relayout.Value, dragIndex, dragRect, dragOpacity, dragReturn, desktopDrag, closed.Length > 0 ? closed : null,
            closing.Length > 0 ? closing : null, hostUs, barStyle == DesktopBarStyle.Expanded);
    }

    /// <summary>
    /// 按帧计算每个窗口用「活动阴影」的权重（零分配）：原前台窗口是活动的；收起时被强调（要成为前台）的窗口随进度逐渐接过来。
    /// 在总览里点了关、还在等它关掉的窗口，以及关掉后正在原位淡出的窗口，是 <see cref="WindowShadow.None"/>：不画阴影（#20）。
    /// </summary>
    public static void ActiveShadowWeights(OverviewScene scene, in OverviewFrame frame, Span<double> dest)
    {
        long? target = frame.EmphasizedWindow;
        for (int i = 0; i < scene.Count; i++)
        {
            var w = scene.Windows[i];
            bool removed = scene.IsRemoved(i);
            dest[i] = (!removed && frame.IsClosing(w.Id)) || (removed && frame.ClosedFadeOf(w.Id) is { } closed && !closed.IsSettledAt(frame.TimeUs))
                ? WindowShadow.None
                : WindowShadow.ActiveWeight(w.IsForeground, target == w.Id, target is not null, frame.Progress);
        }
    }

    /// <summary>
    /// 按帧计算每个窗口的当前矩形与不透明度，写进 <paramref name="dest"/>（长度 ≥ 场景窗口数，零分配）。
    /// 桌面条展开时平铺区域往下缩；放大进入别的桌面时整体淡出；移到别的桌面的窗口不画，拖动中的窗口跟着指针，
    /// 在总览里关掉的窗口各自在原位缩小淡出（<see cref="ClosedWindowFade"/>）。
    /// </summary>
    public static void WindowRects(OverviewScene scene, in OverviewFrame frame, Span<RectD> dest, Span<double> opacity)
    {
        double fade = 1 - Math.Clamp(frame.Zoom, 0, 1);
        for (int i = 0; i < scene.Count; i++)
        {
            var w = scene.Windows[i];
            (dest[i], opacity[i]) = OverviewVisuals.SceneWindow(w, scene.Tile(i, frame.BarExpansion, frame.Relayout), frame.Progress, frame.EmphasizedWindow == w.Id);
            if (i == frame.DragIndex)
            {
                if (frame.DragReturn >= 0) dest[i] = RectD.Lerp(frame.DragRect, dest[i], frame.DragReturn);
                else (dest[i], opacity[i]) = (frame.DragRect, frame.DragOpacity);
            }
            else if (scene.IsRemoved(i))
            {
                if (frame.ClosedFadeOf(w.Id) is { } closed) (dest[i], opacity[i]) = closed.At(frame.TimeUs);
                else opacity[i] = 0;
            }
            else if (frame.Relayout < 1 && scene.IsEntering(i))
            {
                // 从应用窗口视图回到总览：其他程序的窗口在平铺位上随重排淡入、略微放大（淡入途中又补位时接着淡，见 OverviewScene.FadeAt）
                double f = scene.FadeAt(frame.Relayout);
                (dest[i], opacity[i]) = (OverviewVisuals.EnteringRect(dest[i], f), OverviewVisuals.EnteringOpacity(f));
            }
            else if (scene.IsExcluded(i))
            {
                // 应用窗口视图里其他程序的窗口：留在原位，随进度淡出；从总览直接换过来时在平铺位上随重排淡出、略微缩小
                if (frame.Relayout < 1 && scene.RelayoutFrom(i) is { } from)
                {
                    double f = scene.FadeAt(frame.Relayout);
                    (dest[i], opacity[i]) = (from.ScaleAroundCenter(1 - 0.08 * f), 1 - OverviewVisuals.SmoothStep(0, 0.7, f));
                }
                else (dest[i], opacity[i]) = (w.Source, w.IsMinimized ? 0 : 1 - Math.Clamp(frame.Progress, 0, 1));
            }
            opacity[i] *= fade;
        }
    }

    // ---------- 总览里四指横滑切桌面（输入线程） ----------

    private sealed class DesktopGestureTarget(OverviewController owner) : IGestureTarget
    {
        public void Prepare(long hostUs) => owner.Prepare(hostUs);

        public void Unprepare(long hostUs) => owner.Unprepare(hostUs);

        public void Begin(in GestureEvent e) => owner.Begin(e, desktopGesture: true);

        public void Update(in GestureEvent e) => owner.Update(e);

        public void End(in GestureEvent e) => owner.End(e);
    }

    /// <summary>
    /// 不用手势翻一页（Ctrl+Win+←/→，UI 线程）：总览展开、有多页、没在翻页 / 拖动 / 放大进入时，
    /// 翻到相邻的一页并切换真实桌面。返回是否翻了（到头了也算处理过，返回 true）。
    /// </summary>
    public bool StepPage(int direction, long hostUs)
    {
        int changed = -1;
        // 桌面排序的落定动画跳到终点；排好了的要等宿主按新顺序重建各页（通常不到一帧），这一下不翻
        if (SkipDesktopSettle(hostUs)) return false;
        lock (_gate)
        {
            if (!_visible || _pages.Count < 2 || _page < 0 || _pagerTracking || _zoomDesktop >= 0 || _drag != DragStage.None || _desktopDragSource >= 0) return false;
            int target = Math.Clamp(_page + Math.Sign(direction), 0, _pages.Count - 1);
            if (target == _page) return true;
            LeavePage();
            _page = target;
            _desktops = _desktops with { Current = target };
            _hovered = null;
            _pager.AnimateTo(target, hostUs);
            changed = target;
        }
        _host.PageChanged(changed);
        return true;
    }

    private sealed class DesktopSwipeTarget(OverviewController owner) : IGestureTarget
    {
        public void Prepare(long hostUs)
        {
        }

        public void Unprepare(long hostUs)
        {
        }

        public void Begin(in GestureEvent e) => owner.BeginDesktopSwipe(e);

        public void Update(in GestureEvent e) => owner.UpdateDesktopSwipe(e);

        public void End(in GestureEvent e) => owner.EndDesktopSwipe(e);
    }

    private void BeginDesktopSwipe(in GestureEvent e)
    {
        // 桌面排序的落定动画跳到终点；排好了的要等宿主按新顺序重建各页（宿主在 UI 线程上重建会打断跟手翻页），这一次不接
        bool waiting = SkipDesktopSettle(e.HostTimeUs);
        lock (_gate)
        {
            _pagerIgnoring = waiting || !_visible || _tracking || _zoomDesktop >= 0 || _pages.Count < 2 || _page < 0 ||
                             _transition.Target < 1 - SettleEpsilon || _drag != DragStage.None || _desktopDragSource >= 0;
            if (_pagerIgnoring) return; // 总览还没展开好、或只有一个桌面：不接管
            _pagerTracking = true;
            _pageAtBegin = _page;
            _pageTravelMm = Math.Max(1, _config().TravelMm * 1.8);
            if (_bar.Target != 0) _bar.AnimateTo(0, e.HostTimeUs);
            _pager.BeginTracking(e.HostTimeUs);
        }
    }

    private void UpdateDesktopSwipe(in GestureEvent e)
    {
        lock (_gate)
        {
            if (_pagerIgnoring || !_pagerTracking) return;
        }
        _pager.Track(-e.DxMm / _pageTravelMm); // 手指向左 = 内容向左 = 右边的桌面过来
    }

    private void EndDesktopSwipe(in GestureEvent e)
    {
        int changed = -1;
        lock (_gate)
        {
            if (_pagerIgnoring || !_pagerTracking) return;
            _pagerTracking = false;
            if (e.Phase == GesturePhase.Cancelled)
            {
                _pager.CancelTracking(_pageAtBegin, e.HostTimeUs);
                return;
            }
            // 目标只能是开始那一页或它两侧相邻的一页，且在当前位置两侧的整数之间（反向甩只会弹回）
            int start = _pageAtBegin;
            double target = _pager.Release(-e.VxMmS / _pageTravelMm, e.HostTimeUs,
                (current, projected) => Math.Clamp(Math.Round(projected), Math.Max(start - 1, Math.Floor(current)), Math.Min(start + 1, Math.Ceiling(current))));
            int page = (int)Math.Round(target);
            if (page != _page && page >= 0 && page < _pages.Count)
            {
                LeavePage();
                _page = page;
                _desktops = _desktops with { Current = page };
                _hovered = null;
                changed = page;
            }
        }
        if (changed >= 0) _host.PageChanged(changed); // 松手就切真实桌面（不等动画），总览留在新桌面上
    }

    /// <summary>
    /// 非当前页的窗口（渲染线程，零分配）：总是在平铺位、不透明（翻页时它们已经展开好了），随放大进入别的桌面淡出。
    /// 点了关、还在等它关掉的窗口不画阴影：点了关马上翻页时，移走要等翻页停下，离开的那一页还在滑动（#20）。
    /// </summary>
    public static void PageRects(OverviewScene scene, in OverviewFrame frame, Span<RectD> dest, Span<double> opacity, Span<double> active)
    {
        double fade = 1 - Math.Clamp(frame.Zoom, 0, 1);
        for (int i = 0; i < scene.Count; i++)
        {
            var w = scene.Windows[i];
            (dest[i], opacity[i]) = OverviewVisuals.SceneWindow(w, scene.Tile(i, frame.BarExpansion), 1, false);
            opacity[i] *= scene.IsRemoved(i) ? 0 : fade;
            // 宿主把各桌面最上层的窗口标成前台：换到那一页再收起时它会被激活
            active[i] = frame.IsClosing(w.Id) ? WindowShadow.None : w.IsForeground ? 1 : 0;
        }
    }

    /// <summary>第 <paramref name="page"/> 页在翻页位置 <paramref name="position"/> 下的横向偏移（像素）。</summary>
    public static double PageOffset(int page, double position, double width, double gap) => (page - position) * (width + gap);

    // 展开方向：竖直轴向上、水平轴向右为正；应用窗口视图与显示桌面竖直轴反过来（向下展开）
    private bool OpensDownward => _mode is OverviewMode.App or OverviewMode.Desktop;

    private double OpenAxisMm(in GestureEvent e) => e.Axis == GestureAxis.Vertical ? (OpensDownward ? e.DyMm : -e.DyMm) : e.DxMm;

    private double OpenAxisVelocity(in GestureEvent e) => e.Axis == GestureAxis.Vertical ? (OpensDownward ? e.VyMmS : -e.VyMmS) : e.VxMmS;

    private static bool IsOpeningDirection(in GestureEvent e) => e.Direction is GestureDirection.Up or GestureDirection.Right;
}
