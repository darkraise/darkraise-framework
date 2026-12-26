using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Types;
using Microsoft.Extensions.Time.Testing;

namespace Darkraise.Win32UI.Tests.Automation;

/// <summary>When a window's capture opens, is used again and closes. The windows and their captures are stand-ins.</summary>
public sealed class WindowCaptureTests : IDisposable
{
    static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    const uint Framed = 0x00CF_0000;
    const uint Popup = 0x8000_0000;

    // What the invisible borders of a maximized window can be; a window's are 9 and 0 otherwise.
    static readonly (int Left, int Top, uint Style) Maximized = (11, 11, Framed);

    // What Direct3D calls give after the driver took the device away.
    static readonly Exception DeviceRemoved = Marshal.GetExceptionForHR(unchecked((int)0x887A_0005))!;

    readonly FakeTimeProvider _clock = new();
    readonly FakeWindows _windows = new();
    readonly WindowCaptures _captures;

    public WindowCaptureTests() => _captures = new WindowCaptures(_windows, _clock, answerLimit: Patience);

    // A capture's thread ends when its window does.
    public void Dispose() => _windows.CloseAll();

    [Fact]
    public void LaterLooks_UseTheOpenCapture()
    {
        var window = _windows.Add();

        for (var look = 1; look <= 50; look++)
        {
            window.Color = (uint)look;
            AssertShows(window, _captures.Take(window.Handle, part: null));
        }

        Assert.Equal((1, 1), (window.Items.Count, window.Opened.Count));
    }

    [Fact]
    public void APart_IsWhatTheCaptureCopies()
    {
        var window = _windows.Add();

        var picture = _captures.Take(window.Handle, new AutoRect(10, 20, 40, 60));

        Assert.Equal((30, 40), (picture.Width, picture.Height));
        // The client area lies 1 pixel right of the frame's corner and 30 below it.
        Assert.Equal(new AutoRect(11, 50, 41, 90), window.Opened.Single().LastCrop.Source);
    }

    [Fact]
    public void AChildWindow_IsAPartOfItsTopLevelWindowsCapture()
    {
        var window = _windows.Add();
        var child = _windows.AddChild(window, new AutoRect(50, 60, 90, 80));

        var picture = _captures.Take(child, part: null);
        _captures.Take(window.Handle, part: null);

        Assert.Equal((40, 20), (picture.Width, picture.Height));
        Assert.Single(window.Opened);
    }

    [Fact]
    public void AChildWindow_KeepsItsSize_WhileItsTopLevelWindowIsResized()
    {
        var window = _windows.Add();
        var child = _windows.AddChild(window, new AutoRect(50, 60, 90, 80));
        KeepResizing(window, step => (120 + (40 * (step % 4)), 100 + (20 * (step % 4))));

        for (var look = 1; look <= 50; look++)
        {
            var whole = _captures.Take(child, part: null);
            Assert.Equal(new ClientCrop(new AutoRect(51, 90, 91, 110), 0, 0, 40, 20), window.Opened.Single().LastCrop);
            Assert.Equal((40, 20), (whole.Width, whole.Height));

            _captures.Take(child, new AutoRect(10, 5, 40, 20));
            Assert.Equal(new ClientCrop(new AutoRect(61, 95, 91, 110), 0, 0, 30, 15), window.Opened.Single().LastCrop);
        }
    }

    [Fact]
    public void AHiddenChildWindow_GivesNoPicture_AndItsTopLevelWindowsCaptureGoesOn()
    {
        var window = _windows.Add();
        var child = _windows.AddChild(window, new AutoRect(50, 60, 90, 80));

        // The window shows something else at its place.
        _windows.Hide(child);
        Assert.Same(ImageData.Empty, _captures.Take(child, part: null));
        Assert.Empty(window.Items);

        AssertShows(window, _captures.Take(window.Handle, part: null));
        Assert.Same(ImageData.Empty, _captures.Take(child, new AutoRect(0, 0, 10, 10)));
        window.Opened.Single().AssertStaysOpen();
    }

