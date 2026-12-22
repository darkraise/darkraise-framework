using System.Runtime.InteropServices;
using Darkraise.Win32UI.Automation.Capture;
using Darkraise.Win32UI.Automation.Types;

namespace Darkraise.Win32UI.Automation.Screen;

/// <summary>A top-level window, told from a later one that Windows gave the same handle.</summary>
internal readonly record struct CaptureKey(nint Window, uint ProcessId, uint ThreadId);

/// <summary>Windows refused a call a capture is made of.</summary>
internal sealed class CaptureFailedException(int result) : ExternalException($"A window capture failed (0x{result:X8}).", result)
{
    /// <exception cref="CaptureFailedException"><paramref name="result"/> is a failure.</exception>
    public static void ThrowIfFailed(int result)
    {
        if (result < 0)
            throw new CaptureFailedException(result);
    }
}

/// <summary>What window captures ask of Windows; a test answers in its place.</summary>
internal interface ICaptureSystem
{
    /// <summary>The top-level window that <paramref name="window"/> is or lies in; default when there is none.</summary>
    CaptureKey TopLevel(nint window);

    /// <summary>Whether a window is visible, and so all windows it lies in, and is not minimized itself.</summary>
    bool IsShown(nint window);

    /// <summary>Whether Windows stretches a top-level window's picture for the display's scale.</summary>
    bool IsScaled(nint window);

    /// <summary>A top-level window's rectangles, with the client area of <paramref name="inside"/>, itself or a child.</summary>
    WindowBounds BoundsOf(nint window, nint inside);

    /// <exception cref="ExternalException">Windows does not capture this window.</exception>
    ICaptureItem CreateItem(nint window);
}

/// <summary>A window as Windows knows it for capturing, whether or not a capture runs.</summary>
internal interface ICaptureItem : IDisposable
{
    /// <summary>Starts a capture with room for a window of this size.</summary>
    /// <exception cref="ExternalException">The capture did not start.</exception>
    ICaptureFrames Open(int width, int height);
}

/// <summary>A running capture. The room it has never changes.</summary>
internal interface ICaptureFrames : IDisposable
{
    /// <summary>The width the window had when the newest frame was made.</summary>
    int Width { get; }

    /// <summary>The height the window had when the newest frame was made.</summary>
    int Height { get; }

    /// <summary>False when the window had no room in the newest frame, which is then cut off.</summary>
    bool IsWhole { get; }

    /// <summary>Takes the frames that came and keeps the newest of them; false as long as none has come.</summary>
    /// <exception cref="ExternalException">The capture no longer works.</exception>
    bool Take();

    /// <summary>The asked pixels of the newest frame.</summary>
    /// <exception cref="ExternalException">The capture no longer works.</exception>
    ImageData Copy(ClientCrop crop);
}

/// <summary>
/// The capture of one top-level window. A look opens it, and it stays open for the next one until nobody has looked for
/// <see cref="UnusedLimit"/>, or the window is hidden, minimized or closed, has outgrown it, or got another border.
/// </summary>
/// <remarks>
/// A thread of its own does everything with it, so that a call into Windows that does not return costs a look, not the
/// caller. Between looks the thread takes the frames as they come: Windows drops a frame that finds no free buffer. It keeps
/// the item until the window closes, because one made when there is no other leaves a port open in this process for good.
/// </remarks>
internal sealed class WindowCapture
{
    /// <summary>How long a capture stays open without a look.</summary>
    public static readonly TimeSpan UnusedLimit = TimeSpan.FromSeconds(60);

    /// <summary>How long one look may wait for a frame, from the time its capture is open.</summary>
    public static readonly TimeSpan PictureLimit = TimeSpan.FromSeconds(2);

    /// <summary>
    /// How long a look waits for a frame of the window's present size before it takes one of another size. The frame after
    /// a single resize comes in time; while the border is dragged, the window has its next size before a frame shows the last.
    /// </summary>
    public static readonly TimeSpan ResizeLimit = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// How long a look right after a resize leaves the window for drawing itself in its new size. Until it has, the desktop
    /// shows its old content stretched.
    /// </summary>
    public static readonly TimeSpan RedrawTime = TimeSpan.FromMilliseconds(30);

    /// <summary>How much a window can grow in each direction before it needs another capture.</summary>
    public const int Room = 256;

    const int MostRefusalsPerLook = 3;
    const int FrameMilliseconds = 10;
    const int ClosedMilliseconds = 1000;

    sealed class Request(nint window, AutoRect? part) : TaskCompletionSource<ImageData?>
    {
        public nint Window => window;

        public AutoRect? Part => part;
    }

    readonly ICaptureSystem _system;
    readonly TimeProvider _clock;
    readonly Action<WindowCapture> _ended;
    readonly object _gate = new();
    readonly Queue<Request> _requests = new();
    bool _closeAsked;

    // Only the capture's own thread uses these.
    ICaptureItem? _item;
    ICaptureFrames? _frames;
    (int Left, int Top, uint Style) _border;
    (int Width, int Height) _size;
    long? _resized;

