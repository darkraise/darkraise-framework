namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class ApplyCursorNowTests
{
    public ApplyCursorNowTests() => ThemeManager.Initialize();

    private sealed class Probe : Control { }

    /// <summary>A window with one probe under the pointer, SetCursor redirected into a list, no HWND.</summary>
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
    public void TheHoveredControlsCursorIsApplied_WithThePointerInTheClientArea()
    {
        var (_, _, probe, applied) = Hovered(pointerInClient: true);

        probe.ApplyCursorNow();

        Assert.Equal([Window.StockCursorHandle(NativeConstants.IDC_SIZEALL)], applied);
    }

    [Fact]
    public void NothingIsApplied_WithThePointerOutsideTheClientArea()
    {
        var (_, _, probe, applied) = Hovered(pointerInClient: false);

        probe.ApplyCursorNow();

        Assert.Empty(applied);
    }

    [Fact]
    public void NothingIsApplied_ForAControlThatIsNotHovered()
    {
        var (window, _, _, applied) = Hovered(pointerInClient: true);
        var other = new Probe { Cursor = CursorType.Hand };
        window.Add(other);

        other.ApplyCursorNow();

        Assert.Empty(applied);
    }

    [Fact]
    public void NothingIsApplied_AfterThePointerLeavesTheWindow()
    {
        var (_, router, probe, applied) = Hovered(pointerInClient: true);
        router.HandleMouseLeave();

        probe.ApplyCursorNow();

        Assert.Empty(applied);
    }

    [Fact]
    public void UnderCapture_OnlyTheCapturingControlApplies()
    {
        var (window, _, probe, applied) = Hovered(pointerInClient: true);
        var other = new Probe { Cursor = CursorType.Hand };
        window.Add(other);
        other.CaptureMouse();

        probe.ApplyCursorNow();
        Assert.Empty(applied);

        other.ApplyCursorNow();
        Assert.Equal([Window.StockCursorHandle(NativeConstants.IDC_HAND)], applied);
    }

    [Fact]
    public void ACustomCursorWinsOverTheStockOne()
    {
        var (_, _, probe, applied) = Hovered(pointerInClient: true);
        var bgra = new byte[] { 0, 0, 255, 255 };
        using var custom = CustomCursor.FromBgra(bgra, 1, 1, 0, 0);
        probe.CustomCursor = custom;

        probe.ApplyCursorNow();

        Assert.Equal([custom.Handle], applied);
    }

    [Fact]
    public void AControlWithNoWindow_DoesNothing()
    {
        new Probe().ApplyCursorNow();
    }
}
