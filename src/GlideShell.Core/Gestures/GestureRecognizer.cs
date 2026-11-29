using GlideShell.Core.Input;
using GlideShell.Core.Motion;

namespace GlideShell.Core.Gestures;

/// <summary>
/// 多指手势识别：触点帧 → 滑动 / 轻点事件。
/// <list type="bullet">
/// <item>位移 = 相邻两帧中「都在按」的触点的平均位移累加，所以落指、抬指、加指都不会让位移跳变。</item>
/// <item>抬指只认 TipSwitch=0（或触点从报文中消失）；没有报文 = 状态不变（手指静止时设备可能停发）。</item>
/// <item>Confidence=0 的触点暂不参与识别：落指时不确定、随后转为有效的手指（S1 实测本机快甩时约 80ms）在转为有效后加入；
/// 有效过之后又被判为 Confidence=0 的（PTP 规范的手掌判定）此后一直不参与。</item>
/// <item>速度按设备时间做最小二乘，停住再抬起时速度为 0。</item>
/// </list>
/// 只在输入线程上调用；事件通过构造时传入的回调同步发出。
/// </summary>
public sealed class GestureRecognizer
{
    private enum State { Idle, Possible, Tracking, Draining }

    private struct Tracked
    {
        public int Id;
        public double X, Y;
        public bool Palm;
        public bool WasConfident; // 有效过：之后再出现 Confidence=0 就按手掌处理到底
        public bool Adopted; // 落下时不确定，但紧挨着别的手指落下：直接当手指（见 GestureSettings.AdoptNearFingerMm）
        public bool Seen;
    }

    private readonly GestureSettings _settings;
    private readonly Action<GestureEvent> _sink;
    private readonly VelocityTracker _velocity;
    private readonly Tracked[] _tracked = new Tracked[ContactFrame.MaxContacts];
    private int _trackedCount;

    private State _state;
    private double _tx, _ty;          // 当前指数下的累计位移（指数变化时清零重计）
    private double _originX, _originY; // Began 时的位移，之后上报的位移以它为零点
    private double _maxMove;
    private int _lastTouching;
    private int _maxFingers;
    private int _fingers;
    private bool _possibleEmitted;
    private long _startDevUs;
    private long _countChangedDevUs;
    private long? _belowSinceDevUs;
    private long _lastFrameHostUs;
    private long _lastFrameDevUs;
    private GestureAxis _axis;
    private GestureDirection _direction;
    private double? _pinchRadius; // 捏拢 / 散开的基准：基准时刻的平均半径
    private double _pinchCx, _pinchCy; // 基准时刻的质心（半径变化要和质心移动比）
    private double _pinchMaxDr; // 这次手势里最大的半径变化（诊断日志用）
    private readonly Action<string>? _diag;

    public GestureRecognizer(GestureSettings settings, Action<GestureEvent> sink, Action<string>? diag = null)
    {
        _settings = settings;
        _sink = sink;
        _diag = diag;
        _velocity = new VelocityTracker(settings.VelocityWindowMs);
    }

    public bool IsActive => _state is State.Possible or State.Tracking;

    public void Process(ContactFrame frame)
    {
        _lastFrameHostUs = frame.HostTimeUs;
        _lastFrameDevUs = frame.DeviceTimeUs;
        int touching = UpdateContacts(frame, out double dx, out double dy);
        _tx += dx;
        _ty += dy;
        long dev = frame.DeviceTimeUs;

        switch (_state)
        {
            case State.Idle:
                if (touching == 0) return;
                _state = State.Possible;
                _startDevUs = dev;
                _countChangedDevUs = dev;
                _lastTouching = touching;
                _maxFingers = touching;
                _possibleEmitted = false;
                _belowSinceDevUs = null;
                _maxMove = 0;
                ResetTranslation();
                ResetPinch(frame);
                HandlePossible(frame, touching);
                break;
            case State.Possible:
                HandlePossible(frame, touching);
                break;
            case State.Tracking:
                HandleTracking(frame, touching);
                break;
            case State.Draining:
                if (touching == 0) _state = State.Idle;
                break;
        }
    }

    /// <summary>
    /// 输入线程定期调用（几百毫秒一次即可）。只做异常恢复：手势进行中超过
    /// <see cref="GestureSettings.StaleTimeoutMs"/> 收不到报文才取消。
    /// </summary>
    public void Tick(long hostUs)
    {
        if (IsActive && hostUs - _lastFrameHostUs > _settings.StaleTimeoutMs * 1000) Cancel(hostUs);
    }