    [Fact]
    public void AChildWindowHiddenDuringTheLook_GivesNoPicture()
    {
        var window = _windows.Add();
        var child = _windows.AddChild(window, new AutoRect(50, 60, 90, 80));
        window.OnTake = () => _windows.Hide(child);

        Assert.Same(ImageData.Empty, _captures.Take(child, part: null));
    }

    [Fact]
    public void AChildWindowWhoseWindowIsMinimizedDuringTheLook_GivesNoPicture()
    {
        var window = _windows.Add();
        var child = _windows.AddChild(window, new AutoRect(50, 60, 90, 80));
        // Windows calls the child visible as before.
        window.OnTake = () => window.IsShown = false;

        Assert.Same(ImageData.Empty, _captures.Take(child, part: null));
    }

    [Fact]
    public void BetweenLooks_TheFramesAreTaken()
    {
        var window = _windows.Add();
        _captures.Take(window.Handle, part: null);
        var taken = window.Opened.Single().Taken;

        Eventually(() => window.Opened.Single().Taken >= taken + 5);
    }

    [Fact]
    public void Unused_TheCaptureCloses_AndTheNextLookOpensAnotherOfTheSameItem()
    {
        var window = _windows.Add();
        _captures.Take(window.Handle, part: null);
        var first = window.Opened.Single();

        _clock.Advance(WindowCapture.UnusedLimit - TimeSpan.FromSeconds(1));
        first.AssertStaysOpen();
        _captures.Take(window.Handle, part: null);
        _clock.Advance(WindowCapture.UnusedLimit - TimeSpan.FromSeconds(1));
        first.AssertStaysOpen();
        _clock.Advance(TimeSpan.FromSeconds(1));
        Eventually(() => first.IsClosed);

        AssertShows(window, _captures.Take(window.Handle, part: null));
        Assert.Equal((1, 2), (window.Items.Count, window.Opened.Count));
    }

    [Fact]
    public void AResizedWindow_KeepsItsCapture_AsLongAsItFits()
    {
        var window = _windows.Add();
        window.OnTake = Tick;
        _captures.Take(window.Handle, part: null);

        foreach (var (width, height) in new[] { (300, 200), (40, 30), (120 + WindowCapture.Room, 100 + WindowCapture.Room) })
        {
            window.Resize(width, height);
            AssertShows(window, _captures.Take(window.Handle, part: null));
        }

        Assert.Equal((1, 1), (window.Items.Count, window.Opened.Count));
    }

    [Fact]
    public void AWindowThatOutgrewItsCapture_IsCapturedAnew()
    {
        var window = _windows.Add();
        window.OnTake = Tick;
        _captures.Take(window.Handle, part: null);

        window.Resize(120, 1000);
        AssertShows(window, _captures.Take(window.Handle, part: null));

        Assert.Equal((1, 2), (window.Items.Count, window.Opened.Count));
        Eventually(() => window.Opened.First().IsClosed);
    }

    [Fact]
    public void AMaximizedOrRestoredWindow_IsCapturedAnew()
    {
        var window = _windows.Add();
        var child = _windows.AddChild(window, new AutoRect(50, 60, 90, 80));
        var normal = window.Border;
        window.OnTake = Tick;
        _captures.Take(window.Handle, part: null);

        // It fits the open capture each time.
        window.Border = Maximized;
        window.Resize(300, 200);
        AssertShows(window, _captures.Take(window.Handle, part: null));
        window.Border = normal;
        window.Resize(120, 100);
        Assert.All(_captures.Take(child, part: null).Pixels, pixel => Assert.Equal(window.Color, pixel));
        AssertShows(window, _captures.Take(window.Handle, part: null));

        Assert.Equal((1, 3), (window.Items.Count, window.Opened.Count));
        Eventually(() => window.Opened.Take(2).All(frames => frames.IsClosed));
    }

