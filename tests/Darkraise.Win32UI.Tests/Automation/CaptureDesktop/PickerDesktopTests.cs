using Darkraise.Win32UI.Automation;
using Darkraise.Win32UI.Automation.Capture;
using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Automation.Windows;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Tests.Automation.Elements;
using Darkraise.Win32UI.Tests.Automation.Support;

namespace Darkraise.Win32UI.Tests.Automation.CaptureDesktop;

[Collection("RealMouse")]
public sealed class PickerDesktopTests : IAsyncDisposable
{
    const string SecondSavePath = @"window ""Save""#2/push button ""Save""";
    const int SecondSaveButtonId = 103;
    const string NoKeyboard = "The overlay did not get the keyboard, so no key reaches it.";
    static readonly TimeSpan Ten = TimeSpan.FromSeconds(10);

    readonly MsaaTestWindow _window = new();
    readonly TaskCompletionSource<(nint Window, bool Keyboard)> _shown = new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly CancellationTokenSource _cancellation = CancellationTokenSource.CreateLinkedTokenSource(
        TestContext.Current.CancellationToken
    );
    readonly List<Task> _picks = [];
    readonly MouseOptions _mouse = AutomationSettings.Mouse;
    readonly AutoPoint _cursor = Mouse.Position;

    // Not disposed: a blocked lookup may still be returning from its wait when the test ends.
    readonly ManualResetEventSlim _hang = new();

    public PickerDesktopTests()
    {
        AutomationSettings.Mouse = new MouseOptions { MoveSpeed = 0 };
        CaptureOverlay.ExcludedProcessForTest = 0;
        CaptureOverlay.ShownForTest = (window, keyboard) =>
        {
            Mark($"overlay 0x{window:X} shown");
            _shown.TrySetResult((window, keyboard));
        };
        WaitUntilOnScreen();
        Mark($"test window 0x{_window.Handle:X} on screen");
    }

    readonly System.Collections.Concurrent.ConcurrentQueue<string> _timeline = new();

    void Mark(string step) => _timeline.Enqueue($"{step} tick={Environment.TickCount64}");

    void AssertNoButtonMessage() =>
        Assert.True(
            _window.ButtonMessages == 0,
            $"{_window.ButtonMessages} button messages reached the test window: {_window.ButtonLog}. "
                + $"Timeline: {string.Join("; ", _timeline)}; asserted tick={Environment.TickCount64}"
        );

    // A new window reaches the screen a frame or more after it is created; a pixel read before then is the window
    // behind it, while the overlay's later snapshot holds the test window.
    void WaitUntilOnScreen()
    {
        var point = Background();
        var deadline = Environment.TickCount64 + (long)Ten.TotalMilliseconds;
        while (
            (PerMonitorV2.Run(() => ScreenCapture.CaptureScreen(AutoRect.FromXYWH(point.X, point.Y, 1, 1))[0, 0]) & 0xFFFFFF)
            != MsaaTestWindow.BackgroundRgb
        )
        {
            if (Environment.TickCount64 > deadline)
                throw new InvalidOperationException("The MSAA test window did not reach the screen.");
            Thread.Sleep(10);
        }
    }

    // Whatever a test did, the overlay closes: cancel, release any button the overlay may still see held, and wait.
    public async ValueTask DisposeAsync()
    {
        _hang.Set();
        await _cancellation.CancelAsync();
        if (_shown.Task.IsCompletedSuccessfully)
        {
            var (window, _) = await _shown.Task;
            _ = NativeMethods.PostMessage(window, NativeConstants.WM_LBUTTONUP, 0, 0);
            _ = NativeMethods.PostMessage(window, NativeConstants.WM_RBUTTONUP, 0, 0);
        }
        await Task.WhenAny(Task.WhenAll(_picks), Task.Delay(Ten, CancellationToken.None));
        CaptureOverlay.ShownForTest = null;
        CaptureOverlay.ExcludedProcessForTest = null;
        Mouse.Move(_cursor, CancellationToken.None);
        AutomationSettings.Mouse = _mouse;
        _window.Dispose();
        _cancellation.Dispose();
    }

