namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// Task 8.3 Wave 1b: the review's focusable-but-keyboard-dead controls (SF-21, MS-26, MS-29,
/// CL-20, plus the Phase-4 triage's silent tab stops — standalone RadioButton, SidebarItem,
/// SidebarCollapseButton, SignaturePad). Every focusable that paints a focus ring must be
/// keyboard-operable (design-system.md §10) and carry the §6 focus-visible treatment.
/// </summary>
[Collection("ThemeManager")]
public class Wave1bKeyboardFocusablesTests
{
    public Wave1bKeyboardFocusablesTests() => ThemeManager.Initialize();

    private const int VkReturn = 0x0D;
    private const int VkSpace = 0x20;
    private const int VkEnd = 0x23;
    private const int VkHome = 0x24;
    private const int VkLeft = 0x25;
    private const int VkRight = 0x27;
    private const int VkDelete = 0x2E;
    private const int VkZ = 0x5A;

    // ── Standalone RadioButton: Space selects, Enter never (selection.md) ──

    [Fact]
    public void RadioButton_Space_Selects_EnterDoesNot()
    {
        var radio = new RadioButton();
        Assert.False(radio.IsSelected);

        Assert.False(radio.OnKeyDown(VkReturn)); // Enter never toggles selection controls

        Assert.True(radio.OnKeyDown(VkSpace)); // arms
        radio.OnKeyUp(VkSpace); // fires
        Assert.True(radio.IsSelected);
    }

    // ── SidebarItem / SidebarCollapseButton: Enter/Space activate; §6 ring ──

    [Fact]
    public void SidebarItem_EnterFiresClick_AndRingsOnKeyboardFocus()
    {
        var item = new SidebarItem(IconKind.House, "Home");
        int clicks = 0;
        item.Click += () => clicks++;

        Assert.True(item.OnKeyDown(VkReturn));
        Assert.Equal(1, clicks);

        Assert.Null(item.CurrentBoxStyle.FocusRing);
        item.IsFocusVisible = true;
        Assert.NotNull(item.CurrentBoxStyle.FocusRing);
    }

    [Fact]
    public void SidebarCollapseButton_SpaceFiresClickOnKeyUp_AndRings()
    {
        var button = new SidebarCollapseButton();
        int clicks = 0;
        button.Click += () => clicks++;

        Assert.True(button.OnKeyDown(VkSpace));
        Assert.Equal(0, clicks); // Space arms on down...
        button.OnKeyUp(VkSpace);
        Assert.Equal(1, clicks); // ...and fires on up

        button.IsFocusVisible = true;
        Assert.NotNull(button.CurrentBoxStyle.FocusRing);
    }

    [Fact]
    public void SidebarCollapseButton_StateSteps_AreHostRelative()
    {
        // §3.1/§6: hover = one visible step above the ACTUAL host, press one further. On the
        // Sidebar host (rung 1) that resolves to the Surface2/Surface3 pair.
        var t = ThemeManager.Current;
        var button = new SidebarCollapseButton();
        var host = new Panel { Surface = SurfaceLevel.Sidebar };
        host.Add(button);
        host.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(host);
        host.ArrangeOverride(new Rectangle(0, 0, 60, 40));

        button.IsHovered = true;
        Assert.Equal(t.HoverStepFor(button.HostSurface), button.CurrentBoxStyle.Background);
        Assert.Equal(t.Surface2, button.CurrentBoxStyle.Background);

        button.IsPressed = true;
        Assert.Equal(t.PressStepFor(button.HostSurface), button.CurrentBoxStyle.Background);
        Assert.Equal(t.Surface3, button.CurrentBoxStyle.Background);
    }

    // ── SignaturePad (M-16 slice): Ctrl+Z undo, Delete/Backspace clear, §6 ring ──

    private static SignaturePad PadWithOneStroke()
    {
        var pad = new SignaturePad { Width = 300, Height = 150 };
        pad.ArrangeOverride(new Rectangle(0, 0, 300, 150));
        pad.OnMouseDown(MouseButton.Left, 10, 10);
        pad.IsPressed = true; // the router arms this on a real press; OnMouseMove gates on it
        pad.OnMouseMove(40, 40);
        pad.OnMouseUp(MouseButton.Left, 40, 40);
        Assert.False(pad.IsEmpty);
        return pad;
    }

    [Fact]
    public void SignaturePad_CtrlZ_UndoesLastStroke()
    {
        var pad = PadWithOneStroke();
        Assert.True(pad.OnKeyDown(VkZ, ctrl: true));
        Assert.True(pad.IsEmpty);
    }

    [Fact]
    public void SignaturePad_Delete_ClearsThePad()
    {
        var pad = PadWithOneStroke();
        Assert.True(pad.OnKeyDown(VkDelete, ctrl: false));
        Assert.True(pad.IsEmpty);
    }

    [Fact]
    public void SignaturePad_RingsOnKeyboardFocus()
    {
        var pad = new SignaturePad();
        Assert.Null(pad.CurrentBoxStyle.FocusRing);
        pad.IsFocusVisible = true;
        Assert.NotNull(pad.CurrentBoxStyle.FocusRing);
    }

    // ── Carousel (CL-20): one tab stop, Left/Right/Home/End, viewport ring ──

    private static Carousel ThreeSlideCarousel()
    {
        var carousel = new Carousel();
        carousel.Add(new Panel());
        carousel.Add(new Panel());
        carousel.Add(new Panel());
        return carousel;
    }

    [Fact]
    public void Carousel_IsFocusable_ArrowsNavigate_HomeEndJump()
    {
        var carousel = ThreeSlideCarousel();
        Assert.True(carousel.Focusable);

        Assert.True(carousel.OnKeyDown(VkRight));
        Assert.Equal(1, carousel.ActiveIndex);
        Assert.True(carousel.OnKeyDown(VkLeft));
        Assert.Equal(0, carousel.ActiveIndex);
        Assert.True(carousel.OnKeyDown(VkEnd));
        Assert.Equal(2, carousel.ActiveIndex);
        Assert.True(carousel.OnKeyDown(VkHome));
        Assert.Equal(0, carousel.ActiveIndex);
    }

    [Fact]
    public void Carousel_ViewportRingsOnKeyboardFocus()
    {
        var carousel = ThreeSlideCarousel();
        Assert.Null(carousel.CurrentBoxStyle.FocusRing);
        carousel.IsFocusVisible = true;
        Assert.NotNull(carousel.CurrentBoxStyle.FocusRing);
    }
}
