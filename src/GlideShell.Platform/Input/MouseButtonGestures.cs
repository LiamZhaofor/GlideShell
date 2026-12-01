using System.Runtime.InteropServices;
using GlideShell.Core.Configuration;
using GlideShell.Core.Gestures;
using GlideShell.Platform.Diagnostics;
using GlideShell.Platform.Native;

namespace GlideShell.Platform.Input;

/// <summary>
/// 鼠标按键手势的 Windows 实现，都在一个专门的线程上（钩子慢了整个系统的指针都会卡，不能放在会忙的 UI 线程上）：
/// <list type="bullet">
/// <item>低级鼠标钩子：按下配置的键时吞掉它（松开也吞）；没拖开就松开时补发一次原来的按下 + 松开（带标记，钩子放行），
/// 后退 / 前进 / 中键照常工作。指针照常移动。系统没等钩子、按下已经漏进去了的话，松开也放行，
/// 系统里的按键状态始终配对（否则那个键在系统里一直按着，别处都点不动，#17）。</item>
/// <item>原始输入（RIDEV_INPUTSINK）：按住期间的位移取鼠标的原始位移（不带指针加速、指针到了屏幕边上也照样有），
/// 与 Mac Mouse Fix 一样；收不到原始输入（远程桌面、绘图板等绝对坐标设备）时退回钩子里的指针坐标差。</item>
/// </list>
/// 位移按按下时所在屏的尺寸换算（<see cref="MouseDragRecognizer.Scale"/>）。暂停、排除的程序在前台、全屏时（<c>suppressed</c>）按下不拦截。
/// </summary>
public sealed unsafe partial class MouseButtonGestures : IDisposable
{
    private const int WhMouseLl = 14;
    private const uint WmMouseMove = 0x0200, WmMButtonDown = 0x0207, WmMButtonUp = 0x0208, WmXButtonDown = 0x020B, WmXButtonUp = 0x020C;
    private const uint WmQuit = 0x0012, WmInput = 0x00FF, WmApp = 0x8000, WmRawOn = WmApp + 1, WmRawOff = WmApp + 2;
    private const uint LlmhfInjected = 0x1;
    private const nint Marker = 0x47534D42; // 补发的点击带这个 dwExtraInfo，钩子认出来放行
    private const uint MouseeventfMiddleDown = 0x0020, MouseeventfMiddleUp = 0x0040, MouseeventfXDown = 0x0080, MouseeventfXUp = 0x0100;
    private const uint RidInput = 0x10000003, RidevInputSink = 0x00000100, RidevRemove = 0x00000001, RimTypeMouse = 0;
    private const ushort MouseMoveAbsolute = 0x01;

    [StructLayout(LayoutKind.Sequential)]
    private struct MsLlHookStruct
    {
        public int X, Y;
        public uint MouseData, Flags, Time;
        public nint ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public uint Type;
        private uint _pad;
        public int Dx, Dy;
        public uint MouseData, Flags, Time;
        public nint ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawInputDevice
    {
        public ushort UsagePage, Usage;
        public uint Flags;
        public nint Target;
    }

    /// <summary>RAWINPUTHEADER（24 字节）+ RAWMOUSE。</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct RawMouseInput
    {
        public uint Type, Size;
        public nint Device, WParam;
        public ushort Flags;
        private ushort _pad;
        public uint Buttons, RawButtons;
        public int LastX, LastY;
        public uint ExtraInformation;
    }

    private static MouseButtonGestures? s_instance; // 钩子回调是静态的

    private readonly Func<MouseGesturesConfig> _config;
    private readonly Func<(double DesktopTravelMm, double OverviewTravelMm)> _travel;
    private readonly Func<bool> _suppressed;
    private readonly MouseDragRecognizer _recognizer;
    private readonly Thread _thread;
    private uint _threadId;
    private nint _hook;

    /// <summary>鼠标钩子装上了（诊断用）。</summary>
    public bool Hooked => _hook != 0;
    private nint _sink; // 收原始输入的仅消息窗口
    private MouseDragButton _held = MouseDragButton.None; // 正按着、被拦截的键
    private bool _tapOnly; // 拦下的只是中键单击（#5，不做拖动）：松开时执行动作而不是补发点击
    private bool _tapMoved; // 单击途中拖开了：不算单击
    private bool _tapEligible; // 拖动手势键按下时就在桌面上、而且这个键配置了单击动作：没拖开就执行动作
    private long _tapDownUs;
    private const int TapSlopPx = 6;
    private const long TapMaxUs = 500_000; // 按住超过半秒再松开不算单击（可能是想拖动或在看什么）