    /// <summary>
    /// Starts the capture's thread, which calls <paramref name="ended"/> once, when the window has closed; after that nobody
    /// may ask.
    /// </summary>
    public WindowCapture(CaptureKey key, ICaptureSystem system, TimeProvider clock, Action<WindowCapture> ended)
    {
        Key = key;
        _system = system;
        _clock = clock;
        _ended = ended;
        new Thread(Run) { IsBackground = true, Name = "Window capture" }.Start();
    }

    public CaptureKey Key { get; }

    /// <summary>The answer a look stopped waiting for. <see cref="WindowCaptures"/> keeps it here, under its own lock.</summary>
    public Task? Overdue { get; set; }

    /// <summary>
    /// Asks for <paramref name="part"/> of the client area of <paramref name="window"/>, which is the captured window or a
    /// child in it. The answer is empty when there is no picture, and null when the window closed before it was taken.
    /// </summary>
    public Task<ImageData?> Ask(nint window, AutoRect? part)
    {
        var request = new Request(window, part);
        lock (_gate)
        {
            _requests.Enqueue(request);
            Monitor.Pulse(_gate);
        }
        return request.Task;
    }

    /// <summary>Closes the capture until somebody asks again.</summary>
    public void Close()
    {
        lock (_gate)
        {
            _closeAsked = true;
            Monitor.Pulse(_gate);
        }
    }

    void Run()
    {
        // Rectangles are in physical pixels, as captured pictures are, whatever the process is.
        CaptureNative.UsePerMonitorV2();
        var lastLook = _clock.GetTimestamp();
        while (_system.TopLevel(Key.Window) == Key)
        {
            var (request, close) = Next();
            if (request is not null)
            {
                Answer(request);
                lastLook = _clock.GetTimestamp();
            }
            else if (close || _clock.GetElapsedTime(lastLook) >= UnusedLimit || !_system.IsShown(Key.Window) || HasOtherBorder())
                CloseFrames();
            else
                TakeFrames();
        }
        _ended(this);
        lock (_gate)
        {
            while (_requests.TryDequeue(out var request))
                request.SetResult(null);
        }
        CloseFrames();
        _item?.Dispose();
    }

    (Request? Request, bool Close) Next()
    {
        lock (_gate)
        {
            if (_requests.Count == 0 && !_closeAsked)
                Monitor.Wait(_gate, _frames is null ? ClosedMilliseconds : FrameMilliseconds);
            if (_requests.TryDequeue(out var request))
                return (request, false);
            var close = _closeAsked;
            _closeAsked = false;
            return (null, close);
        }
    }

    void Answer(Request request)
    {
        try
        {
            request.SetResult(Picture(request));
        }
        catch (Exception exception)
        {
            request.SetException(exception);
        }
    }

    ImageData Picture(Request request)
    {
        var started = _clock.GetTimestamp();
        long? opened = null;
        var refusals = 0;
        var (largestWidth, largestHeight) = (0, 0);
        while (_system.IsShown(Key.Window))
        {
            // The captured window shows something else where a hidden child lies.
            if (!_system.IsShown(request.Window))
                return ImageData.Empty;
            if (_system.IsScaled(Key.Window))
                throw ScreenCapture.ScaledWindow();
            try
            {
                if (HasOtherBorder())
                    CloseFrames();
                if (_frames is null)
                {
                    _item ??= _system.CreateItem(Key.Window);
                    // Read before the capture opens, so that a change in between is noticed.
                    (var frame, _, _border) = _system.BoundsOf(Key.Window, request.Window);
                    // One that did not fit may be smaller now, and large again when the next frame is made.
                    (largestWidth, largestHeight) = (Math.Max(largestWidth, frame.Width), Math.Max(largestHeight, frame.Height));
                    _frames = _item.Open(largestWidth + Room, largestHeight + Room);
                    opened ??= _clock.GetTimestamp();
                }
                if (TakeNewest(_frames))
                {
                    if (!_frames.IsWhole)
                    {
                        // Windows can give a running capture more room, but then sends no frame of a still window.
                        (largestWidth, largestHeight) = (
                            Math.Max(largestWidth, _frames.Width),
                            Math.Max(largestHeight, _frames.Height)
                        );
                        CloseFrames();
                    }
                    else if (Crop(_frames.Width, _frames.Height) is { } crop)
                        return crop.Width > 0 && crop.Height > 0 ? _frames.Copy(crop) : ImageData.Empty;
                }
            }
            catch (ExternalException)
            {
                // Windows refuses the window, or the driver took the device away, which a new capture gets over.
                CloseFrames();
                if (++refusals == MostRefusalsPerLook)
                    return ImageData.Empty;
                continue;
            }
            if (_clock.GetElapsedTime(opened ?? started) >= PictureLimit)
                return ImageData.Empty;
            // The next capture is opened before the last one has closed, or their Direct3D device would be made anew.
            if (_frames is not null)
                Thread.Sleep(FrameMilliseconds);
        }
        // Its last frame is from before it was minimized or hidden.
        CloseFrames();
        return ImageData.Empty;

        ClientCrop? Crop(int width, int height)
        {
            var bounds = _system.BoundsOf(Key.Window, request.Window);
            var isRedrawn = _resized is not { } resized || _clock.GetElapsedTime(resized) >= RedrawTime;
            var fits = (isRedrawn && bounds.IsShownBy(width, height)) || _clock.GetElapsedTime(started) >= ResizeLimit;
            // One that was minimized, hidden or closed since has rectangles that say nothing about the frame.
            return fits && bounds.Border == _border && _system.IsShown(Key.Window) && _system.IsShown(request.Window)
                ? ClientCrop.Of(width, height, bounds, isChild: request.Window != Key.Window, request.Part)
                : null;
        }
    }

