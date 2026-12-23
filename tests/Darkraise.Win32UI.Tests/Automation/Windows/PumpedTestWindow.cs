using System.Runtime.InteropServices;
using Darkraise.Win32UI.Automation.Capture;
using Darkraise.Win32UI.Tests.Automation.Support;

namespace Darkraise.Win32UI.Tests.Automation.Windows;

/// <summary>
/// Every test class that creates a <see cref="PumpedTestWindow"/> joins this collection, so real windows never
/// exist beside the parallel suite.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class AutomationWindowsCollectionDefinition
{
    public const string Name = "AutomationWindows";
}

/// <summary>
/// A hidden, never-activated top-level STATIC tool window owned by its own message-pumping thread.
/// </summary>
/// <remarks>
/// Reading the title of a window in the same process sends it WM_GETTEXT; a window owned by a thread that
/// does not pump messages would hang every caller, including parallel tests that enumerate windows.
/// The window is created with raw <c>CreateWindowExW</c> (not Win32UI's <c>NativeWindow</c>, which the test
/// assembly forbids), without <c>WS_VISIBLE</c>, and is destroyed on its own thread before
/// <see cref="Dispose"/> returns.
/// </remarks>
internal sealed class PumpedTestWindow : IDisposable
{
    const uint WS_POPUP = 0x80000000;
    const uint WS_CHILD = 0x40000000;
    const uint WS_VISIBLE = 0x10000000;
    const uint WS_MINIMIZE = 0x20000000;
    const uint WS_EX_TOOLWINDOW = 0x00000080;
    const uint WS_EX_NOACTIVATE = 0x08000000;
    const uint WM_CLOSE = 0x0010;
    const uint WM_QUIT = 0x0012;
    const uint WM_APP_SLEEP = 0x8001;
    const uint WM_APP_SLOW = 0x8002;
    const uint PM_REMOVE = 0x0001;

    readonly Thread _thread;
    readonly ManualResetEventSlim _ready = new();
    readonly ManualResetEventSlim _asleep = new();
    readonly ManualResetEventSlim _wake = new();
    readonly uint _exStyle;
    readonly uint? _childExStyle;
    readonly PrivateDesktop? _desktop;
    readonly bool _minimized;
    readonly bool _dpiAware;
    uint _threadId;
    bool _disposed;

    /// <param name="title">The window's title.</param>
    /// <param name="exStyle">Extended styles added to the window's own.</param>
    /// <param name="childExStyle">When set, one child window filling the client area is created with this extended style.</param>
    /// <param name="desktop">When set, the desktop the window is created on, for a test whose calls would show the window.</param>
    /// <param name="minimized">Whether the window starts minimized; it is hidden all the same.</param>
    /// <param name="dpiAware">
    /// Whether the window is per-monitor v2 DPI aware, so that Windows never scales it. Otherwise it is what the process is at
    /// that moment, and in a run of the whole suite another test makes the process aware.
    /// </param>
    public PumpedTestWindow(
        string title,
        uint exStyle = 0,
        uint? childExStyle = null,
        PrivateDesktop? desktop = null,
        bool minimized = false,
        bool dpiAware = false
    )
    {
        Title = title;
        _exStyle = exStyle;
        _childExStyle = childExStyle;
        _desktop = desktop;
        _minimized = minimized;
        _dpiAware = dpiAware;
        _thread = new Thread(Run) { IsBackground = true, Name = nameof(PumpedTestWindow) };
        _thread.Start();
        if (!_ready.Wait(TimeSpan.FromSeconds(10)) || Handle == 0)
        {
            Dispose();
            throw new InvalidOperationException("The test window was not created.");
        }
    }

    public string Title { get; }

    public nint Handle { get; private set; }

    /// <summary>The child window filling the client area, or 0 when none was asked for.</summary>
    public nint ChildHandle { get; private set; }

    /// <summary>
    /// Runs on the window's thread for each posted message it reads, before the message is dispatched. False ends the
    /// thread, and the window with it.
    /// </summary>
    public Func<uint, bool>? OnMessage { get; set; }