    /// <summary>这个键单击时要做什么（目前只有中键可以配置，#5）。</summary>
    private MouseTapAction TapAction(MouseDragButton button)
        => button == MouseDragButton.Middle ? _config().MiddleClick : MouseTapAction.None;

    /// <summary>
    /// 指针下是不是桌面本身（#5：像 macOS Sonoma「点按墙纸显示桌面」，只在点桌面时接管）：
    /// 根窗口是 Progman / WorkerW（桌面图标那一层在它们里面）。点在别的程序上，中键照常是那个程序的中键。
    /// </summary>
    private static bool TapTargetsDesktop(int x, int y)
    {
        nint hwnd = WindowFromPoint(new User32.POINT { X = x, Y = y });
        if (hwnd == 0) return false;
        nint root = GetAncestor(hwnd, 2 /* GA_ROOT */);
        string cls = Shell.WindowCatalog.ClassName(root == 0 ? hwnd : root);
        return cls is "Progman" or "WorkerW";
    }
    private bool _rawSeen; // 这次按住期间收到过相对位移的原始输入
    private bool _rawRegistered, _rawFailureLogged; // 钩子线程
    private int _lastX, _lastY;

    /// <param name="travel">切一个桌面、完全展开总览各要多少毫米（与触摸板同一套配置）。</param>
    /// <param name="onGesture">在本线程上调用（必须很快返回，同触摸板手势的输入线程约定）。</param>
    /// <param name="onTap">没拖开的单击在配置了动作时（#5，例如中键 = 显示桌面）在本线程上调用：宿主负责执行，不再补发原来的点击。</param>
    public MouseButtonGestures(Func<MouseGesturesConfig> config, Func<(double DesktopTravelMm, double OverviewTravelMm)> travel, Func<bool> suppressed,
        Action<GestureEvent> onGesture, Action<MouseDragButton>? onTap = null)
    {
        _config = config;
        _travel = travel;
        _suppressed = suppressed;
        _onTap = onTap;
        _recognizer = new MouseDragRecognizer(onGesture);
        s_instance = this;
        _thread = new Thread(Run) { IsBackground = true, Name = "GlideShell.MouseHook", Priority = ThreadPriority.Highest };
        _thread.Start();
    }

    private readonly Action<MouseDragButton>? _onTap;

    private void Run()
    {
        _threadId = GetCurrentThreadId();
        _hook = User32.SetWindowsHookExW(WhMouseLl, &Proc, Kernel32.GetModuleHandleW(null), 0);
        if (_hook == 0)
        {
            Log.Warn($"鼠标按键手势：安装鼠标钩子失败（{Marshal.GetLastPInvokeError()}）");
            return;
        }
        CreateSink();
        User32.MSG msg;
        while (User32.GetMessageW(&msg, 0, 0, 0) > 0)
        {
            if (msg.message == WmApp) ClickDelivery.Send((MouseDragButton)(int)msg.wParam);
            else if (msg.message == WmInput) OnRawInput(msg.lParam);
            else if (msg.message == WmRawOn) SetRawInput(true);
            else if (msg.message == WmRawOff) SetRawInput(false);
            else User32.DispatchMessageW(&msg);
        }
        User32.UnhookWindowsHookEx(_hook);
        _hook = 0;
        if (_sink != 0) User32.DestroyWindow(_sink);
    }

    /// <summary>收鼠标原始输入的仅消息窗口。</summary>
    private void CreateSink()
    {
        fixed (char* cls = "STATIC")
            _sink = User32.CreateWindowExW(0, cls, null, 0, 0, 0, 0, 0, -3 /* HWND_MESSAGE */, 0, Kernel32.GetModuleHandleW(null), 0);
    }

    /// <summary>
    /// 只在按住手势键期间收鼠标的原始输入（后台也收）：一直开着的话，鼠标、触摸板指针每动一下都要把这个线程多唤醒一次
    /// （每秒几百上千次）。失败时只用钩子里的指针坐标。
    /// </summary>
    private void SetRawInput(bool on)
    {
        if (_sink == 0 || on == _rawRegistered) return;
        var device = new RawInputDevice { UsagePage = 1, Usage = 2, Flags = on ? RidevInputSink : RidevRemove, Target = on ? _sink : 0 };
        if (RegisterRawInputDevices(&device, 1, (uint)sizeof(RawInputDevice))) _rawRegistered = on;
        else if (on && !_rawFailureLogged)
        {
            _rawFailureLogged = true;
            Log.Warn($"鼠标按键手势：注册原始输入失败（{Marshal.GetLastPInvokeError()}），改用指针坐标");
        }
    }