    // Windows does not tell a running capture that its window was maximized or restored: the pictures then lie beside their
    // place by as much as the borders differ from those at its opening, and can stay there when the old borders are back. So
    // this is asked between looks too; only a change undone within some milliseconds goes unnoticed. The style counts as well:
    // a window with a region has no invisible borders, nor has a borderless one, and going from one to the other and back can
    // do the same.
    bool HasOtherBorder() => _system.BoundsOf(Key.Window, Key.Window).Border != _border;

    void TakeFrames()
    {
        try
        {
            if (_frames is not null)
                TakeNewest(_frames);
        }
        catch (ExternalException)
        {
            CloseFrames();
        }
    }

    bool TakeNewest(ICaptureFrames frames)
    {
        if (!frames.Take())
            return false;
        if (_size != (frames.Width, frames.Height))
        {
            // The first frame of all says nothing about a resize.
            if (_size != default)
                _resized = _clock.GetTimestamp();
            _size = (frames.Width, frames.Height);
        }
        return true;
    }

    // Closing calls the capture service, which was seen not to answer, so it happens where nobody waits for it.
    void CloseFrames()
    {
        if (_frames is { } frames)
            ThreadPool.UnsafeQueueUserWorkItem(static closing => closing.Dispose(), frames, preferLocal: false);
        _frames = null;
    }
}

/// <summary>
/// The window captures of the process: one for each window, at most <see cref="MostOpen"/> of them open. A look without an
/// answer after <paramref name="answerLimit"/> has no picture, and neither has a later one until that answer came.
/// </summary>
internal sealed class WindowCaptures(ICaptureSystem system, TimeProvider clock, TimeSpan answerLimit)
{
    /// <summary>An open capture holds three pictures of its window in video memory.</summary>
    public const int MostOpen = 4;

    /// <summary>The captures behind <see cref="CaptureOptions.GraphicsCapture"/>.</summary>
    public static WindowCaptures Shared { get; } =
        new(new GraphicsCaptureSystem(), TimeProvider.System, WindowCapture.PictureLimit * 2);

    readonly Lock _gate = new();
    readonly Dictionary<CaptureKey, WindowCapture> _captures = [];

    // The captures that may be open, the one asked last first.
    readonly List<WindowCapture> _recent = [];

    internal int CountForTest
    {
        get
        {
            lock (_gate)
                return _captures.Count;
        }
    }

    /// <summary>
    /// The picture of <paramref name="part"/> of a window's client area, null for all of it, as the desktop shows the window
    /// or would show it if nothing covered it. Empty when there is none: the window is gone, minimized or hidden, or Windows
    /// does not capture it.
    /// </summary>
    /// <exception cref="InvalidOperationException">Windows scales the window.</exception>
    public ImageData Take(nint window, AutoRect? part)
    {
        while (true)
        {
            var key = system.TopLevel(window);
            if (key == default)
                return ImageData.Empty;
            WindowCapture capture;
            Task<ImageData?> answer;
            lock (_gate)
            {
                if (!_captures.TryGetValue(key, out capture!))
                    _captures.Add(key, capture = new WindowCapture(key, system, clock, Forget));
                if (capture.Overdue is { IsCompleted: false })
                    return ImageData.Empty;
                CloseOneTooMany(capture);
                answer = capture.Ask(window, part);
            }
            try
            {
                if (!answer.Wait(answerLimit))
                {
                    // A call into Windows does not return. Another capture would most likely leave one more thread waiting.
                    lock (_gate)
                        capture.Overdue = answer;
                    return ImageData.Empty;
                }
            }
            catch (AggregateException)
            {
                // GetResult below throws what is in it.
            }
            if (answer.GetAwaiter().GetResult() is { } picture)
                return picture;
        }
    }

    // Closes the capture unused longest when there is no room for this one beside the others.
    void CloseOneTooMany(WindowCapture asked)
    {
        _recent.Remove(asked);
        _recent.Insert(0, asked);
        if (_recent.Count > MostOpen)
        {
            _recent[^1].Close();
            _recent.RemoveAt(MostOpen);
        }
    }

    void Forget(WindowCapture capture)
    {
        lock (_gate)
        {
            _captures.Remove(capture.Key);
            _recent.Remove(capture);
        }
    }
}