    [Theory]
    [InlineData(11, 11, Framed)]
    [InlineData(9, 0, Popup)]
    public void AnotherBorderBetweenLooks_EndsTheUseOfTheCapture(int left, int top, uint style)
    {
        var window = _windows.Add();
        var normal = window.Border;
        _captures.Take(window.Handle, part: null);

        window.Border = (left, top, style);
        Eventually(() => window.Opened.Single().IsClosed);
        window.Border = normal;

        AssertShows(window, _captures.Take(window.Handle, part: null));
    }

    [Fact]
    public void AWindowMaximizedDuringTheLook_IsNotCutOutOfAFrameFromBefore()
    {
        var window = _windows.Add();
        // Its size stays the same, so that only its border tells.
        window.OnTake = () => window.Border = Maximized;

        AssertShows(window, _captures.Take(window.Handle, part: null));

        Assert.Equal(2, window.Opened.Count);
        Assert.Equal(default, window.Opened.First().LastCrop);
    }

    [Fact]
    public void AWindowMaximizedWhileItsCaptureOpens_IsCapturedAnew()
    {
        var window = _windows.Add();
        window.OnOpen = () => window.Border = Maximized;

        AssertShows(window, _captures.Take(window.Handle, part: null));

        Assert.Equal(2, window.Opened.Count);
    }

    [Fact]
    public void AWindowThatIsSmallWheneverItsCaptureOpens_IsCapturedInItsLargestSize()
    {
        var window = _windows.Add();
        window.OnOpen = () =>
        {
            var (large, wide) = (WindowCapture.Room * 2, window.Opened.Count % 2 == 0);
            window.Resize(wide ? large : 10, wide ? 10 : large);
            window.OnTake = () => window.Resize(10, 10);
            _clock.Advance(TimeSpan.FromMilliseconds(50));
        };

        var picture = _captures.Take(window.Handle, part: null);

        Assert.NotEqual(0, picture.Width);
        Assert.Equal(3, window.Opened.Count);
    }

