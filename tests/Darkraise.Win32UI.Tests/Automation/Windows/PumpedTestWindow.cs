using System.Runtime.InteropServices;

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
    const uint WS_EX_TOOLWINDOW = 0x00000080;
    const uint WS_EX_NOACTIVATE = 0x08000000;
    const uint WM_CLOSE = 0x0010;
    const uint WM_QUIT = 0x0012;

    readonly Thread _thread;
    readonly ManualResetEventSlim _ready = new();
    readonly uint _exStyle;
    readonly uint? _childExStyle;
    uint _threadId;
    bool _disposed;

    /// <param name="title">The window's title.</param>
    /// <param name="exStyle">Extended styles added to the window's own.</param>
    /// <param name="childExStyle">When set, one child window filling the client area is created with this extended style.</param>
    public PumpedTestWindow(string title, uint exStyle = 0, uint? childExStyle = null)
    {
        Title = title;
        _exStyle = exStyle;
        _childExStyle = childExStyle;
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

    /// <summary>Asks the window to close; its own thread destroys it.</summary>
    public void Close() => PostMessageW(Handle, WM_CLOSE, 0, 0);

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        PostThreadMessageW(_threadId, WM_QUIT, 0, 0);
        // A thread that never finished starting may still touch _ready, so it is disposed only after the join.
        if (_thread.Join(TimeSpan.FromSeconds(10)))
            _ready.Dispose();
    }

    void Run()
    {
        _threadId = GetCurrentThreadId();
        // Creating the window also creates this thread's message queue, so PostThreadMessageW works once _ready is set.
        Handle = CreateWindowExW(
            _exStyle | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE,
            "STATIC",
            Title,
            WS_POPUP,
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

        while (GetMessageW(out var msg, 0, 0, 0) > 0)
        {
            TranslateMessage(ref msg);
            DispatchMessageW(ref msg);
        }

        if (IsWindow(Handle))
            DestroyWindow(Handle);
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
