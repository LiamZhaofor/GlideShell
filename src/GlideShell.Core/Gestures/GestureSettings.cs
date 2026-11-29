namespace GlideShell.Core.Gestures;

/// <summary>
/// 手势识别参数，全部用物理单位（毫米、毫秒），与触摸板分辨率无关。
/// 默认值按 S1 真机轨迹校准（2026-10-26，ASUS PTP，14 个场景全部通过，见 docs/spikes/S1-input-semantics.md）。
/// </summary>
public sealed record GestureSettings
{
    /// <summary>参与识别的最少指数；1–2 指留给系统（指针、滚动、缩放）。</summary>
    public int MinFingers { get; set; } = 3;

    /// <summary>质心移动超过它才确认是滑动。太小会把轻点的抖动当成滑动，太大会让起步发黏。</summary>
    public double SlopMm { get; set; } = 2.0;

    /// <summary>指数变化后要稳定这么久才锁定指数（手指很难完全同时落下）。移动很快时不等待。</summary>
    public double FingerSettleMs { get; set; } = 60;

    /// <summary>轻点：按下到全部抬起不超过这个时长。</summary>
    public double TapMaxDurationMs { get; set; } = 200;

    /// <summary>轻点：期间质心移动不超过这个距离（应不大于 <see cref="SlopMm"/>）。</summary>
    public double TapMaxMoveMm { get; set; } = 1.0;

    /// <summary>
    /// 新落下但触摸板还不确定（Confidence=0）的触点，离最近的手指不超过这个距离、且已有至少 2 根手指时，直接当手指算
    /// （真机日常轨迹：先报不确定的第 3 / 4 根手指离邻指 16–22mm；手掌不会落在指尖旁边）。0 = 一律等它变确定。
    /// </summary>
    public double AdoptNearFingerMm { get; set; } = 30;

    /// <summary>方向锁定：|dx| ≥ |dy| × 比例 判为横向，否则纵向。1 = 以 45° 为界。</summary>
    public double AxisLockRatio { get; set; } = 1.0;

    /// <summary>
    /// 捏拢 / 散开（#3）：手指到质心的平均距离变化超过这么多毫米、而且比质心移动还明显（见 <see cref="PinchDominance"/>），
    /// 就是一次捏拢 / 散开而不是滑动。0 = 不识别捏拢 / 散开。只对 4 指以上生效（三指捏 / 张开太容易和滑动混）。
    /// 真机（2026-11-29，ASUS 124×76mm）：用力捏拢 / 张开时半径只变 4–8mm，多数在 4–5mm；日常四指滑动里最大 1.9mm。取 3.5
    /// （4.5 时用户实测「时灵时不灵」，日志里认出的每一下都卡在 4.5–4.8mm）。
    /// </summary>
    public double PinchMm { get; set; } = 3.5;

    /// <summary>
    /// 捏拢 / 散开最少几根手指。默认 3：捏的时候很多人是用拇指 + 两三根手指，拇指常常没被触摸板算成触点
    /// （或者只报 3 个触点），只认 4 指就会把捏拢当成三指下滑、散开当成三指上滑（用户实测 #3）。
    /// 三指日常滑动时手指一起走、半径几乎不变，所以不会误认。
    /// </summary>
    public int PinchMinFingers { get; set; } = 3;

    /// <summary>平均半径的变化要比质心位移大这么多倍才算捏拢 / 散开（避免滑动时手指自然张开被误认）。真机捏拢时质心也会漂 2–5mm，取 1.2。</summary>
    public double PinchDominance { get; set; } = 1.2;

    /// <summary>速度估计的时间窗。</summary>
    public double VelocityWindowMs { get; set; } = 100;

    /// <summary>
    /// 异常恢复：手势进行中超过这么久收不到任何报文才取消。这不是松手判定（松手只看 TipSwitch），
    /// 只防设备移除、驱动异常等情况把状态卡死，所以取得很长。
    /// </summary>
    public double StaleTimeoutMs { get; set; } = 10_000;
}
