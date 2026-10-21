namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class InputRouterCaptureTests
{
    public InputRouterCaptureTests() => ThemeManager.Initialize();

    private sealed class GripProbe : Control
    {
        public int Moves;
        public int Clicks;

        public GripProbe() => Focusable = true;

        protected internal override void OnMouseMove(int x, int y)
        {
            // Mirrors DockPaneResizeGrip: drag work only happens while pressed.
            if (IsPressed)
                Moves++;
        }

        protected internal override void OnClick() => Clicks++;
    }

    /// <summary>Raises a right-click the way the editor's tiles and rail slots do: only for a release that landed on it.</summary>
    private sealed class RightClickProbe : Control
    {
        public int RightClicks;
        public readonly List<bool> LandedOutside = [];

        public bool LandedOutsideNow => ReleaseLandedOutside;

        protected internal override void OnMouseUp(MouseButton button, int x, int y)
        {
            LandedOutside.Add(ReleaseLandedOutside);
            if (button == MouseButton.Right && !ReleaseLandedOutside)
                RightClicks++;
        }
    }

    private static (GripProbe Grip, InputRouter Router) Arrange()
    {
        var window = new Window { Width = 800, Height = 600 };
        var grip = new GripProbe { Width = 8, Height = 100 };
        window.Add(grip);
        grip.IsVisualNode = true;
        grip.ArrangeOverride(new Rectangle(0, 0, 8, 100));
        return (grip, new InputRouter(window));
    }

    [Fact]
    public void CapturedControl_StaysPressed_WhileDraggingOffIt()
    {
        var (grip, router) = Arrange();

        router.HandleMouseDown(MouseButton.Left, 4, 50);
        Assert.True(grip.IsPressed);
        router.Capture(grip); // what DockPaneResizeGrip.OnMouseDown does to own the drag

        // A resize drag leaves the 8px grip immediately; capture must keep the drag alive.
        router.HandleMouseMove(300, 50);
        Assert.True(grip.IsPressed);
        Assert.Equal(1, grip.Moves);

        router.HandleMouseUp(MouseButton.Left, 300, 50);
        router.ReleaseCapture();
        Assert.False(grip.IsPressed);
        Assert.Equal(0, grip.Clicks); // released off the control — no click
    }

    [Fact]
    public void PressedControl_WithoutCapture_TracksHoverWhileDragging()
    {
        var (grip, router) = Arrange();

        router.HandleMouseDown(MouseButton.Left, 4, 50);
        Assert.True(grip.IsPressed);

        router.HandleMouseMove(300, 50); // dragged off, no capture — visually un-pressed
        Assert.False(grip.IsPressed);

        router.HandleMouseMove(4, 50); // dragged back — re-pressed
        Assert.True(grip.IsPressed);
    }

    [Fact]
    public void ARightPressDraggedOffAndReleasedElsewhere_ReachesTheArmedControlAsLandedOutside_AndRaisesNoRightClick()
    {
        var window = new Window { Width = 800, Height = 600 };
        var probe = new RightClickProbe { Width = 100, Height = 40 };
        window.Add(probe);
        probe.IsVisualNode = true;
        probe.ArrangeOverride(new Rectangle(0, 0, 100, 40));
        var router = new InputRouter(window);

        router.HandleMouseDown(MouseButton.Right, 50, 20);
        router.HandleMouseMove(300, 300);
        router.HandleMouseUp(MouseButton.Right, 300, 300);

        Assert.Equal([true], probe.LandedOutside); // the armed control still gets its release
        Assert.Equal(0, probe.RightClicks);
        Assert.False(probe.LandedOutsideNow); // the flag lives only for the dispatch

        router.HandleMouseDown(MouseButton.Right, 50, 20);
        router.HandleMouseUp(MouseButton.Right, 60, 20);

        Assert.Equal([true, false], probe.LandedOutside);
        Assert.Equal(1, probe.RightClicks);
    }

    // ── T-6.15: the Sheet grab-handle drag takes the mouse capture, so EVERY way the drag can end
    // must give it back. A leaked capture routes all subsequent mouse input to the dismissed sheet
    // and the whole window stops responding to clicks, so each exit path gets its own pin. ──

    // Sheet in an 800x600 host: sheet (0, 120, 800, 480), grab band (0, 120, 800, 16).
    private const int PillPressX = 400;
    private const int PillPressY = 126;

    // Wires the sheet's real InputRouter onto the Window itself (the SetInputRouterForTest seam)
    // so Control.HasMouseCapture resolves through the same router these tests inspect.
    private static (Sheet Sheet, Window Window, InputRouter Router) ArrangeSheet()
    {
        var window = new Window { Width = 800, Height = 600 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        var sheet = new Sheet();
        window.Add(sheet);
        // Opening re-attaches the sheet to the end of the window's children (Detach + Add), which
        // clears IsVisualNode and re-runs the window's layout — so size it AFTER opening, or the
        // hit-test walk skips it and no press ever reaches OnMouseDown.
        sheet.IsOpen = true; // no FrameScheduler -> snaps shown
        sheet.IsVisualNode = true;
        sheet.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        Assert.Equal(800, sheet.Width);
        return (sheet, window, router);
    }

    private static Sheet BeginGrabberDrag()
    {
        var (sheet, _, _) = ArrangeSheet();
        sheet.OnMouseDown(MouseButton.Left, PillPressX, PillPressY);
        sheet.OnMouseMove(PillPressX, PillPressY + 60);
        Assert.True(sheet.HasMouseCapture); // precondition for every release assertion below
        return sheet;
    }

    [Fact]
    public void GrabberPress_CapturesTheMouse_ThroughTheWindowsRealRouter()
    {
        var (sheet, _, router) = ArrangeSheet();
        Assert.False(sheet.HasMouseCapture);

        router.HandleMouseDown(MouseButton.Left, PillPressX, PillPressY);

        Assert.True(router.IsCapturedBy(sheet));
        Assert.True(sheet.HasMouseCapture);
    }

    [Fact]
    public void SheetPress_OutsideTheGrabberBand_TakesNoCapture()
    {
        var (sheet, _, _) = ArrangeSheet();
        sheet.OnMouseDown(MouseButton.Left, PillPressX, 300); // sheet body
        Assert.False(sheet.HasMouseCapture);
    }

    [Fact]
    public void GrabberDrag_ReleasesCapture_OnMouseUp()
    {
        var sheet = BeginGrabberDrag();
        sheet.OnMouseUp(MouseButton.Left, PillPressX, PillPressY + 60);
        Assert.False(sheet.HasMouseCapture);
    }

    [Fact]
    public void GrabberDrag_ReleasesCapture_WhenTheReleaseDismisses()
    {
        var (sheet, _, _) = ArrangeSheet();
        sheet.OnMouseDown(MouseButton.Left, PillPressX, PillPressY);
        sheet.OnMouseMove(PillPressX, PillPressY + 250); // past the dismiss threshold
        sheet.OnMouseUp(MouseButton.Left, PillPressX, PillPressY + 250);

        Assert.False(sheet.IsOpen);
        Assert.False(sheet.HasMouseCapture);
    }

    [Fact]
    public void GrabberDrag_ReleasesCapture_OnEscape()
    {
        var sheet = BeginGrabberDrag();
        sheet.OnKeyDown(0x1B); // VK_ESCAPE
        Assert.False(sheet.IsOpen);
        Assert.False(sheet.HasMouseCapture);
    }

    [Fact]
    public void GrabberDrag_ReleasesCapture_OnScrimClick()
    {
        var sheet = BeginGrabberDrag();
        sheet.OnMouseDown(MouseButton.Left, PillPressX, 20); // above the displaced sheet -> scrim
        Assert.False(sheet.IsOpen);
        Assert.False(sheet.HasMouseCapture);
    }

    [Fact]
    public void GrabberDrag_ReleasesCapture_OnCloseButtonClick()
    {
        var sheet = BeginGrabberDrag();
        sheet.CloseButtonForTest.OnClick();
        Assert.False(sheet.IsOpen);
        Assert.False(sheet.HasMouseCapture);
    }

    [Fact]
    public void GrabberDrag_ReleasesCapture_OnProgrammaticClose()
    {
        var sheet = BeginGrabberDrag();
        sheet.IsOpen = false;
        Assert.False(sheet.HasMouseCapture);
    }

    [Fact]
    public void GrabberDrag_ReleasesCapture_OnDispose()
    {
        var (sheet, window, router) = ArrangeSheet();
        sheet.OnMouseDown(MouseButton.Left, PillPressX, PillPressY);
        sheet.OnMouseMove(PillPressX, PillPressY + 60);
        Assert.True(router.IsCapturedBy(sheet));

        window.Remove(sheet); // tears the sheet down mid-drag

        Assert.True(sheet.IsDisposed);
        Assert.False(router.IsCapturedBy(sheet));
    }

    [Fact]
    public void GrabberDrag_ResolvesItself_WhenCaptureIsStolenMidDrag()
    {
        var (sheet, window, router) = ArrangeSheet();
        sheet.OnMouseDown(MouseButton.Left, PillPressX, PillPressY);
        Assert.True(sheet.HasMouseCapture);

        // Something opening mid-gesture takes the mouse, so our mouse-up will never arrive.
        var thief = new Panel();
        window.Add(thief);
        router.Capture(thief);

        sheet.OnMouseMove(PillPressX, PillPressY + 300); // the drag notices the loss

        Assert.True(router.IsCapturedBy(thief)); // the new owner keeps it — never clobbered
        Assert.False(sheet.HasMouseCapture);

        // The gesture is already resolved as an incomplete drag, so a late release must not dismiss
        // a sheet the user never committed — and the tick is no longer suspended.
        sheet.OnMouseUp(MouseButton.Left, PillPressX, PillPressY + 300);
        Assert.True(sheet.IsOpen);
    }
}