    /// <summary>立即中止（设备移除、会话锁定等）。</summary>
    public void Cancel(long hostUs)
    {
        if (_state == State.Tracking) Emit(GestureKind.Swipe, GesturePhase.Cancelled, hostUs, _lastFrameDevUs, 0, 0);
        else if (_state == State.Possible && _possibleEmitted) Emit(GestureKind.Swipe, GesturePhase.Failed, hostUs, _lastFrameDevUs, 0, 0);
        _state = State.Idle;
        _trackedCount = 0;
    }

    private void HandlePossible(ContactFrame frame, int touching)
    {
        long dev = frame.DeviceTimeUs;
        if (touching != _lastTouching)
        {
            // 指数变化：位移基准重置（新增手指的落点不算位移），稳定计时重新开始
            _countChangedDevUs = dev;
            _lastTouching = touching;
            _maxFingers = Math.Max(_maxFingers, touching);
            ResetTranslation();
            ResetPinch(frame); // 捏拢 / 散开的基准也跟着重新取
        }
        _maxMove = Math.Max(_maxMove, Math.Sqrt(_tx * _tx + _ty * _ty));

        if (touching == 0)
        {
            double durationMs = (dev - _startDevUs) / 1000.0;
            if (_maxFingers >= _settings.MinFingers && durationMs <= _settings.TapMaxDurationMs && _maxMove <= _settings.TapMaxMoveMm)
            {
                _fingers = _maxFingers;
                Emit(GestureKind.Tap, GesturePhase.Ended, frame.HostTimeUs, dev, 0, 0);
            }
            else if (_possibleEmitted)
            {
                Emit(GestureKind.Swipe, GesturePhase.Failed, frame.HostTimeUs, dev, 0, 0);
            }
            _state = State.Idle;
            return;
        }

        if (touching < _settings.MinFingers)
        {
            // 曾达到最少指数后又少于它：可能是轻点时手指先后抬起，等一个稳定窗口再判失败
            if (_maxFingers >= _settings.MinFingers)
            {
                _belowSinceDevUs ??= dev;
                if (dev - _belowSinceDevUs.Value > _settings.FingerSettleMs * 1000)
                {
                    if (_possibleEmitted) Emit(GestureKind.Swipe, GesturePhase.Failed, frame.HostTimeUs, dev, 0, 0);
                    _state = State.Draining;
                }
            }
            return;
        }
        _belowSinceDevUs = null;

        if (!_possibleEmitted)
        {
            _possibleEmitted = true;
            _fingers = touching;
            Emit(GestureKind.Swipe, GesturePhase.Possible, frame.HostTimeUs, dev, 0, 0);
        }

        _velocity.Add(dev, _tx, _ty);
        double dist = Math.Sqrt(_tx * _tx + _ty * _ty);
        bool settled = dev - _countChangedDevUs >= _settings.FingerSettleMs * 1000;

        // 捏拢 / 散开（#3）：手指到质心的平均距离明显变了，而且变化比质心移动还大（滑动时手指是一起走的，
        // 半径几乎不变）。先于滑动判定，免得对称的捏拢因为质心抖动被当成滑动。
        if (TryPinch(frame, touching)) return;

        if (dist >= _settings.SlopMm && (settled || dist >= 2 * _settings.SlopMm)) Begin(frame, touching);
    }

