namespace Darkraise.Win32UI.Tests;

using System.Runtime.InteropServices;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics.Direct2D;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using PointF = System.Drawing.PointF;

/// <summary>
/// Acceptance tests for the editor tool cursors spec, the Win32UI half: A5, the window half of A7 and the
/// <c>ApplyCursorNow</c> half of A9. The editor half is in <c>EditorToolCursorsAcceptanceTests</c> of the
/// editor test project.
/// </summary>
[Collection("ThemeManager")]
public class EditorToolCursorsAcceptanceTests
{
    public EditorToolCursorsAcceptanceTests()
    {
        ThemeManager.Initialize();
        D2DFactoryManager.Initialize();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Bitmap
    {
        public int Type;
        public int Width;
        public int Height;
        public int WidthBytes;
        public ushort Planes;
        public ushort BitsPixel;
        public IntPtr Bits;
    }

    [DllImport("gdi32.dll", EntryPoint = "GetObjectW")]
    private static extern int GetBitmapObject(IntPtr handle, int count, out Bitmap bitmap);

    // ---- A5 ------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(32)]
    [InlineData(48)]
    public void A5_FromGlyph_yields_a_pixelSize_square_cursor(int pixelSize)
    {
        using var cursor = CustomCursor.FromGlyph(
            CursorGlyph.Icon(IconKind.Pipette),
            new PointF(2, 22),
            CursorGlyph.Icon(IconKind.Plus),
            pixelSize
        );

        Assert.NotEqual(IntPtr.Zero, cursor.Handle);
        Assert.True(NativeMethods.GetIconInfo(cursor.Handle, out var info));
        try
        {
            Assert.NotEqual(IntPtr.Zero, info.hbmColor);
            Assert.True(GetBitmapObject(info.hbmColor, Marshal.SizeOf<Bitmap>(), out var color) > 0);
            Assert.Equal(pixelSize, color.Width);
            Assert.Equal(pixelSize, color.Height);
            Assert.Equal(32, color.BitsPixel);
        }
        finally
        {
            NativeMethods.DeleteObject(info.hbmColor);
            NativeMethods.DeleteObject(info.hbmMask);
        }
    }

    [Theory]
    [InlineData(32, 1.0, 32)]
    [InlineData(32, 2.0, 32)]
    [InlineData(48, 1.5, 48)]
    [InlineData(64, 1.0, 64)]
    [InlineData(0, 1.0, 32)]
    [InlineData(0, 1.25, 40)]
    [InlineData(0, 1.5, 48)]
    [InlineData(0, 2.0, 64)]
    [InlineData(0, 3.0, 96)]
    public void A5_SystemSizeFor_returns_the_metric_or_32_scaled_when_the_metric_is_0(int metric, double dpiScale, int expected)
    {
        Assert.Equal(expected, CustomCursor.SystemSizeFor(metric, dpiScale));
    }

    // ---- A7 (window half) ----------------------------------------------------------------------------------

    private const long AltDown = 0x20380001L;
    private const long AltUp = 0xC0380001L;
    private static readonly IntPtr VkMenu = (IntPtr)0x12;

    private sealed class Listener : Control
    {
        public int Calls { get; private set; }

        protected internal override void OnModifierKeysChanged() => Calls++;
    }

    [Fact]
    public void A7_an_alt_press_and_release_reach_the_hovered_control_and_leave_the_menu_bar_behaviour_alone()
    {
        var window = new Window { Width = 800, Height = 600 };
        var menu = new Menu { Width = 400, Height = 32 };
        var top = new MenuItem { Text = "File" };
        top.Children.Add(new MenuItem { Text = "Item" });
        menu.Items.Add(top);
        window.Add(menu);
        var listener = new Listener { Width = 100, Height = 50 };
        window.Add(listener);
        listener.IsVisualNode = true;
        listener.ArrangeOverride(new Rectangle(0, 0, 100, 50));
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        router.HandleMouseMove(50, 25);
        Assert.Same(listener, router.HoveredControl);

        var down = window.HandleMessageForTest(NativeConstants.WM_SYSKEYDOWN, VkMenu, (nint)AltDown);

        Assert.Equal(1, listener.Calls);
        Assert.Equal(IntPtr.Zero, down);
        Assert.True(router.IsAltArmedForTest);
        Assert.False(router.IsMenuBarActive);

        var up = window.HandleMessageForTest(NativeConstants.WM_SYSKEYUP, VkMenu, unchecked((nint)AltUp));

        Assert.Equal(2, listener.Calls);
        Assert.Equal(IntPtr.Zero, up);
        Assert.True(router.IsMenuBarActive);
    }

    [Fact]
    public void A7_other_keys_and_key_repeats_are_not_delivered()
    {
        var window = new Window { Width = 800, Height = 600 };
        var listener = new Listener { Width = 100, Height = 50 };
        window.Add(listener);
        listener.IsVisualNode = true;
        listener.ArrangeOverride(new Rectangle(0, 0, 100, 50));
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        router.HandleMouseMove(50, 25);

        window.HandleMessageForTest(NativeConstants.WM_KEYDOWN, (IntPtr)0x41, (nint)0x1E0001L);
        Assert.Equal(0, listener.Calls);

        window.HandleMessageForTest(NativeConstants.WM_KEYDOWN, (IntPtr)0x10, (nint)0x2A0001L);
        Assert.Equal(1, listener.Calls);

        window.HandleMessageForTest(NativeConstants.WM_KEYDOWN, (IntPtr)0x10, (nint)0x402A0001L);
        Assert.Equal(1, listener.Calls);

        window.HandleMessageForTest(NativeConstants.WM_KEYUP, (IntPtr)0x10, unchecked((nint)0xC02A0001L));
        Assert.Equal(2, listener.Calls);
    }

    // ---- A9 (neg; ApplyCursorNow half) -----------------------------------------------------------------------

    private sealed class Probe : Control { }

    private static (Window Window, InputRouter Router, Probe Probe, List<IntPtr> Applied) Hovered(bool pointerInClient)
    {
        var window = new Window { Width = 800, Height = 600 };
        var probe = new Probe
        {
            Width = 100,
            Height = 50,
            Cursor = CursorType.SizeAll,
        };
        window.Add(probe);
        probe.IsVisualNode = true;
        probe.ArrangeOverride(new Rectangle(0, 0, 100, 50));
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        router.HandleMouseMove(50, 25);
        var applied = new List<IntPtr>();
        window.SetCursorForTest = applied.Add;
        window.PointerInClientForTest = () => pointerInClient;
        return (window, router, probe, applied);
    }

    [Fact]
    public void A9_the_hovered_control_with_the_pointer_in_the_client_area_does_apply()
    {
        var (_, router, probe, applied) = Hovered(pointerInClient: true);
        Assert.Same(probe, router.HoveredControl);

        probe.ApplyCursorNow();

        Assert.Equal([Window.StockCursorHandle(NativeConstants.IDC_SIZEALL)], applied);
    }

    [Fact]
    public void A9_nothing_is_applied_with_the_pointer_outside_the_client_area()
    {
        var (_, router, probe, applied) = Hovered(pointerInClient: false);
        Assert.Same(probe, router.HoveredControl);

        probe.ApplyCursorNow();

        Assert.Empty(applied);
    }

    [Fact]
    public void A9_nothing_is_applied_for_a_control_that_is_not_the_hovered_one()
    {
        var (window, router, probe, applied) = Hovered(pointerInClient: true);
        var other = new Probe { Cursor = CursorType.Hand };
        window.Add(other);
        Assert.NotSame(other, router.HoveredControl);

        other.ApplyCursorNow();

        Assert.Empty(applied);
        Assert.Same(probe, router.HoveredControl);
    }

    [Fact]
    public void A9_nothing_is_applied_once_the_router_has_cleared_its_hovered_control_on_mouse_leave()
    {
        var (_, router, probe, applied) = Hovered(pointerInClient: true);

        router.HandleMouseLeave();
        probe.ApplyCursorNow();

        Assert.Null(router.HoveredControl);
        Assert.Empty(applied);
    }
}