    [Fact]
    public async Task AfterAResize_TheFrameOfThePresentSizeIsWaitedFor()
    {
        var window = _windows.Add();
        _captures.Take(window.Handle, part: null);

        window.HasNewFrames = false;
        window.Resize(300, 200);
        var look = Look(window.Handle);
        _clock.Advance(WindowCapture.ResizeLimit - TimeSpan.FromMilliseconds(1));
        window.Opened.Single().AssertStaysOpen();
        Assert.False(look.IsCompleted);
        window.HasNewFrames = true;
        window.OnTake = Tick;

        AssertShows(window, await look.WaitAsync(Patience, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task AfterAResize_TheWindowHasTimeToDrawItselfAnew()
    {
        var window = _windows.Add();
        AssertShows(window, _captures.Take(window.Handle, part: null));

        // Until it has, the desktop stretches its old content.
        window.Color = 0xFF99_9999;
        window.Resize(300, 200);
        var look = Look(window.Handle);
        window.Opened.Single().AssertStaysOpen();
        Assert.False(look.IsCompleted);
        window.Color = 0xFF44_5566;
        window.Opened.Single().AssertStaysOpen();
        _clock.Advance(WindowCapture.RedrawTime);

        AssertShows(window, await look.WaitAsync(Patience, TestContext.Current.CancellationToken));
        // Another look at that size waits for nothing.
        AssertShows(window, _captures.Take(window.Handle, part: null));
    }

    [Fact]
    public async Task AFrameAsLargeAsTheResizedWindowWithItsBorders_IsNotTakenForOneOfIt()
    {
        var window = _windows.Add();
        _captures.Take(window.Handle, part: null);

        // The invisible borders make a window 14 pixels wider than what shows, and 7 higher.
        window.HasNewFrames = false;
        window.Resize(window.Width - 14, window.Height - 7);
        var look = Look(window.Handle);
        window.Opened.Single().AssertStaysOpen();
        Assert.False(look.IsCompleted);
        window.HasNewFrames = true;
        window.OnTake = Tick;

        AssertShows(window, await look.WaitAsync(Patience, TestContext.Current.CancellationToken));
        Assert.Equal(new AutoRect(1, 30, 107, 123), window.Opened.Single().LastCrop.Source);
    }

    [Fact]
    public void AWindowWhoseFramesNeverHaveItsPresentSize_IsShownAsInTheFrame()
    {
        var window = _windows.Add();
        KeepResizing(window, step => (120 + (4 * (step % 20)), 100 + (2 * (step % 20))));

        for (var look = 1; look <= 50; look++)
        {
            window.Color = 0xFF00_0000 | (uint)look;
            var picture = _captures.Take(window.Handle, part: null);

            Assert.InRange(picture.Width, 120, 200);
            Assert.Equal((picture.Width - 120) / 2, picture.Height - 100);
            Assert.All(picture.Pixels, pixel => Assert.Equal(window.Color, pixel));
            // The client area starts where it always does, and has the size it had in the frame.
            Assert.Equal(AutoRect.FromXYWH(1, 30, picture.Width, picture.Height), window.Opened.Single().LastCrop.Source);
        }
    }

    [Fact]
    public void AWindowWhoseFramesAreAlwaysAsLargeAsItWithItsBorders_IsCutOutWhereItIs()
    {
        var window = _windows.Add();
        // Every frame but one in ten is 14 pixels wider and 7 higher than the window, as its invisible borders are.
        KeepResizing(window, step => (260 - (14 * (step % 10)), 170 - (7 * (step % 10))));

        for (var look = 1; look <= 50; look++)
        {
            var picture = _captures.Take(window.Handle, part: null);

            Assert.Equal(AutoRect.FromXYWH(1, 30, picture.Width, picture.Height), window.Opened.Single().LastCrop.Source);
        }
    }

    [Fact]
    public async Task AWindowThatOutgrowsEveryCapture_GivesNoPicture_AfterTheLimit()
    {
        var window = _windows.Add();
        window.OutgrowsEveryCapture = true;

        var look = Look(window.Handle);
        _clock.Advance(WindowCapture.PictureLimit - TimeSpan.FromMilliseconds(1));
        Eventually(() => look.IsCompleted || window.Opened.Count >= 10);
        Assert.False(look.IsCompleted);
        _clock.Advance(WindowCapture.PictureLimit);

        Assert.Same(ImageData.Empty, await look.WaitAsync(Patience, TestContext.Current.CancellationToken));
        Eventually(() => window.Opened.All(frames => frames.IsClosed));
    }

    [Fact]
    public void AMinimizedWindow_GivesNoPicture_AndShownAgainAFreshOne()
    {
        var window = _windows.Add();
        _captures.Take(window.Handle, part: null);

        window.IsShown = false;
        Assert.Same(ImageData.Empty, _captures.Take(window.Handle, part: null));
        // At once, so that nothing but the look itself can have dropped the frame from before.
        window.IsShown = true;
        AssertShows(window, _captures.Take(window.Handle, part: null));

        Assert.Equal((1, 2), (window.Items.Count, window.Opened.Count));
        Eventually(() => window.Opened.First().IsClosed);
    }

    [Fact]
    public void MinimizedBetweenLooks_TheCaptureCloses_SoNoFrameFromBeforeIsShown()
    {
        var window = _windows.Add();
        _captures.Take(window.Handle, part: null);

        window.IsShown = false;

        Eventually(() => window.Opened.Single().IsClosed);
    }

    [Fact]
    public void AMinimizedWindow_IsNeverCaptured()
    {
        var window = _windows.Add();
        window.IsShown = false;

        Assert.Same(ImageData.Empty, _captures.Take(window.Handle, part: null));

        Assert.Empty(window.Items);
    }

    [Fact]
    public void AWindowThatDoesNotExist_GivesNoPicture()
    {
        Assert.Same(ImageData.Empty, _captures.Take(0x1234, part: null));
        Assert.Equal(0, _captures.CountForTest);
    }

    [Fact]
    public void WhenTheWindowCloses_EverythingOfItIsReleased()
    {
        var window = _windows.Add();
        _captures.Take(window.Handle, part: null);

        _windows.Close(window);

        Eventually(() => window.Opened.Single().IsClosed && window.Items.Single().IsReleased && _captures.CountForTest == 0);
        Assert.Same(ImageData.Empty, _captures.Take(window.Handle, part: null));
    }

    [Fact]
    public void AfterItsCaptureClosed_AWindowThatClosesIsStillNoticed()
    {
        var window = _windows.Add();
        _captures.Take(window.Handle, part: null);
        _clock.Advance(WindowCapture.UnusedLimit);
        Eventually(() => window.Opened.Single().IsClosed);
        Assert.False(window.Items.Single().IsReleased);

        _windows.Close(window);

        Eventually(() => window.Items.Single().IsReleased && _captures.CountForTest == 0);
    }

    [Fact]
    public void AHandleWindowsGaveToAnotherWindow_GetsACaptureOfItsOwn()
    {
        var gone = _windows.Add();
        _captures.Take(gone.Handle, part: null);

        var heir = _windows.Replace(gone);
        AssertShows(heir, _captures.Take(heir.Handle, part: null));

        Assert.Single(gone.Opened);
        Assert.Equal((1, 1), (heir.Items.Count, heir.Opened.Count));
        Eventually(() => gone.Opened.Single().IsClosed && gone.Items.Single().IsReleased);
    }

    [Fact]
    public async Task WithoutAFrame_ThereIsNoPicture_AndTheCaptureWaitsOn()
    {
        var window = _windows.Add();
        window.HasNewFrames = false;

        var look = Look(window.Handle);
        Eventually(() => window.Opened.Count == 1 && window.Opened.Single().Taken > 0);
        _clock.Advance(WindowCapture.PictureLimit - TimeSpan.FromMilliseconds(1));
        Assert.NotSame(look, await Task.WhenAny(look, Task.Delay(100, TestContext.Current.CancellationToken)));
        _clock.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Same(ImageData.Empty, await look.WaitAsync(Patience, TestContext.Current.CancellationToken));

        // Closing a capture before its first frame came leaves memory behind in Windows.
        window.Opened.Single().AssertStaysOpen();
        window.HasNewFrames = true;
        AssertShows(window, _captures.Take(window.Handle, part: null));
        Assert.Single(window.Opened);
    }

    [Fact]
    public void AfterASlowOpening_TheFirstFrameIsStillWaitedFor()
    {
        var window = _windows.Add();
        window.HasNewFrames = false;
        // As on a computer whose processors are all busy.
        window.OnOpen = () => _clock.Advance(WindowCapture.PictureLimit);
        window.OnTake = () => window.HasNewFrames = true;

        AssertShows(window, _captures.Take(window.Handle, part: null));

        Assert.Single(window.Opened);
    }

    [Fact]
    public void AWindowWindowsRefuses_GivesNoPicture_AfterThreeAttempts()
    {
        var window = _windows.Add();
        var attempts = 0;
        window.OnCreateItem = () =>
        {
            Interlocked.Increment(ref attempts);
            throw new CaptureFailedException(unchecked((int)0x8007_0057));
        };

        Assert.Same(ImageData.Empty, _captures.Take(window.Handle, part: null));

        Assert.Equal(3, attempts);
    }

    [Fact]
    public void ACaptureThatFails_IsReplaced()
    {
        var window = _windows.Add();
        _captures.Take(window.Handle, part: null);

        window.Opened.Single().Failure = DeviceRemoved;
        AssertShows(window, _captures.Take(window.Handle, part: null));

        Assert.Equal((1, 2), (window.Items.Count, window.Opened.Count));
        Eventually(() => window.Opened.First().IsClosed);
    }

    [Fact]
    public void ACaptureThatFailsBetweenLooks_IsReplacedByTheNextLook()
    {
        var window = _windows.Add();
        _captures.Take(window.Handle, part: null);

        window.Opened.Single().Failure = DeviceRemoved;
        Eventually(() => window.Opened.Single().IsClosed);

        AssertShows(window, _captures.Take(window.Handle, part: null));
    }

    [Fact]
    public void ACallThatDoesNotReturn_CostsOneLookItsTime_AndNoLookAThread()
    {
        var captures = new WindowCaptures(_windows, _clock, answerLimit: TimeSpan.FromSeconds(1));
        var window = _windows.Add();
        using var release = new ManualResetEventSlim();
        window.OnOpen = () => release.Wait(Patience);
        Assert.Same(ImageData.Empty, captures.Take(window.Handle, part: null));

        // While the call has not returned, a look has no picture at once and starts nothing.
        var started = Stopwatch.GetTimestamp();
        for (var look = 0; look < 100; look++)
            Assert.Same(ImageData.Empty, captures.Take(window.Handle, part: null));
        Assert.True(Stopwatch.GetElapsedTime(started) < TimeSpan.FromSeconds(1));
        Assert.Equal((1, 1), (captures.CountForTest, window.Items.Count));

        window.OnOpen = null;
        release.Set();
        Eventually(() => captures.Take(window.Handle, part: null).Width > 0);
        AssertShows(window, captures.Take(window.Handle, part: null));
        Assert.Equal((1, 1), (window.Items.Count, window.Opened.Count));
    }

    [Fact]
    public void LooksAtAWindowWhoseCallDoesNotReturn_CloseNoOtherCapture()
    {
        var captures = new WindowCaptures(_windows, _clock, answerLimit: TimeSpan.FromSeconds(1));
        var stuck = _windows.Add();
        using var release = new ManualResetEventSlim();
        stuck.OnOpen = () => release.Wait(Patience);
        Assert.Same(ImageData.Empty, captures.Take(stuck.Handle, part: null));

        var others = Enumerable.Range(0, WindowCaptures.MostOpen).Select(_ => _windows.Add()).ToArray();
        foreach (var other in others)
            captures.Take(other.Handle, part: null);
        captures.Take(stuck.Handle, part: null);

        foreach (var other in others)
            other.Opened.Single().AssertStaysOpen();
        release.Set();
    }

    [Fact]
    public void AClosingThatDoesNotReturn_HoldsNobody()
    {
        var window = _windows.Add();
        _captures.Take(window.Handle, part: null);
        using var release = new ManualResetEventSlim();
        window.Opened.Single().OnClose = () => release.Wait(Patience);
        window.OnTake = Tick;

        var started = Stopwatch.GetTimestamp();
        window.Resize(1000, 200);
        AssertShows(window, _captures.Take(window.Handle, part: null));

        Assert.True(Stopwatch.GetElapsedTime(started) < Patience / 2);
        release.Set();
    }

    [Fact]
    public async Task OneWindowsSlowOpening_DoesNotHoldAnother()
    {
        var slow = _windows.Add();
        var quick = _windows.Add();
        using var release = new ManualResetEventSlim();
        slow.OnOpen = () => release.Wait(Patience);

        var slowLook = Look(slow.Handle);
        Eventually(() => slow.Items.Count == 1);
        AssertShows(quick, _captures.Take(quick.Handle, part: null));

        Assert.False(slowLook.IsCompleted);
        release.Set();
        AssertShows(slow, await slowLook.WaitAsync(Patience, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ManyLooksAtOneWindowAtOnce_ShareItsCapture()
    {
        var window = _windows.Add();

        var pictures = await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => Look(window.Handle)));

        Assert.All(pictures, picture => AssertShows(window, picture));
        Assert.Equal((1, 1), (window.Items.Count, window.Opened.Count));
    }

    [Fact]
    public void AFifthWindow_ClosesTheCaptureUnusedLongest()
    {
        var windows = Enumerable.Range(0, 5).Select(_ => _windows.Add()).ToArray();
        foreach (var window in windows[..4])
            _captures.Take(window.Handle, part: null);
        _captures.Take(windows[0].Handle, part: null);

        _captures.Take(windows[4].Handle, part: null);

        Eventually(() => windows[1].Opened.Single().IsClosed);
        foreach (var window in windows.Except([windows[1]]))
            window.Opened.Single().AssertStaysOpen();

        AssertShows(windows[1], _captures.Take(windows[1].Handle, part: null));
        Eventually(() => windows[2].Opened.Single().IsClosed);
        Assert.Equal((1, 2), (windows[1].Items.Count, windows[1].Opened.Count));
    }

    [Fact]
    public void AScaledWindow_IsRefusedLikeItsPrint()
    {
        var window = _windows.Add();
        window.IsScaled = true;

        var refused = Assert.Throws<InvalidOperationException>(() => _captures.Take(window.Handle, part: null));

        Assert.Equal("The window is scaled by Windows; its own picture cannot be taken.", refused.Message);
        Assert.Empty(window.Items);
    }

    [Fact]
    public void AFaultInACapture_ReachesTheLook_AndTheNextLookWorks()
    {
        var window = _windows.Add();
        window.OnOpen = () => throw new NotSupportedException("a fault");

        Assert.Throws<NotSupportedException>(() => _captures.Take(window.Handle, part: null));
        window.OnOpen = null;

        AssertShows(window, _captures.Take(window.Handle, part: null));
    }

    // The time a turn of the capture's thread takes.
    void Tick() => _clock.Advance(TimeSpan.FromMilliseconds(16));

    // The window has its next size before a frame shows the last one, also before the first frame of a capture.
    void KeepResizing(FakeWindow window, Func<int, (int Width, int Height)> size) =>
        window.OnTake = () =>
        {
            var (width, height) = size(window.Opened.Sum(frames => frames.Taken));
            window.Resize(width, height);
            Tick();
        };

    Task<ImageData> Look(nint window) =>
        Task.Run(() => _captures.Take(window, part: null), TestContext.Current.CancellationToken);

    static void AssertShows(FakeWindow window, ImageData picture)
    {
        Assert.Equal((window.Width, window.Height), (picture.Width, picture.Height));
        Assert.All(picture.Pixels, pixel => Assert.Equal(window.Color, pixel));
    }

    static void Eventually(Func<bool> condition) => Assert.True(SpinWait.SpinUntil(condition, Patience));

    sealed class FakeWindows : ICaptureSystem
    {
        readonly ConcurrentDictionary<nint, FakeWindow> _windows = new();
        readonly ConcurrentDictionary<nint, (FakeWindow Window, AutoRect Area)> _children = new();
        readonly ConcurrentDictionary<nint, bool> _hidden = new();
        int _last;

        public FakeWindow Add()
        {
            var number = Interlocked.Increment(ref _last);
            return _windows[number] = new FakeWindow(new CaptureKey(number, 100, (uint)number));
        }

        public nint AddChild(FakeWindow window, AutoRect area)
        {
            nint handle = 1000 + Interlocked.Increment(ref _last);
            _children[handle] = (window, area);
            return handle;
        }

        public void Hide(nint child) => _hidden[child] = true;

        public FakeWindow Replace(FakeWindow window) =>
            _windows[window.Handle] = new FakeWindow(window.Key with { ThreadId = 7000 }) { Color = 0xFFAB_CDEF };

        public void Close(FakeWindow window) => _windows.TryRemove(window.Handle, out _);

        public void CloseAll() => _windows.Clear();

        public CaptureKey TopLevel(nint window)
        {
            if (_children.TryGetValue(window, out var child))
                return child.Window.Key;
            return _windows.TryGetValue(window, out var found) ? found.Key : default;
        }

        // A child stays visible for Windows while its top-level window is minimized.
        public bool IsShown(nint window) =>
            _children.ContainsKey(window)
                ? !_hidden.ContainsKey(window)
                : _windows.TryGetValue(window, out var found) && found.IsShown;

        public bool IsScaled(nint window) => _windows[window].IsScaled;

        public WindowBounds BoundsOf(nint window, nint inside)
        {
            var bounds = _windows[window].Bounds;
            return _children.TryGetValue(inside, out var child)
                ? bounds with
                {
                    Client = child.Area.Offset(bounds.Client.Left, bounds.Client.Top),
                }
                : bounds;
        }

        public ICaptureItem CreateItem(nint window) => _windows[window].CreateItem();
    }

    /// <summary>A window with a title bar of 30 pixels and borders of 1, whose client area has one colour.</summary>
    sealed class FakeWindow(CaptureKey key)
    {
        volatile Tuple<int, int> _size = new(120, 100);
        volatile Tuple<int, int, uint> _border = new(9, 0, Framed);

        public CaptureKey Key => key;

        public nint Handle => key.Window;

        public int Width => _size.Item1;

        public int Height => _size.Item2;

        public (int Left, int Top, uint Style) Border
        {
            get => _border.ToValueTuple();
            set => _border = value.ToTuple();
        }

        public volatile uint Color = 0xFF11_2233;
        public volatile bool IsShown = true;
        public volatile bool IsScaled;
        public volatile bool HasNewFrames = true;
        public volatile bool OutgrowsEveryCapture;
        public volatile Action? OnCreateItem;
        public volatile Action? OnOpen;
        public volatile Action? OnTake;

        public ConcurrentQueue<FakeItem> Items { get; } = new();

        public ConcurrentQueue<FakeFrames> Opened { get; } = new();

        public WindowBounds Bounds
        {
            get
            {
                var (width, height) = _size;
                return new WindowBounds(
                    AutoRect.FromXYWH(500, 400, width + 2, height + 31),
                    AutoRect.FromXYWH(501, 430, width, height),
                    Border
                );
            }
        }

        public void Resize(int width, int height) => _size = new(width, height);

        public FakeItem CreateItem()
        {
            OnCreateItem?.Invoke();
            var item = new FakeItem(this);
            Items.Enqueue(item);
            return item;
        }
    }

    sealed class FakeItem(FakeWindow window) : ICaptureItem
    {
        volatile bool _isReleased;

        public bool IsReleased => _isReleased;

        public ICaptureFrames Open(int width, int height)
        {
            var border = window.Border;
            window.OnOpen?.Invoke();
            var frames = new FakeFrames(window, border, width, height);
            window.Opened.Enqueue(frames);
            return frames;
        }

        public void Dispose() => _isReleased = true;
    }

    /// <summary>
    /// Its frames have the size of the window at the time they are made, as those of Windows, and show it beside its place when
    /// it no longer has the border it had when the capture opened.
    /// </summary>
    sealed class FakeFrames(FakeWindow window, (int, int, uint) border, int roomWidth, int roomHeight) : ICaptureFrames
    {
        const uint Misplaced = 0xFFFF_00FF;

        volatile bool _isClosed;
        volatile int _taken;
        AutoRect _frame;
        uint _newest;

        public volatile Exception? Failure;
        public volatile Action? OnClose;

        public int Width => _frame.Width;

        public int Height => _frame.Height;

        public bool IsWhole => !window.OutgrowsEveryCapture && Width <= roomWidth && Height <= roomHeight;

        public bool IsClosed => _isClosed;

        public int Taken => _taken;

        public ClientCrop LastCrop { get; private set; }

        public bool Take()
        {
            Assert.False(_isClosed);
            if (Failure is { } failure)
                throw failure;
            if (window.HasNewFrames)
                (_frame, _newest) = (window.Bounds.Frame, window.Border == border ? window.Color : Misplaced);
            window.OnTake?.Invoke();
            _taken++;
            return Width > 0;
        }

        public ImageData Copy(ClientCrop crop)
        {
            Assert.False(_isClosed);
            LastCrop = crop;
            var pixels = new uint[crop.Width * crop.Height];
            Array.Fill(pixels, _newest);
            return new ImageData(pixels, crop.Width, crop.Height);
        }

        public void Dispose()
        {
            OnClose?.Invoke();
            Assert.False(_isClosed);
            _isClosed = true;
        }

        /// <summary>A capture that is to close does so within a few turns of its thread.</summary>
        public void AssertStaysOpen()
        {
            var taken = _taken;
            Eventually(() => _isClosed || _taken >= taken + 5);
            Assert.False(_isClosed);
        }
    }
}
