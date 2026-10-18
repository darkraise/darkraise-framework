namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class EnabledChangedHookTests
{
    public EnabledChangedHookTests() => ThemeManager.Initialize();

    private sealed class Probe : Control
    {
        public int Calls;

        protected override void OnEnabledChanged() => Calls++;
    }

    [Fact]
    public void HookRunsOnEveryChangeOnly()
    {
        var probe = new Probe();

        probe.Enabled = false;
        probe.Enabled = false;
        probe.Enabled = true;

        Assert.Equal(2, probe.Calls);
    }

    [Theory]
    [InlineData(ButtonVariant.Primary)]
    [InlineData(ButtonVariant.Secondary)]
    public void HoldsPressedPaintsThePressedFill(ButtonVariant variant)
    {
        var pressed = new Button { Text = "Save", Variant = variant };
        pressed.IsPressed = true;
        pressed.OnMouseDown(MouseButton.Left, 0, 0);
        var latched = new Button
        {
            Text = "Save",
            Variant = variant,
            HoldsPressed = true,
        };

        Assert.Equal(pressed.CurrentBoxStyle.Background, latched.CurrentBoxStyle.Background);
    }

    [Fact]
    public void ReleasingTheLatchRestoresRest()
    {
        var rest = new Button { Text = "Save", Variant = ButtonVariant.Primary };
        var button = new Button
        {
            Text = "Save",
            Variant = ButtonVariant.Primary,
            HoldsPressed = true,
        };

        button.HoldsPressed = false;

        Assert.Equal(rest.CurrentBoxStyle.Background, button.CurrentBoxStyle.Background);
    }
}
