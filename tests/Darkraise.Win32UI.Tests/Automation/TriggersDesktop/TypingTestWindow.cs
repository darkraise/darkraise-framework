using System.Runtime.InteropServices;

namespace Darkraise.Win32UI.Tests.Automation.TriggersDesktop;

/// <summary>
/// A shown, activatable raw Win32 window holding one <c>EDIT</c> control, owned by its own message-pumping thread, for
/// typing into with real input. Only <c>"RealMouse"</c> classes use it.
/// </summary>
/// <remarks>
/// Unlike <c>MsaaTestWindow</c> it can take the foreground, so keys pressed after a click on <see cref="Edit"/> reach
/// the control and go through the keyboard layout of the window's own thread.
/// </remarks>
internal sealed unsafe class TypingTestWindow : IDisposable
{
    const uint WS_OVERLAPPED_CAPTION = 0x00C00000;
    const uint WS_CHILD = 0x40000000;
    const uint WS_VISIBLE = 0x10000000;
    const uint WS_BORDER = 0x00800000;
    const uint WS_EX_TOPMOST = 0x00000008;
    const uint WM_QUIT = 0x0012;
    const uint WM_INPUTLANGCHANGEREQUEST = 0x0050;
    const uint PM_NOREMOVE = 0x0000;
    const int WHITE_BRUSH = 0;

    readonly Thread _thread;
    readonly ManualResetEventSlim _ready = new();
    readonly string _className = $"DarkraiseTypingTest_{Guid.NewGuid():N}";
    volatile bool _stopping;
    volatile uint _threadId;
    bool _disposed;

    public TypingTestWindow()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = nameof(TypingTestWindow) };
        _thread.Start();
        if (!_ready.Wait(TimeSpan.FromSeconds(10)) || Handle == 0 || Edit == 0)
        {
            Dispose();
            throw new InvalidOperationException("The typing test window was not created.");
        }
    }

    public nint Handle { get; private set; }

    public nint Edit { get; private set; }

    public uint ThreadId => _threadId;

    /// <summary>The edit control's text, read with <c>WM_GETTEXT</c>, which the window's thread answers.</summary>
    public string Text
    {
        get
        {
            var text = new char[256];
            fixed (char* buffer = text)
                return new string(buffer, 0, GetWindowTextW(Edit, buffer, text.Length));
        }
    }

    /// <summary>The keyboard layout the window's thread types with.</summary>
    public nint Layout => GetKeyboardLayout(_threadId);

    /// <summary>Asks the window's thread to type with <paramref name="layout"/>; the default window procedure switches it.</summary>
    public void RequestLayout(nint layout) => PostMessageW(Handle, WM_INPUTLANGCHANGEREQUEST, 0, layout);

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _stopping = true;
        var deadline = Environment.TickCount64 + 10_000;
        // A quit posted before the thread has its message queue is lost, so it is posted until the thread ends.
        while (!_thread.Join(50))
        {
            PostThreadMessageW(_threadId, WM_QUIT, 0, 0);
            if (Environment.TickCount64 > deadline)
                throw new InvalidOperationException(
                    "The typing test window's thread did not stop; its window may still be shown."
                );
        }
        _ready.Dispose();
    }

    void Run()
    {
        PeekMessageW(out _, 0, 0, 0, PM_NOREMOVE);
        _threadId = GetCurrentThreadId();
        var instance = GetModuleHandleW(null);
        var registered = false;
        try
        {
            var windowClass = new WNDCLASSEXW
            {
                cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(),
                lpfnWndProc = (nint)(delegate* unmanaged<nint, uint, nint, nint, nint>)&WindowProc,
                hInstance = instance,
                lpszClassName = _className,
                hbrBackground = GetStockObject(WHITE_BRUSH),
            };
            registered = RegisterClassExW(ref windowClass) != 0;
            if (registered && !_stopping)
            {
                Handle = CreateWindowExW(
                    WS_EX_TOPMOST,
                    _className,
                    "Darkraise Typing Test",
                    WS_OVERLAPPED_CAPTION | WS_VISIBLE,
                    100,
                    100,
                    420,
                    120,
                    0,
                    0,
                    instance,
                    0
                );
                // A topmost window fading out after Dispose covers the next desktop test's window for a moment.
                if (Handle != 0)
                {
                    var disabled = 1;
                    _ = DwmSetWindowAttribute(Handle, DWMWA_TRANSITIONS_FORCEDISABLED, ref disabled, sizeof(int));
                }
                if (Handle != 0)
                    Edit = CreateWindowExW(
                        0,
                        "EDIT",
                        "",
                        WS_CHILD | WS_VISIBLE | WS_BORDER,
                        10,
                        10,
                        380,
                        24,
                        Handle,
                        1,
                        instance,
                        0
                    );
            }
            _ready.Set();
            while (Handle != 0 && !_stopping && GetMessageW(out var msg, 0, 0, 0) > 0)
            {
                TranslateMessage(ref msg);
                DispatchMessageW(ref msg);
            }
        }
        finally
        {
            _ready.Set();
            if (Handle != 0)
                DestroyWindow(Handle);
            if (registered)
                UnregisterClassW(_className, instance);
        }
    }

    [UnmanagedCallersOnly]
    static nint WindowProc(nint hwnd, uint msg, nint wParam, nint lParam) => DefWindowProcW(hwnd, msg, wParam, lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct WNDCLASSEXW
    {
        public uint cbSize;
        public uint style;
        public nint lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public nint hInstance;
        public nint hIcon;
        public nint hCursor;
        public nint hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public nint hIconSm;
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
    static extern ushort RegisterClassExW(ref WNDCLASSEXW windowClass);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool UnregisterClassW(string className, nint instance);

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

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetWindowTextW(nint hwnd, char* text, int maxCount);

    [DllImport("user32.dll")]
    static extern nint GetKeyboardLayout(uint threadId);

    const uint DWMWA_TRANSITIONS_FORCEDISABLED = 3;

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(nint hwnd, uint attribute, ref int value, int size);

    [DllImport("user32.dll")]
    static extern bool PostMessageW(nint hwnd, uint msg, nint wParam, nint lParam);

    [DllImport("gdi32.dll")]
    static extern nint GetStockObject(int index);

    [DllImport("user32.dll")]
    static extern nint DefWindowProcW(nint hwnd, uint msg, nint wParam, nint lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern nint GetModuleHandleW(string? moduleName);

    [DllImport("user32.dll")]
    static extern bool PeekMessageW(out MSG msg, nint hwnd, uint min, uint max, uint remove);

    [DllImport("user32.dll")]
    static extern int GetMessageW(out MSG msg, nint hwnd, uint min, uint max);

    [DllImport("user32.dll")]
    static extern bool TranslateMessage(ref MSG msg);

    [DllImport("user32.dll")]
    static extern nint DispatchMessageW(ref MSG msg);

    [DllImport("user32.dll")]
    static extern bool PostThreadMessageW(uint threadId, uint msg, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    static extern bool DestroyWindow(nint hwnd);

    [DllImport("kernel32.dll")]
    static extern uint GetCurrentThreadId();
}
