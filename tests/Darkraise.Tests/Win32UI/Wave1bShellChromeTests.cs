namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// Task 8.3 Wave 1b: window-shell / status chrome keyboard + state findings — ThemeSwitcher
/// (MS-26), ThemeAccentSwatch (MS-29), NotificationBell (SF-21). Icon-chrome that paints a focus
/// ring must be keyboard-operable (design-system.md §10) and carry the full §6 matrix.
/// </summary>
[Collection("ThemeManager")]
public class Wave1bShellChromeTests
{
    public Wave1bShellChromeTests() => ThemeManager.Initialize();

    private const int VkReturn = 0x0D;
    private const int VkSpace = 0x20;

    // ── ThemeAccentSwatch (MS-29): keyboard-operable, ringed, and hover actually visible ──

    [Fact]
    public void AccentSwatch_EnterAndSpace_Activate()
    {
        var swatch = new ThemeAccentSwatch(AccentPreset.Emerald);
        int clicks = 0;
        swatch.Click += () => clicks++;

        Assert.True(swatch.OnKeyDown(VkReturn));
        Assert.Equal(1, clicks);

        Assert.True(swatch.OnKeyDown(VkSpace));
        swatch.OnKeyUp(VkSpace);
        Assert.Equal(2, clicks);
    }

    [Fact]
    public void AccentSwatch_RingsOnKeyboardFocus_CircularRadius()
    {
        var swatch = new ThemeAccentSwatch(AccentPreset.Emerald);
        Assert.Null(swatch.CurrentBoxStyle.FocusRing);

        swatch.IsFocusVisible = true;
        Assert.NotNull(swatch.CurrentBoxStyle.FocusRing);
        Assert.Equal(12f, swatch.CurrentBoxStyle.Radius.TopLeft); // 24px swatch — ring follows the circle
    }

    [Fact]
    public void AccentSwatch_HoverFill_IsTheLightnessShift_NotOverdrawn()
    {
        // MS-29 (KNOWN since 2026-07-02): the hovered, non-active branch painted the lightened
        // fill and immediately over-drew it with the plain base color at identical bounds.
        // The hovered swatch must paint exactly ONE full-radius fill, and it must be shifted.
        var swatch = new ThemeAccentSwatch(AccentPreset.Emerald);
        swatch.IsHovered = true;

        var ctx = new RecordingDrawingContext();
        swatch.OnPaintContent(ctx, new Rectangle(0, 0, 24, 24));

        var baseColor = AccentColor.GetBaseColor(AccentPreset.Emerald);
        var fills = ctx.Rects.FindAll(r => r.Op == "FillEllipse");
        var fill = Assert.Single(fills);
        Assert.Equal(ColorHelper.ShiftLightness(baseColor, 0.10f), fill.Color);
    }

    // ── ThemeSwitcher (MS-26): keyboard open, open holds the fill, tooltip, ring ──

    [Fact]
    public void ThemeSwitcher_EnterOpensThePopover()
    {
        var switcher = new ThemeSwitcher();
        switcher.PopoverForTest.HwndFreeOpenForTest = true;

        Assert.True(switcher.OnKeyDown(VkReturn));

        Assert.True(switcher.PopoverForTest.IsOpen);
        Assert.Equal(IntPtr.Zero, switcher.PopoverForTest.Handle); // no ghost HWND leaked
    }

    [Fact]
    public void ThemeSwitcher_OpenHoldsTheHoverFill()
    {
        var t = ThemeManager.Current;
        var switcher = new ThemeSwitcher();
        switcher.PopoverForTest.HwndFreeOpenForTest = true;

        Assert.Equal(0, switcher.CurrentBoxStyle.Background!.Value.A); // rest: alpha-0

        switcher.OnClick(); // real open pipeline (HWND-free) — Opened fires the restyle
        Assert.Equal(IntPtr.Zero, switcher.PopoverForTest.Handle);

        var held = switcher.CurrentBoxStyle.Background!.Value;
        Assert.Equal(t.HoverStepFor(switcher.HostSurface), held); // open holds the hover step
        Assert.Equal(255, held.A);
    }

    [Fact]
    public void ThemeSwitcher_CarriesTooltip_AndRing()
    {
        var switcher = new ThemeSwitcher();
        Assert.Equal("Appearance", switcher.TooltipForTest.Text);

        switcher.IsFocusVisible = true;
        Assert.NotNull(switcher.CurrentBoxStyle.FocusRing);
    }

    // ── NotificationBell (SF-21): full icon-button recipe ──

    [Fact]
    public void Bell_EnterAndSpace_FireClick()
    {
        var bell = new NotificationBell();
        int clicks = 0;
        bell.Click += () => clicks++;

        Assert.True(bell.OnKeyDown(VkReturn));
        Assert.Equal(1, clicks);
        Assert.True(bell.OnKeyDown(VkSpace));
        bell.OnKeyUp(VkSpace);
        Assert.Equal(2, clicks);
    }

    [Fact]
    public void Bell_CellSquare_RadiusMd_HostRelativeSteps_Ring()
    {
        var t = ThemeManager.Current;
        var bell = new NotificationBell();

        // status.md: 32×32 Cell square at RadiusMd — not a circle.
        Assert.Equal(t.Cell, bell.MeasureOverride(new Size(500, 500)).Width);
        Assert.Equal(t.RadiusMd, bell.CurrentBoxStyle.Radius.TopLeft);

        bell.IsHovered = true;
        Assert.Equal(t.HoverStepFor(bell.HostSurface), bell.CurrentBoxStyle.Background);
        bell.IsPressed = true;
        Assert.Equal(t.PressStepFor(bell.HostSurface), bell.CurrentBoxStyle.Background);

        bell.IsFocusVisible = true;
        Assert.NotNull(bell.CurrentBoxStyle.FocusRing);
    }

    [Fact]
    public void Bell_TooltipNamesTheResult_WithUnreadCount()
    {
        var bell = new NotificationBell();
        Assert.Equal("Notifications", bell.TooltipForTest.Text);
        bell.UnreadCount = 3;
        Assert.Equal("Notifications (3 unread)", bell.TooltipForTest.Text);
    }
}
