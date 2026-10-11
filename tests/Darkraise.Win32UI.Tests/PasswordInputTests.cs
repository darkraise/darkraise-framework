namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class PasswordInputTests
{
    public PasswordInputTests() => ThemeManager.Initialize();

    private static void ClickToggle(PasswordInput pi) => pi.ToggleForTest.OnMouseDown(MouseButton.Left, 5, 5);

    [Fact]
    public void Field_IsMasked_ByDefault()
    {
        var pi = new PasswordInput();
        Assert.True(pi.InputBox.IsPassword);
        Assert.False(pi.Revealed);
    }

    [Fact]
    public void Toggle_RevealsThenHidesPassword()
    {
        var pi = new PasswordInput();

        ClickToggle(pi);
        Assert.True(pi.Revealed);
        Assert.False(pi.InputBox.IsPassword);

        ClickToggle(pi);
        Assert.False(pi.Revealed);
        Assert.True(pi.InputBox.IsPassword);
    }

    [Fact]
    public void Toggle_SwapsIcon_EyeWhenMasked_EyeOffWhenRevealed()
    {
        var pi = new PasswordInput();
        Assert.Equal(IconKind.Eye, pi.ToggleForTest.CurrentIconForTest);

        ClickToggle(pi);
        Assert.Equal(IconKind.EyeOff, pi.ToggleForTest.CurrentIconForTest);

        ClickToggle(pi);
        Assert.Equal(IconKind.Eye, pi.ToggleForTest.CurrentIconForTest);
    }

    [Fact]
    public void Toggle_WhenDisabled_DoesNotReveal()
    {
        var pi = new PasswordInput { Enabled = false };

        ClickToggle(pi);

        Assert.False(pi.Revealed);
        Assert.True(pi.InputBox.IsPassword);
    }

    [Fact]
    public void VisibilityChanged_FiresWithNewState()
    {
        var pi = new PasswordInput();
        var states = new List<bool>();
        pi.VisibilityChanged += revealed => states.Add(revealed);

        ClickToggle(pi);
        ClickToggle(pi);

        Assert.Equal(new[] { true, false }, states);
    }

    [Fact]
    public void Proxies_Text_Placeholder_HasError_ToField()
    {
        var pi = new PasswordInput
        {
            Text = "hunter2",
            Placeholder = "enter password",
            HasError = true,
        };

        Assert.Equal("hunter2", pi.InputBox.Text);
        Assert.Equal("enter password", pi.InputBox.Placeholder);
        Assert.True(pi.InputBox.HasError);
    }

    [Fact]
    public void Proxies_PasswordChar_ToField()
    {
        var pi = new PasswordInput { PasswordChar = '*' };
        Assert.Equal('*', pi.InputBox.PasswordChar);
    }

    [Fact]
    public void Well_FillsSurfaceSunken_NotPageBackground()
    {
        var pi = new PasswordInput();
        Assert.Equal(ThemeManager.Current.SurfaceSunken, pi.CurrentBoxStyle.Background);
    }

    // ── §6/TI-6 + TI-8: the halo is keyboard-only and turns destructive while invalid ──

    [Fact]
    public void ErrorBorder_BeatsFocusBorder_WhileInvalid()
    {
        // TI-8: while typing in an invalid field the Destructive border must persist — error
        // outranks focus for the border color (mirrors TextBox.ComputeBoxStyle's order); the
        // keyboard halo, not the border, carries the focus signal on an invalid field.
        var t = ThemeManager.Current;
        var pi = new PasswordInput { HasError = true };

        pi.InputBox.IsFocused = true;
        pi.InputBox.OnGotFocus();

        Assert.Equal(t.Destructive.Base, pi.CurrentBoxStyle.BorderColor);
    }

    [Fact]
    public void ShellHalo_KeyboardOnly_DestructiveWhileInvalid()
    {
        var t = ThemeManager.Current;
        var pi = new PasswordInput();

        pi.InputBox.OnGotFocus(); // pointer focus: no ring
        Assert.Null(pi.CurrentBoxStyle.FocusRing);

        pi.InputBox.IsFocusVisible = true;
        var ring = pi.CurrentBoxStyle.FocusRing;
        Assert.NotNull(ring);
        Assert.Equal(t.Primary.Base.WithAlpha((byte)(255 * ThemeTokens.FocusHaloAlpha)), ring!.Value.Color);

        pi.HasError = true;
        ring = pi.CurrentBoxStyle.FocusRing;
        Assert.Equal(t.Destructive.Base.WithAlpha((byte)(255 * ThemeTokens.FocusHaloAlpha)), ring!.Value.Color);
    }
}