    static CancellationToken Token => TestContext.Current.CancellationToken;

    CancellationToken Picking => _cancellation.Token;

    Task<T?> Track<T>(Task<T?> pick)
        where T : class
    {
        _picks.Add(pick);
        return pick;
    }

    static AutoRect Rect(nint window) =>
        PerMonitorV2.Run(() =>
        {
            _ = NativeMethods.GetWindowRect(window, out var rect);
            return new AutoRect(rect.Left, rect.Top, rect.Right, rect.Bottom);
        });

    // On the test window's own client area, below the buttons.
    AutoPoint Background(int x = 200, int fromBottom = 15)
    {
        var rect = Rect(_window.Handle);
        return new AutoPoint(rect.Left + x, rect.Bottom - fromBottom);
    }

    async Task<bool> Shown() => (await _shown.Task.WaitAsync(Ten, Token)).Keyboard;

    void Click(AutoPoint point, CancellationToken token)
    {
        Mark($"click at ({point.X},{point.Y}) sending");
        PerMonitorV2.Run(() =>
        {
            Mouse.Move(point, token);
            Mouse.LeftDown();
            Mouse.LeftUp();
        });
        Mark("click sent");
    }

    static void Drag(AutoPoint from, AutoPoint to, CancellationToken token)
    {
        Mouse.Move(from, token);
        Mouse.LeftDown();
        try
        {
            Mouse.Move(to, token);
        }
        finally
        {
            Mouse.LeftUp();
        }
    }

    [RealInputFact]
    public async Task TheWindowPicker_PicksTheWindowUnderTheRelease_AndNoButtonMessageReachesIt()
    {
        var pick = Track(WindowPicker.PickAsync(Picking));
        await Shown();
        Click(Background(), Token);
        var picked = await pick.WaitAsync(Ten, Token);
        Mark("pick returned");
        Assert.NotNull(picked);
        Assert.Equal(_window.Handle, picked.Window.Handle);
        Assert.Equal(MsaaTestWindow.Title, picked.Name);
        Assert.Equal(PerMonitorV2.Run(() => CaptureNative.ExtendedFrameBounds(_window.Handle)), picked.Rect);
        await Task.Delay(300, Token);
        AssertNoButtonMessage();
    }

    [RealInputFact]
    public async Task TheElementPicker_PicksTheSecondSaveButtonWithItsPath_AndNoButtonMessageReachesIt()
    {
        var pick = Track(ElementPicker.PickAsync(Picking));
        await Shown();
        Click(Rect(_window.SecondSaveButton).Center, Token);
        var picked = await pick.WaitAsync(Ten, Token);
        Assert.NotNull(picked);
        Assert.Equal(
            (_window.Handle, "push button", MsaaTestWindow.SaveText, SecondSavePath),
            (picked.Window.Handle, picked.Role, picked.Name, picked.Path)
        );
        Assert.Equal(Rect(_window.SecondSaveButton), picked.Rect);
        Assert.False(_window.WaitForClick(SecondSaveButtonId, TimeSpan.FromMilliseconds(300)));
        AssertNoButtonMessage();
    }

    [RealInputFact]
    public async Task ThePointPicker_ReadsThePixelFromTheSnapshot_AndNamesTheWindowBelow()
    {
        var point = Background();
        var expected = PerMonitorV2.Run(() => ScreenCapture.CaptureScreen(AutoRect.FromXYWH(point.X, point.Y, 1, 1))[0, 0]);
        var pick = Track(PointPicker.PickAsync(Picking));
        await Shown();
        Click(point, Token);
        var picked = await pick.WaitAsync(Ten, Token);
        Assert.NotNull(picked);
        Assert.Equal(point, picked.Point);
        Assert.Equal(expected & 0xFFFFFF, picked.Argb & 0xFFFFFF);
        Assert.Equal(0xFFu, picked.Argb >> 24);
        Assert.Equal(new WindowHandle(_window.Handle), picked.Window);
        await Task.Delay(300, Token);
        AssertNoButtonMessage();
    }