    private void OnRawInput(nint handle)
    {
        RawMouseInput raw;
        uint size = (uint)sizeof(RawMouseInput);
        if (GetRawInputData(handle, RidInput, &raw, &size, 24) == unchecked((uint)-1) || raw.Type != RimTypeMouse) return;
        if (_held == MouseDragButton.None || (raw.Flags & MouseMoveAbsolute) != 0) return;
        if (raw.LastX == 0 && raw.LastY == 0) return;
        if (!_rawSeen)
        {
            // 按下后才开始收原始输入：第一包对应的那次移动钩子已经按指针坐标算过了，不重复算
            _rawSeen = true;
            return;
        }
        _recognizer.Move(raw.LastX, raw.LastY, HostClock.NowUs());
    }

    [UnmanagedCallersOnly]
    private static nint Proc(int code, nint wParam, nint lParam)
    {
        if (code >= 0 && s_instance is { } self)
        {
            try
            {
                if (self.OnMouse((uint)wParam, (MsLlHookStruct*)lParam)) return 1;
            }
            catch (Exception ex)
            {
                Log.Error("鼠标钩子异常", ex);
            }
        }
        return User32.CallNextHookEx(0, code, wParam, lParam);
    }

    private static int s_markedMiddleSeen;
    private static int s_leakedPresses, s_slowestButtonMs;

    /// <summary>钩子装着时，看到的自己补发的中键按下次数（诊断用：发出去的中键确实进了系统的输入流）。</summary>
    public static int MarkedMiddleSeen => Volatile.Read(ref s_markedMiddleSeen);

    /// <summary>
    /// 拦下的按下其实已经进了系统（钩子处理晚了，系统没等它），于是松开也放行、让系统里的按键状态配平的次数（#17，诊断用）。
    /// </summary>
    public static int LeakedPresses => Volatile.Read(ref s_leakedPresses);

    /// <summary>按键事件从发生到钩子处理最晚的一次（毫秒，诊断用）：超过系统的 LowLevelHooksTimeout 时系统就不等钩子了。</summary>
    public static int SlowestButtonMs => Volatile.Read(ref s_slowestButtonMs);

    private int _downLagMs; // 这次拦下的按下，从发生到钩子处理用了多久