    /// <summary>
    /// 捏拢 / 散开（#3）。基准是这组手指（4 指以上）落定那一刻的平均半径与质心；之后半径变化超过
    /// <see cref="GestureSettings.PinchMm"/>、并且是质心位移的 <see cref="GestureSettings.PinchDominance"/> 倍以上，
    /// 就报一次捏拢 / 散开并结束这次手势。滑动开始以后也照样检查（真机上四指落下时质心常常先抖过滑动阈值），
    /// 这时先把已经开始的滑动取消掉，让动作回到原样。默认 3 指起（拇指常常不算触点，见 <see cref="GestureSettings.PinchMinFingers"/>）。
    /// </summary>
    private bool TryPinch(ContactFrame frame, int touching)
    {
        if (_settings.PinchMm <= 0 || touching < _settings.PinchMinFingers) return false;
        var (radius, cx, cy) = Spread();
        if (_pinchRadius is not { } baseline)
        {
            _pinchRadius = radius;
            _pinchCx = cx;
            _pinchCy = cy;
            return false;
        }
        double dr = radius - baseline;
        double move = Math.Sqrt((cx - _pinchCx) * (cx - _pinchCx) + (cy - _pinchCy) * (cy - _pinchCy));
        if (Math.Abs(dr) > Math.Abs(_pinchMaxDr)) _pinchMaxDr = dr;
        if (Math.Abs(dr) < _settings.PinchMm || Math.Abs(dr) < _settings.PinchDominance * move) return false;

        long hostUs = frame.HostTimeUs, devUs = frame.DeviceTimeUs;
        // 已经在跟手的滑动（例如总览开始展开）：取消，回到手势前；还在 Possible：让预热作废
        if (_state == State.Tracking) Emit(GestureKind.Swipe, GesturePhase.Cancelled, hostUs, devUs, 0, 0);
        else if (_possibleEmitted) Emit(GestureKind.Swipe, GesturePhase.Failed, hostUs, devUs, 0, 0);
        _fingers = touching;
        _axis = GestureAxis.Vertical; // 捏拢 / 散开没有轴，取竖向只为让事件字段有意义
        _direction = dr > 0 ? GestureDirection.Out : GestureDirection.In;
        _diag?.Invoke($"{touching} 指{(dr > 0 ? "散开" : "捏拢")}：半径 {baseline:F1} → {radius:F1}mm（变化 {dr:+0.0;-0.0}，质心移动 {move:F1}）");
        Emit(GestureKind.Pinch, GesturePhase.Ended, hostUs, devUs, 0, 0);
        _state = State.Draining; // 一次手势只报一次：手指还按着也不再有事件
        return true;
    }

    private void ResetPinch(ContactFrame frame)
    {
        _pinchRadius = null;
        _pinchMaxDr = 0;
    }

    /// <summary>按下中的手指的质心与到质心的平均距离（毫米）。</summary>
    private (double Radius, double Cx, double Cy) Spread()
    {
        double sx = 0, sy = 0;
        int n = 0;
        for (int i = 0; i < _trackedCount; i++)
        {
            if (_tracked[i].Palm) continue;
            sx += _tracked[i].X;
            sy += _tracked[i].Y;
            n++;
        }
        if (n == 0) return (0, 0, 0);
        double cx = sx / n, cy = sy / n, sum = 0;
        for (int i = 0; i < _trackedCount; i++)
        {
            if (_tracked[i].Palm) continue;
            double dx = _tracked[i].X - cx, dy = _tracked[i].Y - cy;
            sum += Math.Sqrt(dx * dx + dy * dy);
        }
        return (sum / n, cx, cy);
    }

    private void Begin(ContactFrame frame, int touching)
    {
        _state = State.Tracking;
        _fingers = touching;
        _axis = Math.Abs(_tx) >= Math.Abs(_ty) * _settings.AxisLockRatio ? GestureAxis.Horizontal : GestureAxis.Vertical;
        _direction = _axis == GestureAxis.Horizontal
            ? (_tx >= 0 ? GestureDirection.Right : GestureDirection.Left)
            : (_ty < 0 ? GestureDirection.Up : GestureDirection.Down);
        _originX = _tx;
        _originY = _ty;
        var (vx, vy) = _velocity.Velocity(frame.DeviceTimeUs);
        Emit(GestureKind.Swipe, GesturePhase.Began, frame.HostTimeUs, frame.DeviceTimeUs, vx, vy);
    }

    private void HandleTracking(ContactFrame frame, int touching)
    {
        long dev = frame.DeviceTimeUs;
        if (touching >= 2) _velocity.Add(dev, _tx, _ty);
        var (vx, vy) = _velocity.Velocity(dev);
        if (touching <= 1)
        {
            if (_fingers >= _settings.PinchMinFingers && _pinchMaxDr != 0)
                _diag?.Invoke($"{_fingers} 指滑动结束：半径最大变化 {_pinchMaxDr:+0.0;-0.0}mm（不到捏拢 / 散开的 {_settings.PinchMm:F0}mm 或不如整体移动明显）");
            Emit(GestureKind.Swipe, GesturePhase.Ended, frame.HostTimeUs, dev, vx, vy);
            _state = touching == 0 ? State.Idle : State.Draining;
            return;
        }
        // 四指以上滑动途中也可能是捏拢 / 散开（落指时质心先抖过了滑动阈值）：确认是的话取消滑动
        if (touching != _lastTouching)
        {
            _lastTouching = touching;
            ResetPinch(frame);
        }
        if (TryPinch(frame, touching)) return;
        Emit(GestureKind.Swipe, GesturePhase.Changed, frame.HostTimeUs, dev, vx, vy);
    }

