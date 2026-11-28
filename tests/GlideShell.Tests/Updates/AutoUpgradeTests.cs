using GlideShell.Core.Configuration;
using GlideShell.Core.Updates;

namespace GlideShell.Tests.Updates;

public class AutoUpgradeTests
{
    private static readonly AutoUpgradeState Ready = new(
        Enabled: true, CanUpgradeInPlace: true, PackageVerifiable: true, AlreadyAttempted: false,
        IdleMs: AutoUpgradePolicy.MinIdleMs, Interacting: false, Fullscreen: false);

    [Fact]
    public void Upgrades_when_enabled_verifiable_and_idle()
        => Assert.Equal(AutoUpgradeDecision.Now, AutoUpgradePolicy.Decide(Ready));

    [Fact]
    public void Off_by_default_means_never()
        => Assert.Equal(AutoUpgradeDecision.Never, AutoUpgradePolicy.Decide(Ready with { Enabled = false }));

    [Theory]
    [InlineData(false, true, false)] // winget / Program Files：交给别的升级方式
    [InlineData(true, false, false)] // 发布包验证不了：只通知
    [InlineData(true, true, true)] // 这个版本已经自动试过一次（失败了不反复试）
    public void Cases_that_must_fall_back_to_the_notification(bool inPlace, bool verifiable, bool attempted)
        => Assert.Equal(AutoUpgradeDecision.Never, AutoUpgradePolicy.Decide(Ready with
        {
            CanUpgradeInPlace = inPlace, PackageVerifiable = verifiable, AlreadyAttempted = attempted,
        }));

    [Fact]
    public void Waits_while_the_user_is_busy()
    {
        Assert.Equal(AutoUpgradeDecision.Later, AutoUpgradePolicy.Decide(Ready with { IdleMs = AutoUpgradePolicy.MinIdleMs - 1 }));
        Assert.Equal(AutoUpgradeDecision.Later, AutoUpgradePolicy.Decide(Ready with { Interacting = true }));
        Assert.Equal(AutoUpgradeDecision.Later, AutoUpgradePolicy.Decide(Ready with { Fullscreen = true }));
    }

    [Fact]
    public void Auto_install_is_off_by_default_and_round_trips()
    {
        var config = new GlideShellConfig();
        Assert.False(config.Updates.AutoInstall);
        var model = SettingsModel.FromConfig(config);
        Assert.False(model.AutoInstallUpdates);

        var (saved, problems) = (model with { AutoInstallUpdates = true }).ApplyTo(config);
        Assert.Empty(problems);
        Assert.True(saved.Updates.AutoInstall);
        Assert.True(ConfigStore.Parse(ConfigStore.Serialize(saved)).Config.Updates.AutoInstall);
    }

    [Fact]
    public void Auto_install_needs_the_update_check()
    {
        // 关掉自动检查 = 完全不联网，自动安装也就不会发生
        var config = new GlideShellConfig { Updates = new UpdatesConfig { Check = false, AutoInstall = true } };
        Assert.False(config.Updates.AutoInstallActive);
        Assert.True((config with { Updates = new UpdatesConfig { Check = true, AutoInstall = true } }).Updates.AutoInstallActive);
    }
}
