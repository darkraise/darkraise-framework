using Darkraise.Win32UI.Automation;
using Darkraise.Win32UI.Automation.Capture;
using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Tests.Automation.Support;

namespace Darkraise.Win32UI.Tests.Automation.CaptureDesktop;

[Collection("RealMouse")]
public sealed class CaptureOverlayDesktopTests : IAsyncDisposable
{
    const int GWL_EXSTYLE = -20;
    static readonly TimeSpan Five = TimeSpan.FromSeconds(5);

    readonly TaskCompletionSource<nint> _shown = new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly CancellationTokenSource _cancellation = CancellationTokenSource.CreateLinkedTokenSource(
        TestContext.Current.CancellationToken
    );
    readonly List<Task> _picks = [];

    public CaptureOverlayDesktopTests() => CaptureOverlay.ShownForTest = (window, _) => _shown.TrySetResult(window);

    // Whatever a test did, the overlay closes: cancel, then release any button a test left held.
    public async ValueTask DisposeAsync()
    {
        await _cancellation.CancelAsync();
        if (_shown.Task.IsCompletedSuccessfully)
        {
            var window = await _shown.Task;
            _ = NativeMethods.PostMessage(window, NativeConstants.WM_LBUTTONUP, 0, 0);
            _ = NativeMethods.PostMessage(window, NativeConstants.WM_RBUTTONUP, 0, 0);
        }
        await Task.WhenAny(Task.WhenAll(_picks), Task.Delay(Five, CancellationToken.None));
        CaptureOverlay.ShownForTest = null;
        _cancellation.Dispose();
    }

    static CancellationToken Token => TestContext.Current.CancellationToken;

    static nint Coordinates(int x, int y) => (y << 16) | (x & 0xFFFF);

    static void Post(nint window, uint message, int x, int y) =>
        _ = NativeMethods.PostMessage(window, message, 0, Coordinates(x, y));

    // 0x00BBGGRR to 0xRRGGBB.
    static uint Rgb(uint colorRef) => ((colorRef & 0xFF) << 16) | (colorRef & 0xFF00) | ((colorRef >> 16) & 0xFF);

    Task<T?> Run<T>(Func<CaptureContext, CaptureGesture<T>> createGesture)
        where T : class
    {
        var pick = CaptureOverlay.RunAsync(createGesture, _cancellation.Token);
        _picks.Add(pick);
        return pick;
    }

    sealed class ThrowingGesture(CaptureContext context) : CaptureGesture<PickedPoint>(context)
    {
        public override CaptureScene Scene => CaptureScene.Empty;

        public override void Move(AutoPoint point) => throw new InvalidOperationException("gesture failed");
    }