    private void ResetTranslation()
    {
        _tx = _ty = 0;
        _velocity.Clear();
    }

    private void Emit(GestureKind kind, GesturePhase phase, long hostUs, long devUs, double vx, double vy)
    {
        bool reportsMotion = phase is GesturePhase.Changed or GesturePhase.Ended;
        _sink(new GestureEvent(kind, phase, _fingers, _axis, _direction,
            reportsMotion ? _tx - _originX : 0, reportsMotion ? _ty - _originY : 0,
            vx, vy, hostUs, devUs));
    }

    /// <summary>
    /// 更新触点表，返回按下中的有效触点数（不含手掌），并输出「前后两帧都在按」的触点平均位移。
    /// </summary>
    private int UpdateContacts(ContactFrame frame, out double dx, out double dy)
    {
        for (int i = 0; i < _trackedCount; i++) _tracked[i].Seen = false;
        double sx = 0, sy = 0;
        int common = 0, touching = 0;

        foreach (var c in frame.Contacts)
        {
            int idx = Find(c.Id);
            if (!c.Tip)
            {
                if (idx >= 0) RemoveAt(idx); // TipSwitch=0：该触点抬起
                continue;
            }
            if (idx < 0)
            {
                if (_trackedCount >= _tracked.Length) continue;
                bool adopted = !c.Confidence && LandsBesideFingers(c.XMm, c.YMm);
                idx = _trackedCount++;
                _tracked[idx] = new Tracked
                {
                    Id = c.Id, X = c.XMm, Y = c.YMm, Palm = !c.Confidence && !adopted, WasConfident = c.Confidence, Adopted = adopted, Seen = true,
                };
            }
            else
            {
                ref var t = ref _tracked[idx];
                bool wasPalm = t.Palm;
                if (c.Confidence && !(t.Palm && t.WasConfident)) t.Palm = false; // 落指时不确定 → 转为有效
                else if (!c.Confidence && !(t.Adopted && !t.WasConfident)) t.Palm = true; // 收下的手指在变确定之前不按手掌算
                t.WasConfident |= c.Confidence && !t.Palm;
                if (!t.Palm && !wasPalm)
                {
                    sx += c.XMm - t.X;
                    sy += c.YMm - t.Y;
                    common++;
                }
                t.X = c.XMm;
                t.Y = c.YMm;
                t.Seen = true;
            }
            if (!_tracked[idx].Palm) touching++;
        }

        // 没有抬起报告就从帧里消失的触点：同样视为结束
        for (int i = _trackedCount - 1; i >= 0; i--)
            if (!_tracked[i].Seen) RemoveAt(i);

        dx = common > 0 ? sx / common : 0;
        dy = common > 0 ? sy / common : 0;
        return touching;
    }

    /// <summary>
    /// 新落下、触摸板还不确定（Confidence=0）的触点：旁边已经有至少 2 根确定的手指、离最近的一根不超过
    /// <see cref="GestureSettings.AdoptNearFingerMm"/>，就是这次手势的又一根手指（真机：第 3 / 第 4 根手指常常先报不确定，
    /// 80–170ms 后才变确定，期间不算会让四指被认成三指、三指起步晚近 100ms）。离得远的仍按手掌处理。
    /// </summary>
    private bool LandsBesideFingers(double x, double y)
    {
        int fingers = 0;
        double nearest = double.MaxValue;
        for (int i = 0; i < _trackedCount; i++)
        {
            ref var t = ref _tracked[i];
            if (t.Palm) continue;
            fingers++;
            nearest = Math.Min(nearest, Math.Sqrt((t.X - x) * (t.X - x) + (t.Y - y) * (t.Y - y)));
        }
        return fingers >= 2 && nearest <= _settings.AdoptNearFingerMm;
    }

    private int Find(int id)
    {
        for (int i = 0; i < _trackedCount; i++)
            if (_tracked[i].Id == id) return i;
        return -1;
    }

    private void RemoveAt(int i) => _tracked[i] = _tracked[--_trackedCount];
}
