using GlideShell.Core.Configuration;
using GlideShell.Core.Geometry;
using GlideShell.Core.Overview;

namespace GlideShell.Tests.Configuration;

/// <summary>#3 #4 #5：新选项的默认值、配置文件读写、设置窗口往返。</summary>
public class IssueOptionsTests
{
    [Fact]
    public void Defaults_keep_existing_behaviour_except_middle_click_closing_in_the_overview()
    {
        var c = new GlideShellConfig();
        Assert.Equal(CloseButtonPlacement.Left, c.Overview.CloseButton);   // 和以前一样在左上
        Assert.Equal(WindowClickAction.Close, c.Overview.MiddleClick);     // 中键关窗口（总览里原来中键什么也不做）
        Assert.Equal(WindowClickAction.None, c.Overview.RightClick);
        Assert.Equal(MouseTapAction.None, c.Mouse.MiddleClick);            // 桌面上的中键默认不接管
        Assert.False(c.Pinch.Enabled);                                     // 捏拢 / 散开（#3）暂时关掉
    }

    [Fact]
    public void Pinch_off_means_the_recognizer_never_checks_for_pinches()
    {
        // 捏拢关着时识别器拿到的 PinchMm 是 0：三指 / 四指滑动不会被当成捏拢吞掉
        var off = new GlideShellConfig();
        Assert.Equal(0, off.EffectiveRecognition.PinchMm);
        Assert.Equal(off.Recognition with { PinchMm = 0 }, off.EffectiveRecognition);

        // 配置文件里手动打开时照原样传给识别器
        var on = new GlideShellConfig { Pinch = new PinchConfig { Enabled = true } };
        Assert.Equal(on.Recognition, on.EffectiveRecognition);
        Assert.True(on.EffectiveRecognition.PinchMm > 0);
    }

    [Fact]
    public void New_options_round_trip_through_the_config_file()
    {
        var c = new GlideShellConfig
        {
            Overview = new OverviewConfig { CloseButton = CloseButtonPlacement.Right, MiddleClick = WindowClickAction.None, RightClick = WindowClickAction.Close },
            Mouse = new MouseGesturesConfig { MiddleClick = MouseTapAction.ShowDesktop },
            Pinch = new PinchConfig { Enabled = true, In = PinchAction.Overview, Out = PinchAction.None },
        };
        string json = ConfigStore.Serialize(c);
        Assert.Contains("\"closeButton\": \"right\"", json, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("\"middleClick\": \"showDesktop\"", json, StringComparison.OrdinalIgnoreCase);
        var (back, problems) = ConfigStore.Parse(json);
        Assert.Empty(problems);
        Assert.Equal(c.Overview.CloseButton, back.Overview.CloseButton);
        Assert.Equal(c.Overview.RightClick, back.Overview.RightClick);
        Assert.Equal(c.Mouse.MiddleClick, back.Mouse.MiddleClick);
        Assert.Equal(c.Pinch, back.Pinch);
    }

    [Fact]
    public void Old_config_files_without_the_new_fields_get_the_defaults()
    {
        var (back, problems) = ConfigStore.Parse("""{ "overview": { "cardRadius": 12 }, "mouse": { "button": "middle" } }""");
        Assert.Empty(problems);
        Assert.Equal(CloseButtonPlacement.Left, back.Overview.CloseButton);
        Assert.Equal(WindowClickAction.Close, back.Overview.MiddleClick);
        Assert.Equal(MouseTapAction.None, back.Mouse.MiddleClick);
        Assert.Equal(new PinchConfig(), back.Pinch);
        Assert.False(back.Pinch.Enabled);
    }

    [Fact]
    public void Settings_window_round_trips_the_new_options_and_leaves_pinch_alone()
    {
        // 设置窗口里没有捏拢的选项：配置文件里手动写的值保存后原样保留
        var pinch = new PinchConfig { Enabled = true, In = PinchAction.Overview, Out = PinchAction.Launchpad };
        var c = new GlideShellConfig { Pinch = pinch };
        var model = SettingsModel.FromConfig(c) with
        {
            CloseButton = CloseButtonPlacement.Hidden,
            OverviewMiddleClick = WindowClickAction.None,
            OverviewRightClick = WindowClickAction.Close,
            MouseMiddleClick = MouseTapAction.ShowDesktop,
        };
        var (saved, problems) = model.ApplyTo(c);
        Assert.Empty(problems);
        Assert.Equal(CloseButtonPlacement.Hidden, saved.Overview.CloseButton);
        Assert.Equal(WindowClickAction.None, saved.Overview.MiddleClick);
        Assert.Equal(WindowClickAction.Close, saved.Overview.RightClick);
        Assert.Equal(MouseTapAction.ShowDesktop, saved.Mouse.MiddleClick);
        Assert.Equal(pinch, saved.Pinch);
        Assert.Equal(model, SettingsModel.FromConfig(saved) with { Actions = model.Actions, ExcludedProcesses = model.ExcludedProcesses, HotCorners = model.HotCorners, HiddenTrayApps = model.HiddenTrayApps, SearchExtraApps = model.SearchExtraApps });
    }

    [Fact]
    public void Close_button_goes_to_the_chosen_corner()
    {
        var tile = new RectD(100, 200, 400, 300);
        var left = CloseButton.Rect(tile, 1.0, CloseButtonPlacement.Left);
        var right = CloseButton.Rect(tile, 1.0, CloseButtonPlacement.Right);
        Assert.Equal(left.CenterY, right.CenterY, 6);
        Assert.Equal(tile.Left + CloseButton.DiameterDip * 0.3, left.CenterX, 6);
        Assert.Equal(tile.Right - CloseButton.DiameterDip * 0.3, right.CenterX, 6); // 右上：和左上对称
        Assert.Equal(left, CloseButton.Rect(tile, 1.0)); // 不指定时还是左上
    }
}