    /// <summary>
    /// Stops the window's thread from handling any message, as a program that hangs does, until <see cref="Wake"/>; after
    /// 15 s it wakes by itself, so a call that waits on the window fails its test instead of holding the run.
    /// </summary>
    public void Sleep()
    {
        _wake.Reset();
        PostMessageW(Handle, WM_APP_SLEEP, 0, 0);
        if (!_asleep.Wait(TimeSpan.FromSeconds(10)))
            throw new InvalidOperationException("The test window did not fall asleep.");
    }

    public bool IsAsleep => _asleep.IsSet;

    public void Wake() => _wake.Set();

    /// <summary>
    /// From now on the window's thread handles whatever messages have come and then sleeps this long, as a game with few
    /// frames a second does.
    /// </summary>
    public void SlowDown(int milliseconds) => PostMessageW(Handle, WM_APP_SLOW, milliseconds, 0);

    /// <summary>Asks the window to close; its own thread destroys it.</summary>
    public void Close() => PostMessageW(Handle, WM_CLOSE, 0, 0);

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        Wake();
        PostThreadMessageW(_threadId, WM_QUIT, 0, 0);
        // A thread that never finished starting may still touch the events, so they are disposed only after the join.
        if (!_thread.Join(TimeSpan.FromSeconds(10)))
            return;
        _ready.Dispose();
        _asleep.Dispose();
        _wake.Dispose();
    }

    void Run()
    {
        _threadId = GetCurrentThreadId();
        _desktop?.Enter();
        if (_dpiAware)
            CaptureNative.UsePerMonitorV2();
        // Creating the window also creates this thread's message queue, so PostThreadMessageW works once _ready is set.
        Handle = CreateWindowExW(
            _exStyle | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE,
            "STATIC",
            Title,
            _minimized ? WS_POPUP | WS_MINIMIZE : WS_POPUP,
            0,
            0,
            100,
            100,
            0,
            0,
            0,
            0
        );
        if (Handle != 0 && _childExStyle is { } childExStyle)
            ChildHandle = CreateWindowExW(childExStyle, "STATIC", "", WS_CHILD | WS_VISIBLE, 0, 0, 100, 100, Handle, 0, 0, 0);
        _ready.Set();
        if (Handle == 0)
            return;

        var pause = 0;
        while (Next(out var msg, pause) && OnMessage?.Invoke(msg.message) != false)
        {
            if (msg.message == WM_APP_SLOW)
            {
                pause = (int)msg.wParam;
                continue;
            }
            if (msg.message == WM_APP_SLEEP)
            {
                _asleep.Set();
                _wake.Wait(TimeSpan.FromSeconds(15));
                _asleep.Reset();
                continue;
            }
            TranslateMessage(ref msg);
            DispatchMessageW(ref msg);
        }

        if (IsWindow(Handle))
            DestroyWindow(Handle);
    }

    static bool Next(out MSG msg, int pause)
    {
        if (pause == 0)
            return GetMessageW(out msg, 0, 0, 0) > 0;
        while (!PeekMessageW(out msg, 0, 0, 0, PM_REMOVE))
            Thread.Sleep(pause);
        return msg.message != WM_QUIT;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MSG
    {
        public nint hwnd;
        public uint message;
        public nint wParam;
        public nint lParam;
        public uint time;
        public int ptX;
        public int ptY;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern nint CreateWindowExW(
        uint exStyle,
        string className,
        string windowName,
        uint style,
        int x,
        int y,
        int width,
        int height,
        nint parent,
        nint menu,
        nint instance,
        nint param
    );

    [DllImport("user32.dll")]
    static extern int GetMessageW(out MSG msg, nint hwnd, uint min, uint max);

    [DllImport("user32.dll")]
    static extern bool PeekMessageW(out MSG msg, nint hwnd, uint min, uint max, uint remove);

    [DllImport("user32.dll")]
    static extern bool TranslateMessage(ref MSG msg);

    [DllImport("user32.dll")]
    static extern nint DispatchMessageW(ref MSG msg);

    [DllImport("user32.dll")]
    static extern bool PostMessageW(nint hwnd, uint msg, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    static extern bool PostThreadMessageW(uint threadId, uint msg, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    static extern bool IsWindow(nint hwnd);

    [DllImport("user32.dll")]
    static extern bool DestroyWindow(nint hwnd);

    [DllImport("kernel32.dll")]
    static extern uint GetCurrentThreadId();
}