    [RealInputFact]
    public async Task TheRegionPicker_SelectsBothCornerPixelsOfADrag_AndEnterConfirms()
    {
        var from = Background(20, 30);
        var to = Background(60, 10);
        var selection = new AutoRect(from.X, from.Y, to.X + 1, to.Y + 1);
        var expected = PerMonitorV2.Run(() => ScreenCapture.CaptureScreen(selection));
        var pick = Track(RegionPicker.PickAsync(null, Picking));
        if (!await Shown())
            Assert.Skip(NoKeyboard);
        var token = Token;
        PerMonitorV2.Run(() => Drag(from, to, token));
        Keyboard.Press(KeyCode.Enter, Token);
        var picked = await pick.WaitAsync(Ten, Token);
        Assert.NotNull(picked);
        Assert.Equal(selection, picked.Rect);
        Assert.Equal(expected.Pixels.Select(pixel => pixel & 0xFFFFFF), picked.Image.Pixels.Select(pixel => pixel & 0xFFFFFF));
        await Task.Delay(300, Token);
        AssertNoButtonMessage();
    }

    [RealInputFact]
    public async Task TheRegionPicker_ADoubleClickInsideTheSelection_Confirms()
    {
        var from = Background(20, 30);
        var to = Background(60, 10);
        var pick = Track(RegionPicker.PickAsync(null, Picking));
        await Shown();
        var token = Token;
        PerMonitorV2.Run(() =>
        {
            Drag(from, to, token);
            // Past the double-click time, so the drag's press and the next one are not one double-click.
            Thread.Sleep(700);
            Mouse.DoubleClick(from.X + 5, from.Y + 5, token);
        });
        var picked = await pick.WaitAsync(Ten, Token);
        Assert.Equal(new AutoRect(from.X, from.Y, to.X + 1, to.Y + 1), picked?.Rect);
        await Task.Delay(300, Token);
        AssertNoButtonMessage();
    }

    [RealInputFact]
    public async Task Esc_CancelsWithNull()
    {
        var pick = Track(PointPicker.PickAsync(Picking));
        if (!await Shown())
            Assert.Skip(NoKeyboard);
        Keyboard.Press(KeyCode.Escape, Token);
        Assert.Null(await pick.WaitAsync(Ten, Token));
    }

    [RealInputFact]
    public async Task ARightClick_CancelsWithNull_AndNoButtonMessageReachesTheWindowBelow()
    {
        var pick = Track(WindowPicker.PickAsync(Picking));
        await Shown();
        var point = Background();
        var token = Token;
        PerMonitorV2.Run(() =>
        {
            Mouse.Move(point, token);
            Mouse.RightDown();
            Mouse.RightUp();
        });
        Assert.Null(await pick.WaitAsync(Ten, Token));
        await Task.Delay(300, Token);
        AssertNoButtonMessage();
    }

    [RealInputFact]
    public async Task CancellingTheTokenWhileTheOverlayIsShown_ReturnsNull()
    {
        var pick = Track(ElementPicker.PickAsync(Picking));
        await Shown();
        await _cancellation.CancelAsync();
        Assert.Null(await pick.WaitAsync(Ten, Token));
    }

    [RealInputFact]
    public async Task AnElementLookupBlockedPastTwoSeconds_FaultsWithATimeoutNamingTheWindow()
    {
        var pick = Track(
            ElementPicker.PickAsync(
                (_, _, _) =>
                {
                    _hang.Wait(CancellationToken.None);
                    return null;
                },
                Picking
            )
        );
        await Shown();
        Click(Background(), Token);
        var timeout = await Assert.ThrowsAsync<TimeoutException>(() => pick.WaitAsync(Ten, Token));
        Assert.StartsWith($"'{MsaaTestWindow.Title}' (", timeout.Message);
        Assert.EndsWith(") did not respond within 2 s.", timeout.Message);
        AssertNoButtonMessage();
    }
}