    /// <summary>钩子回调：返回 true 吞掉这次事件。</summary>
    private bool OnMouse(uint message, MsLlHookStruct* m)
    {
        if ((m->Flags & LlmhfInjected) != 0 && m->ExtraInfo == Marker) // 自己补发的点击
        {
            if (message == WmMButtonDown) Interlocked.Increment(ref s_markedMiddleSeen);
            return false;
        }
        long now = HostClock.NowUs();
        if (_held != MouseDragButton.None)
        {
            if (message == WmMouseMove)
            {
                if (_tapOnly)
                {
                    // 单击当动作用（#5）：按住拖开了就不算单击，松开时补发原来的点击
                    if (Math.Max(Math.Abs(m->X - _lastX), Math.Abs(m->Y - _lastY)) > TapSlopPx) _tapMoved = true;
                    return false;
                }
                // 收不到原始输入时退回指针坐标差（到屏幕边上就没有位移了）；指针照常移动
                if (!_rawSeen) _recognizer.Move(m->X - _lastX, m->Y - _lastY, now);
                _lastX = m->X;
                _lastY = m->Y;
                return false;
            }
            if (ButtonOf(message, m->MouseData, out bool down) != _held) return false;
            if (down)
            {
                // 按住期间又按下了同一个键：中间的松开没看到。上一次作废（不补发），按新的一次按下处理。
                // 放行这个孤立的按下的话，接着的松开又被吞掉，系统里这个键就一直按着（见 SystemSeesDown）
                AbandonHeld(now);
            }
            else
            {
                var button = _held;
                _held = MouseDragButton.None;
                bool leaked = SystemSeesDown(button);
                if (leaked)
                {
                    Interlocked.Increment(ref s_leakedPresses);
                    Log.Warn($"鼠标按键手势：拦下的{Name(button)}按下已经进了系统（钩子晚了 {_downLagMs}ms），松开照常放行，免得系统里这个键一直按着");
                }
                if (_tapOnly)
                {
                    _tapOnly = false;
                    // 很快地点一下、没拖开：执行动作；否则当作没拦过，补发这次点击（按下已经进了系统时放行松开就是一次完整的点击）
                    if (!_tapMoved && now - _tapDownUs <= TapMaxUs && _onTap is { } tap) tap(button);
                    else if (!leaked) PostThreadMessageW(_threadId, WmApp, (nint)(int)button, 0);
                    return !leaked;
                }
                PostThreadMessageW(_threadId, WmRawOff, 0, 0);
                // 没拖开：补发这次点击（在钩子回调之外发，见 Run）
                if (!_recognizer.Release(now))
                {
                    if (_tapEligible && _onTap is { } tap) tap(button);
                    else if (!leaked) PostThreadMessageW(_threadId, WmApp, (nint)(int)button, 0);
                }
                return !leaked;
            }
        }

        var cfg = _config();
        var pressedButton = ButtonOf(message, m->MouseData, out bool pressed);
        if (!pressed || pressedButton == MouseDragButton.None) return false;
        if (pressedButton != cfg.Button)
        {
            // 不是拖动手势的键：只有配置了单击动作（#5：中键 = 显示桌面）才拦，而且只在桌面或空白处——见 TapTargetsDesktop
            if (_onTap is null || TapAction(pressedButton) == MouseTapAction.None || _suppressed() || !TapTargetsDesktop(m->X, m->Y)) return false;
            _held = pressedButton;
            _tapOnly = true;
            _tapMoved = false;
            _tapDownUs = now;
            _lastX = m->X;
            _lastY = m->Y;
            NoteDownLag(m);
            return true;
        }
        if (_suppressed()) return false;
        _held = cfg.Button;
        _tapEligible = _onTap is not null && TapAction(cfg.Button) != MouseTapAction.None && TapTargetsDesktop(m->X, m->Y);
        _rawSeen = false;
        PostThreadMessageW(_threadId, WmRawOn, 0, 0);
        _lastX = m->X;
        _lastY = m->Y;
        var (kx, ky) = ScaleAt(m->X, m->Y, cfg.Sensitivity);
        _recognizer.Press(now, kx, ky);
        NoteDownLag(m);
        return true;
    }

    /// <summary>上一次拦下的按下作废（没看到它的松开）：正在跟手的动作回到手势前的状态，不补发点击。</summary>
    private void AbandonHeld(long now)
    {
        if (!_tapOnly)
        {
            PostThreadMessageW(_threadId, WmRawOff, 0, 0);
            _recognizer.Cancel(now);
        }
        Log.Warn($"鼠标按键手势：{Name(_held)}按住期间又收到按下（没看到上一次的松开），上一次作废");
        _held = MouseDragButton.None;
        _tapOnly = false;
    }

    /// <summary>
    /// 系统是不是已经认为这个键按着（#17）。按下被钩子拦下的话系统本不知道；但钩子处理得太晚（超过系统的 LowLevelHooksTimeout）时，
    /// 系统不等它，把按下交给了指针下的窗口。这时再吞掉松开，系统里这个键就一直按着：按下时指针下的那个窗口一直占着鼠标，
    /// 指针照常能动，点哪里都送不到别的窗口。低级钩子在系统更新异步键状态之前调用，所以这里读到的是这次松开之前的状态。
    /// </summary>
    private static bool SystemSeesDown(MouseDragButton button)
    {
        int vk = button switch
        {
            MouseDragButton.Middle => 0x04, // VK_MBUTTON
            MouseDragButton.Back => 0x05, // VK_XBUTTON1
            MouseDragButton.Forward => 0x06, // VK_XBUTTON2
            _ => 0,
        };
        return vk != 0 && User32.GetAsyncKeyState(vk) < 0;
    }

    /// <summary>记下这次拦下的按下从发生到钩子处理完用了多久（事件时间戳与 GetTickCount 同一时基）。</summary>
    private void NoteDownLag(MsLlHookStruct* m)
    {
        int lag = (int)((uint)Environment.TickCount - m->Time);
        if (lag < 0 || lag > 60_000) lag = 0; // 时间戳不可信（个别注入的事件）
        _downLagMs = lag;
        if (lag > Volatile.Read(ref s_slowestButtonMs)) Volatile.Write(ref s_slowestButtonMs, lag); // 只有钩子线程写
    }

