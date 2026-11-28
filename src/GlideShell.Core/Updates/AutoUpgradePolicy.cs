namespace GlideShell.Core.Updates;

public enum AutoUpgradeDecision
{
    /// <summary>不自动升级（没开、装法不支持、包验证不了、这个版本试过了）：照旧托盘通知，用户自己点。</summary>
    Never,

    /// <summary>条件都满足，只是用户正忙：过一会儿再看。</summary>
    Later,

    /// <summary>现在就升级。</summary>
    Now,
}

/// <param name="Enabled">设置里开了「自动安装更新」（且自动检查开着）。</param>
/// <param name="CanUpgradeInPlace">这种装法能一键升级（<see cref="InstallLocation.CanUpgradeInPlace"/>）。</param>
/// <param name="PackageVerifiable">发布包可验证（<see cref="ReleaseInfo.Package"/> 不为 null）。</param>
/// <param name="AlreadyAttempted">这个版本已经自动试过一次。</param>
/// <param name="IdleMs">多久没有键盘鼠标输入。</param>
/// <param name="Interacting">正在做手势、总览开着、设置窗口开着等。</param>
/// <param name="Fullscreen">前台是全屏程序（游戏、演示、视频）。</param>
public readonly record struct AutoUpgradeState(
    bool Enabled, bool CanUpgradeInPlace, bool PackageVerifiable, bool AlreadyAttempted,
    long IdleMs, bool Interacting, bool Fullscreen);

/// <summary>
/// 静默自动升级的判定（纯函数）：升级会让 GlideShell 退出约几秒、系统手势暂时交还 Windows，
/// 所以只在用户空闲时做，绝不打断正在进行的手势、全屏程序或打开的设置窗口。
/// </summary>
public static class AutoUpgradePolicy
{
    /// <summary>至少这么久没有键盘鼠标输入才算空闲。</summary>
    public const long MinIdleMs = 2 * 60_000;

    public static AutoUpgradeDecision Decide(in AutoUpgradeState s)
    {
        if (!s.Enabled || !s.CanUpgradeInPlace || !s.PackageVerifiable || s.AlreadyAttempted) return AutoUpgradeDecision.Never;
        if (s.Interacting || s.Fullscreen || s.IdleMs < MinIdleMs) return AutoUpgradeDecision.Later;
        return AutoUpgradeDecision.Now;
    }
}