    sealed class DisposeThrowingGesture(CaptureContext context) : CaptureGesture<PickedPoint>(context)
    {
        public override CaptureScene Scene => CaptureScene.Empty;

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            throw new InvalidOperationException("dispose failed");
        }
    }

    sealed class PressThrowingGesture(CaptureContext context) : CaptureGesture<PickedPoint>(context)
    {
        public override CaptureScene Scene => CaptureScene.Empty;

        public override void LeftDown(AutoPoint point) => throw new InvalidOperationException("press failed");
    }

    sealed class ReleaseThrowingGesture(CaptureContext context) : CaptureGesture<PickedPoint>(context)
    {
        public override CaptureScene Scene => CaptureScene.Empty;

        public override void LeftUp(AutoPoint point) => throw new InvalidOperationException("release failed");
    }

    sealed class SceneGesture(CaptureContext context, CaptureScene scene) : CaptureGesture<PickedPoint>(context)
    {
        public ImageData Snapshot => Context.Snapshot;

        public AutoRect Screen => Context.Screen;

        public override CaptureScene Scene => scene;
    }

    [RealInputFact]
    public async Task TheOverlay_CoversTheVirtualScreen_AsATopmostToolWindow_AndACancelledTokenClosesIt()
    {
        var pick = Run<PickedPoint>(context => new PointGesture(context));
        var window = await _shown.Task.WaitAsync(Five, Token);
        var (rect, screen, exStyle) = PerMonitorV2.Run(() =>
        {
            _ = NativeMethods.GetWindowRect(window, out var bounds);
            return (
                new AutoRect(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom),
                ScreenCapture.VirtualScreenRect,
                (uint)NativeMethods.GetWindowLongPtrW(window, GWL_EXSTYLE)
            );
        });
        Assert.Equal(screen, rect);
        const uint styles = NativeConstants.WS_EX_TOPMOST | NativeConstants.WS_EX_TOOLWINDOW | NativeConstants.WS_EX_LAYERED;
        Assert.Equal(NativeConstants.WS_EX_TOPMOST | NativeConstants.WS_EX_TOOLWINDOW, exStyle & styles);
        await _cancellation.CancelAsync();
        Assert.Null(await pick.WaitAsync(Five, Token));
        Assert.False(NativeMethods.IsWindow(window));
    }

    [RealInputFact]
    public async Task TheOverlay_PaintsItsSnapshot_TheHighlightInsideItsBounds_AndTheSelectionOutside()
    {
        var primary = PerMonitorV2.Run(() => ScreenInfo.Primary.Rect);
        var highlight = AutoRect.FromXYWH(primary.Left + 100, primary.Top + 100, 60, 40);
        var selection = AutoRect.FromXYWH(primary.Left + 300, primary.Top + 100, 60, 40);
        var untouched = AutoRect.FromXYWH(primary.Left + 500, primary.Top + 100, 40, 40);
        SceneGesture? gesture = null;
        _ = Run<PickedPoint>(context => gesture = new SceneGesture(context, new CaptureScene(highlight, selection, [], false)));
        await _shown.Task.WaitAsync(Five, Token);
        await Task.Delay(500, Token);
        var (painted, highlightEdge, selectionEdge) = PerMonitorV2.Run(() =>
            (
                ScreenCapture.CaptureScreen(untouched),
                ScreenCapture.CaptureScreen(AutoRect.FromXYWH(highlight.Left, highlight.Top + 20, 1, 1))[0, 0],
                ScreenCapture.CaptureScreen(AutoRect.FromXYWH(selection.Left - 1, selection.Top + 20, 1, 1))[0, 0]
            )
        );
        Assert.NotNull(gesture);
        var origin = untouched.Offset(-gesture.Screen.Left, -gesture.Screen.Top);
        var frozen = gesture.Snapshot.SubImage(origin.Left, origin.Top, origin.Width, origin.Height);
        Assert.Equal(frozen.Pixels.Select(pixel => pixel & 0xFFFFFF), painted.Pixels.Select(pixel => pixel & 0xFFFFFF));
        var color = Rgb(CapturePalette.Current.Highlight);
        Assert.Equal(color, highlightEdge & 0xFFFFFF);
        Assert.Equal(color, selectionEdge & 0xFFFFFF);
    }

    // Keep the mouse still while this runs: a real move re-centres the magnifier.
    [RealInputFact]
    public async Task TheMagnifier_ShowsTheSnapshotAroundTheCursor()
    {
        var (screen, cursor, magnifier) = PerMonitorV2.Run(() =>
        {
            var virtualScreen = ScreenCapture.VirtualScreenRect;
            var monitor = ScreenInfo.Primary;
            var at = new AutoPoint(monitor.Rect.Left + 200, monitor.Rect.Top + 200);
            var dpi = NativeMethods.GetDpiForMonitor(monitor.Handle, 0, out var dpiX, out _) == 0 ? dpiX : 96u;
            var padding = (int)(6 * dpi / 96);
            var side = CaptureGeometry.MagnifierSide * CaptureGeometry.MagnifierZoom;
            var card = CaptureGeometry.CardRect(at, side + 2 * padding, side + 2 * padding, (int)(16 * dpi / 96), monitor.Rect);
            return (virtualScreen, at, AutoRect.FromXYWH(card.Left + padding, card.Top + padding, side, side));
        });
        CaptureOverlay.ShownForTest = (window, _) =>
        {
            Post(window, NativeConstants.WM_MOUSEMOVE, cursor.X - screen.Left, cursor.Y - screen.Top);
            _shown.TrySetResult(window);
        };
        var mouse = AutomationSettings.Mouse;
        var original = PerMonitorV2.Run(() => Mouse.Position);
        AutomationSettings.Mouse = new MouseOptions { MoveSpeed = 0 };
        try
        {
            // The overlay centres the magnifier on the real cursor, which must therefore sit at the point under test.
            PerMonitorV2.Run(() => Mouse.Move(cursor, Token));
            SceneGesture? gesture = null;
            _ = Run<PickedPoint>(context => gesture = new SceneGesture(context, new CaptureScene(null, null, [], true)));
            await _shown.Task.WaitAsync(Five, Token);
            await Task.Delay(500, Token);
            // (2, 2) magnifies the source's first pixel; (74, 74) lies inside the cursor's 8x8 cell at (72, 72).
            var (corner, centre) = PerMonitorV2.Run(() =>
                (
                    ScreenCapture.CaptureScreen(AutoRect.FromXYWH(magnifier.Left + 2, magnifier.Top + 2, 1, 1))[0, 0],
                    ScreenCapture.CaptureScreen(AutoRect.FromXYWH(magnifier.Left + 74, magnifier.Top + 74, 1, 1))[0, 0]
                )
            );
            Assert.NotNull(gesture);
            var source = CaptureGeometry.MagnifierSource(cursor, screen);
            var snapshot = gesture.Snapshot;
            Assert.Equal(snapshot[source.Left - screen.Left, source.Top - screen.Top] & 0xFFFFFF, corner & 0xFFFFFF);
            Assert.Equal(snapshot[cursor.X - screen.Left, cursor.Y - screen.Top] & 0xFFFFFF, centre & 0xFFFFFF);
        }
        finally
        {
            PerMonitorV2.Run(() => Mouse.Move(original, CancellationToken.None));
            AutomationSettings.Mouse = mouse;
        }
    }

    [RealInputFact]
    public async Task APressAndReleasePostedToTheOverlay_PickThePointUnderThem()
    {
        CaptureOverlay.ShownForTest = (window, _) =>
        {
            Post(window, NativeConstants.WM_MOUSEMOVE, 30, 40);
            Post(window, NativeConstants.WM_LBUTTONDOWN, 30, 40);
            Post(window, NativeConstants.WM_LBUTTONUP, 30, 40);
            _shown.TrySetResult(window);
        };
        var picked = await Run<PickedPoint>(context => new PointGesture(context)).WaitAsync(Five, Token);
        var screen = PerMonitorV2.Run(() => ScreenCapture.VirtualScreenRect);
        Assert.NotNull(picked);
        Assert.Equal(new AutoPoint(screen.Left + 30, screen.Top + 40), picked.Point);
        Assert.Equal(0xFFu, picked.Argb >> 24);
        Assert.False(NativeMethods.IsWindow(await _shown.Task));
    }

    [RealInputFact]
    public async Task ACancelWhileAButtonIsHeld_ClosesOnlyAfterItsRelease()
    {
        CaptureOverlay.ShownForTest = (window, _) =>
        {
            Post(window, NativeConstants.WM_LBUTTONDOWN, 30, 40);
            _shown.TrySetResult(window);
        };
        var pick = Run<PickedRegion>(context => new RegionGesture(context, null));
        var window = await _shown.Task.WaitAsync(Five, Token);
        await _cancellation.CancelAsync();
        await Task.Delay(300, Token);
        Assert.False(pick.IsCompleted);
        Assert.True(NativeMethods.IsWindow(window));
        Post(window, NativeConstants.WM_LBUTTONUP, 30, 40);
        Assert.Null(await pick.WaitAsync(Five, Token));
        Assert.False(NativeMethods.IsWindow(window));
    }

    [RealInputFact]
    public async Task APickWhileTheOtherButtonIsHeld_ClosesOnlyAfterItsRelease_AndKeepsThePick()
    {
        CaptureOverlay.ShownForTest = (window, _) =>
        {
            Post(window, NativeConstants.WM_RBUTTONDOWN, 30, 40);
            Post(window, NativeConstants.WM_LBUTTONDOWN, 30, 40);
            Post(window, NativeConstants.WM_LBUTTONUP, 30, 40);
            _shown.TrySetResult(window);
        };
        var pick = Run<PickedPoint>(context => new PointGesture(context));
        var window = await _shown.Task.WaitAsync(Five, Token);
        await Task.Delay(300, Token);
        Assert.False(pick.IsCompleted);
        Assert.True(NativeMethods.IsWindow(window));
        Post(window, NativeConstants.WM_RBUTTONUP, 30, 40);
        Assert.NotNull(await pick.WaitAsync(Five, Token));
        Assert.False(NativeMethods.IsWindow(window));
    }

    [RealInputFact]
    public async Task AnExceptionInTheGesture_FaultsTheTask_AndClosesTheOverlay()
    {
        CaptureOverlay.ShownForTest = (window, _) =>
        {
            Post(window, NativeConstants.WM_MOUSEMOVE, 5, 5);
            _shown.TrySetResult(window);
        };
        var pick = Run<PickedPoint>(context => new ThrowingGesture(context));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => pick.WaitAsync(Five, Token));
        Assert.Equal("gesture failed", error.Message);
        Assert.False(NativeMethods.IsWindow(await _shown.Task));
    }

    [RealInputFact]
    public async Task AnExceptionWhileAButtonIsHeld_ClosesOnlyAfterItsRelease()
    {
        CaptureOverlay.ShownForTest = (window, _) =>
        {
            Post(window, NativeConstants.WM_LBUTTONDOWN, 30, 40);
            _shown.TrySetResult(window);
        };
        var pick = Run<PickedPoint>(context => new PressThrowingGesture(context));
        var window = await _shown.Task.WaitAsync(Five, Token);
        await Task.Delay(300, Token);
        Assert.False(pick.IsCompleted);
        Assert.True(NativeMethods.IsWindow(window));
        Post(window, NativeConstants.WM_LBUTTONUP, 30, 40);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => pick.WaitAsync(Five, Token));
        Assert.Equal("press failed", error.Message);
        Assert.False(NativeMethods.IsWindow(window));
    }

    [RealInputFact]
    public async Task AnExceptionInTheRelease_StillClosesTheOverlay()
    {
        CaptureOverlay.ShownForTest = (window, _) =>
        {
            Post(window, NativeConstants.WM_LBUTTONDOWN, 30, 40);
            Post(window, NativeConstants.WM_LBUTTONUP, 30, 40);
            _shown.TrySetResult(window);
        };
        var pick = Run<PickedPoint>(context => new ReleaseThrowingGesture(context));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => pick.WaitAsync(Five, Token));
        Assert.Equal("release failed", error.Message);
        Assert.False(NativeMethods.IsWindow(await _shown.Task));
    }

    [RealInputFact]
    public async Task TheOverlay_PaintsWithThePaletteItWasGiven()
    {
        var primary = PerMonitorV2.Run(() => ScreenInfo.Primary.Rect);
        var highlight = AutoRect.FromXYWH(primary.Left + 100, primary.Top + 100, 60, 40);
        var palette = CapturePalette.Fallback with { Highlight = 0x000000FF };
        var pick = CaptureOverlay.RunAsync<PickedPoint>(
            context => new SceneGesture(context, new CaptureScene(highlight, null, [], false)),
            palette,
            _cancellation.Token
        );
        _picks.Add(pick);
        await _shown.Task.WaitAsync(Five, Token);
        await Task.Delay(500, Token);
        var edge = PerMonitorV2.Run(() =>
            ScreenCapture.CaptureScreen(AutoRect.FromXYWH(highlight.Left, highlight.Top + 20, 1, 1))[0, 0]
        );
        Assert.Equal(0xFF0000u, edge & 0xFFFFFF);
    }

    [RealInputFact]
    public async Task AnExceptionDisposingTheGesture_FaultsTheTask()
    {
        var pick = Run<PickedPoint>(context => new DisposeThrowingGesture(context));
        var window = await _shown.Task.WaitAsync(Five, Token);
        await _cancellation.CancelAsync();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => pick.WaitAsync(Five, Token));
        Assert.Equal("dispose failed", error.Message);
        Assert.False(NativeMethods.IsWindow(window));
    }
}