    private static string Name(MouseDragButton button) => button switch
    {
        MouseDragButton.Middle => "中键",
        MouseDragButton.Forward => "前进键",
        MouseDragButton.Back => "后退键",
        _ => "按键",
    };

    /// <summary>按下处所在屏的工作区尺寸 → 每像素多少毫米。</summary>
    private (double, double) ScaleAt(int x, int y, double sensitivity)
    {
        nint monitor = MonitorFromPoint(new User32.POINT { X = x, Y = y }, 2 /* MONITOR_DEFAULTTONEAREST */);
        var info = new User32.MONITORINFO { cbSize = (uint)sizeof(User32.MONITORINFO) };
        double w = 1920, h = 1080, dpi = 1;
        if (User32.GetMonitorInfo(monitor, &info))
        {
            w = info.rcWork.Right - info.rcWork.Left;
            h = info.rcWork.Bottom - info.rcWork.Top;
        }
        uint dx, dy;
        if (Shcore.GetDpiForMonitor(monitor, Shcore.MDT_EFFECTIVE_DPI, &dx, &dy) == 0 && dx > 0) dpi = dx / 96.0;
        var (desktopMm, overviewMm) = _travel();
        return MouseDragRecognizer.Scale(w, h, Desktops.DesktopStrip.Gap(dpi), desktopMm, overviewMm, sensitivity);
    }

    private static MouseDragButton ButtonOf(uint message, uint mouseData, out bool down)
    {
        down = message is WmMButtonDown or WmXButtonDown;
        return message switch
        {
            WmMButtonDown or WmMButtonUp => MouseDragButton.Middle,
            WmXButtonDown or WmXButtonUp => (mouseData >> 16) == 1 ? MouseDragButton.Back : MouseDragButton.Forward,
            _ => MouseDragButton.None,
        };
    }

    /// <summary>
    /// 发一次点击（按下 + 松开），带标记让钩子放行：按键手势没拖开时补发原来的点击，三指轻点的中键也用它
    /// （按住中键拖动的手势开着时，不带标记的中键会被钩子当成真的按下）。
    /// 返回 false 表示 SendInput 没把两个事件都送进去（<paramref name="error"/> 是 Win32 错误码）。
    /// 被 UIPI 拦下时 SendInput 不报错，只能靠钩子看到的计数（<see cref="MarkedMiddleSeen"/>）旁证。
    /// </summary>
    public static bool SendClick(MouseDragButton button, out int error)
    {
        var inputs = stackalloc MouseInput[2];
        (uint downFlag, uint upFlag, uint data) = button switch
        {
            MouseDragButton.Middle => (MouseeventfMiddleDown, MouseeventfMiddleUp, 0u),
            MouseDragButton.Forward => (MouseeventfXDown, MouseeventfXUp, 2u),
            _ => (MouseeventfXDown, MouseeventfXUp, 1u),
        };
        inputs[0] = new MouseInput { Type = 0, Flags = downFlag, MouseData = data, ExtraInfo = Marker };
        inputs[1] = new MouseInput { Type = 0, Flags = upFlag, MouseData = data, ExtraInfo = Marker };
        uint sent = SendInput(2, inputs, sizeof(MouseInput));
        error = sent == 2 ? 0 : Marshal.GetLastPInvokeError();
        return sent == 2;
    }

    public void Dispose()
    {
        if (_threadId != 0) PostThreadMessageW(_threadId, WmQuit, 0, 0);
        _thread.Join(TimeSpan.FromSeconds(1));
        if (ReferenceEquals(s_instance, this)) s_instance = null;
    }

    [LibraryImport("kernel32.dll")]
    private static partial uint GetCurrentThreadId();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostThreadMessageW(uint threadId, uint message, nint wParam, nint lParam);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial uint SendInput(uint count, MouseInput* inputs, int size);

    [LibraryImport("user32.dll")]
    private static partial nint MonitorFromPoint(User32.POINT point, uint flags);

    [LibraryImport("user32.dll")]
    private static partial nint WindowFromPoint(User32.POINT point);

    [LibraryImport("user32.dll")]
    private static partial nint GetAncestor(nint hwnd, uint flags);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RegisterRawInputDevices(RawInputDevice* devices, uint count, uint size);

    [LibraryImport("user32.dll")]
    private static partial uint GetRawInputData(nint rawInput, uint command, void* data, uint* size, uint headerSize);
}
