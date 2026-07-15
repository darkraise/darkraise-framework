namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// Task 8.4 invalidation-hygiene sweep (§M #22/#23/#30, A-15, SF-9, CL-25 slice): state props must
/// invalidate from their setter; SIZE-affecting props must additionally RequestHostLayout — a repaint
/// alone leaves stale layout until something else re-arranges (design-system §13.8). The observable
/// HWND-free contract is the host PerformLayout call (RequestHostLayout) and the cached-box-style
/// refresh (InvalidateBoxStyle); a plain Invalidate has no HWND-free observable, so pure-repaint
/// setters are pinned only via their same-value guard where a side effect exists.
/// </summary>
[Collection("ThemeManager")]
public class InvalidationHygieneTests
{
    public InvalidationHygieneTests() => ThemeManager.Initialize();

    private sealed class CountingHost : Panel
    {
        public int Layouts;

        public override void PerformLayout()
        {
            Layouts++;
            base.PerformLayout();
        }
    }

    private static (CountingHost Host, T Control) Hosted<T>(T control)
        where T : Control
    {
        var host = new CountingHost();
        host.Add(control);
        return (host, control);
    }

    private static void AssertRelayouts(CountingHost host, System.Action change, System.Action sameValue)
    {
        int baseline = host.Layouts;
        sameValue();
        Assert.Equal(baseline, host.Layouts); // guarded setter: same value must not relayout
        change();
        Assert.Equal(baseline + 1, host.Layouts); // changed value re-measures via the host
    }

    // ── §M #23 / M-6: Icon.IconSize drives MeasureOverride ──

    [Fact]
    public void Icon_IconSize_Change_RequestsHostLayout_SameValueDoesNot()
    {
        var (host, icon) = Hosted(new Icon { Kind = IconKind.House, IconSize = 24f });
        AssertRelayouts(host, () => icon.IconSize = 32f, () => icon.IconSize = 24f);
    }

    // ── §M #22 / SF-9: Alert.Title/Description drive measured height ──

    [Fact]
    public void Alert_Title_Change_RequestsHostLayout_SameValueDoesNot()
    {
        var (host, alert) = Hosted(new Alert { Title = "A" });
        AssertRelayouts(host, () => alert.Title = "B", () => alert.Title = "A");
    }

    [Fact]
    public void Alert_Description_Change_RequestsHostLayout_SameValueDoesNot()
    {
        var (host, alert) = Hosted(new Alert { Description = "one line" });
        AssertRelayouts(host, () => alert.Description = "two lines now", () => alert.Description = "one line");
    }

    // ── SF-9: Kbd.Text/Size drive measured width and cap height ──

    [Fact]
    public void Kbd_Text_Change_RequestsHostLayout_SameValueDoesNot()
    {
        var (host, kbd) = Hosted(new Kbd { Text = "K" });
        AssertRelayouts(host, () => kbd.Text = "Ctrl", () => kbd.Text = "K");
    }

    [Fact]
    public void Kbd_Size_Change_RequestsHostLayout_SameValueDoesNot()
    {
        var (host, kbd) = Hosted(new Kbd { Text = "K", Size = Kbd.KbdSize.Md });
        AssertRelayouts(host, () => kbd.Size = Kbd.KbdSize.Lg, () => kbd.Size = Kbd.KbdSize.Md);
    }

    // ── SF-9: CircularProgressBar.Size / Spinner.Size drive the measured diameter ──

    [Fact]
    public void CircularProgressBar_Size_Change_RequestsHostLayout_SameValueDoesNot()
    {
        var (host, bar) = Hosted(new CircularProgressBar { Size = CircularProgressBar.CircularProgressSize.Md });
        AssertRelayouts(
            host,
            () => bar.Size = CircularProgressBar.CircularProgressSize.Lg,
            () => bar.Size = CircularProgressBar.CircularProgressSize.Md
        );
    }

    [Fact]
    public void Spinner_Size_Change_RequestsHostLayout_SameValueDoesNot()
    {
        var (host, spinner) = Hosted(new Spinner { Size = Spinner.SpinnerSize.Md });
        AssertRelayouts(host, () => spinner.Size = Spinner.SpinnerSize.Lg, () => spinner.Size = Spinner.SpinnerSize.Md);
    }

    // ── A-15: Button.Icon/IconSize and Toggle.Text/Icon/IconSize drive measured width ──

    [Fact]
    public void Button_Icon_Change_RequestsHostLayout_SameValueDoesNot()
    {
        var (host, button) = Hosted(new Button { Text = "Save" });
        AssertRelayouts(host, () => button.Icon = IconKind.Save, () => button.Icon = null);
    }

    [Fact]
    public void Button_IconSize_Change_RequestsHostLayout_SameValueDoesNot()
    {
        var (host, button) = Hosted(new Button { Text = "Save", Icon = IconKind.Save });
        AssertRelayouts(host, () => button.IconSize = 20f, () => button.IconSize = 16f);
    }

    [Fact]
    public void Button_Variant_Setter_RefreshesCachedBoxStyle()
    {
        var button = new Button { Text = "Delete" };
        _ = button.CurrentBoxStyle; // prime — fails on a stale cache if the setter only repaints
        button.Variant = ButtonVariant.Destructive;
        Assert.Equal(ThemeManager.Current.Destructive.Base, button.CurrentBoxStyle.Background);
    }

    [Fact]
    public void Toggle_Text_Change_RequestsHostLayout_SameValueDoesNot()
    {
        var (host, toggle) = Hosted(new Toggle { Text = "On" });
        AssertRelayouts(host, () => toggle.Text = "Enabled", () => toggle.Text = "On");
    }

    [Fact]
    public void Toggle_Icon_Change_RequestsHostLayout_SameValueDoesNot()
    {
        var (host, toggle) = Hosted(new Toggle());
        AssertRelayouts(host, () => toggle.Icon = IconKind.Sun, () => toggle.Icon = null);
    }

    [Fact]
    public void Toggle_IconSize_Change_RequestsHostLayout_SameValueDoesNot()
    {
        var (host, toggle) = Hosted(new Toggle { Icon = IconKind.Sun, Text = "Theme" });
        AssertRelayouts(host, () => toggle.IconSize = 20f, () => toggle.IconSize = 16f);
    }

    [Fact]
    public void ToggleSwitch_Label_Change_RequestsHostLayout_SameValueDoesNot()
    {
        var (host, sw) = Hosted(new ToggleSwitch { Label = "Wifi" });
        AssertRelayouts(host, () => sw.Label = "Bluetooth", () => sw.Label = "Wifi");
    }

    // ── CL-25 slice: Divider.Orientation swaps the measured axes ──

    [Fact]
    public void Divider_Orientation_Change_RequestsHostLayout_SameValueDoesNot()
    {
        var (host, divider) = Hosted(new Divider());
        AssertRelayouts(
            host,
            () => divider.Orientation = Orientation.Vertical,
            () => divider.Orientation = Orientation.Horizontal
        );
    }
}
