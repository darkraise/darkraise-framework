using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Darkraise.Win32UI.Automation.Capture;

namespace Darkraise.Win32UI.Tests.Automation.Elements;

/// <summary>
/// A shown, never-activated, topmost raw Win32 window with <c>STATIC</c>, <c>EDIT</c> and <c>BUTTON</c> children,
/// owned by its own message-pumping thread, for reading standard controls through MSAA. Only <c>"RealMouse"</c>
/// classes use it.
/// </summary>
/// <remarks>
/// MSAA reads a control by sending it messages, so its window must pump them; it must be shown because the client of
/// a hidden window, and so everything under it, reads as invisible. The window procedure is an
/// <c>[UnmanagedCallersOnly]</c> function, so no delegate has to stay alive; it records each button's
/// <c>BN_CLICKED</c> and counts the mouse button messages the window and its child controls receive; each child is
/// subclassed with an <c>[UnmanagedCallersOnly]</c> procedure that counts them and calls the control's own.
/// </remarks>
internal sealed unsafe class MsaaTestWindow : IDisposable
{
    public const string Title = "Darkraise MSAA Test";
    public const string LabelText = "File name:";
    public const string SaveText = "Save";
    public const string HiddenText = "Hidden";
    public const string QuotedText = "Say \"hi\"\\now";
    public const int SaveButtonId = 1;

    /// <summary>The client area's colour, RGB: the stock white brush.</summary>
    public const uint BackgroundRgb = 0xFFFFFF;

    const int WHITE_BRUSH = 0;

    const uint WS_POPUP = 0x80000000;
    const uint WS_CHILD = 0x40000000;
    const uint WS_VISIBLE = 0x10000000;
    const uint WS_BORDER = 0x00800000;
    const uint WS_EX_TOPMOST = 0x00000008;
    const uint WS_EX_TOOLWINDOW = 0x00000080;
    const uint WS_EX_NOACTIVATE = 0x08000000;
    const uint BS_DEFPUSHBUTTON = 0x00000001;
    const uint WM_LBUTTONDOWN = 0x0201;
    const uint WM_MBUTTONDBLCLK = 0x0209;
    const uint WM_COMMAND = 0x0111;
    const uint WM_QUIT = 0x0012;
    const uint PM_NOREMOVE = 0x0000;
    const int BN_CLICKED = 0;
    const int GWLP_WNDPROC = -4;

    static readonly ConcurrentDictionary<nint, MsaaTestWindow> s_windows = new();
    static readonly ConcurrentDictionary<nint, (MsaaTestWindow Owner, nint Previous)> s_children = new();

    readonly Thread _thread;
    readonly ManualResetEventSlim _ready = new();
    readonly ConcurrentDictionary<int, int> _clicks = new();
    readonly string _className = $"DarkraiseMsaaTest_{Guid.NewGuid():N}";
    volatile bool _stopping;
    volatile uint _threadId;
    bool _disposed;
    readonly bool _hiddenSaveFirst;
    int _buttonMessages;

    /// <param name="hiddenSaveFirst">Adds a hidden <c>BUTTON</c> "Save" before the default Save button.</param>
    public MsaaTestWindow(bool hiddenSaveFirst = false)
    {
        _hiddenSaveFirst = hiddenSaveFirst;
        _thread = new Thread(Run) { IsBackground = true, Name = nameof(MsaaTestWindow) };
        _thread.Start();
        if (!_ready.Wait(TimeSpan.FromSeconds(10)) || Handle == 0 || QuotedButton == 0)
            throw NotCreated(Dispose);
    }

    /// <summary>
    /// The exception for a window that was not created, after <paramref name="dispose"/> has run; a thread that then
    /// does not stop becomes its inner exception instead of hiding it.
    /// </summary>
    internal static InvalidOperationException NotCreated(Action dispose)
    {
        InvalidOperationException? stuck = null;
        try
        {
            dispose();
        }
        catch (InvalidOperationException exception)
        {
            stuck = exception;
        }
        return new InvalidOperationException("The MSAA test window was not created.", stuck);
    }

    public nint Handle { get; private set; }

    public nint Label { get; private set; }

    public nint Edit { get; private set; }

    public nint SaveButton { get; private set; }

    public nint SecondSaveButton { get; private set; }

    public nint HiddenButton { get; private set; }

    public nint QuotedButton { get; private set; }

    /// <summary>The hidden "Save" button before the default one; 0 unless the window was made with it.</summary>
    public nint HiddenSaveButton { get; private set; }

    /// <summary>The mouse button messages (<c>WM_LBUTTONDOWN</c> to <c>WM_MBUTTONDBLCLK</c>) the window and its child controls have received.</summary>
    public int ButtonMessages => Volatile.Read(ref _buttonMessages);

    readonly ConcurrentQueue<string> _buttonLog = new();

    /// <summary>One line per counted button message: which message, which window, when, and where it came from.</summary>
    public string ButtonLog => string.Join("; ", _buttonLog);

    // A stray message's origin is the open question: InSendMessageEx tells a cross-thread or cross-process send from a
    // posted or input-queue message, the extra info carries an injector's tag, and the position is the cursor's.
    void Record(nint hwnd, uint msg)
    {
        Interlocked.Increment(ref _buttonMessages);
        var position = GetMessagePos();
        _buttonLog.Enqueue(
            $"0x{msg:X4} hwnd=0x{hwnd:X} tick={Environment.TickCount64} send=0x{InSendMessageEx(0):X} "
                + $"extra=0x{GetMessageExtraInfo():X} pos=({(short)(position & 0xFFFF)},{(short)(position >> 16)}) "
                + $"msgTime={GetMessageTime()}"
        );
    }

    /// <summary>Whether the button with <paramref name="controlId"/> reports a click within <paramref name="timeout"/>.</summary>
    public bool WaitForClick(int controlId, TimeSpan timeout)
    {
        var deadline = Environment.TickCount64 + (long)timeout.TotalMilliseconds;
        while (!_clicks.ContainsKey(controlId))
        {
            if (Environment.TickCount64 > deadline)
                return false;
            Thread.Sleep(10);
        }
        return true;
    }

    /// <summary>Stops the window's thread, which destroys the window; throws when the thread does not stop.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _stopping = true;
        var deadline = Environment.TickCount64 + 10_000;
        // A quit posted before the thread has its message queue is lost, so it is posted until the thread ends; a thread
        // still starting sees _stopping instead.
        while (!_thread.Join(50))
        {
            PostThreadMessageW(_threadId, WM_QUIT, 0, 0);
            if (Environment.TickCount64 > deadline)
                throw new InvalidOperationException("The MSAA test window's thread did not stop; its window may still be shown.");
        }
        _ready.Dispose();
    }

    void Run()
    {
        // Windows scales the window of an unaware thread itself, and MSAA then rounds an odd height the other way.
        CaptureNative.UsePerMonitorV2();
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
                CreateWindows(instance);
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
            {
                s_windows.TryRemove(Handle, out _);
                DestroyWindow(Handle);
                foreach (var child in s_children.Where(entry => entry.Value.Owner == this).Select(entry => entry.Key).ToList())
                    s_children.TryRemove(child, out _);
            }
            if (registered)
                UnregisterClassW(_className, instance);
        }
    }

    void CreateWindows(nint instance)
    {
        var handle = CreateWindowExW(
            WS_EX_TOOLWINDOW | WS_EX_TOPMOST | WS_EX_NOACTIVATE,
            _className,
            Title,
            WS_POPUP | WS_BORDER | WS_VISIBLE,
            100,
            100,
            420,
            120,
            0,
            0,
            instance,
            0
        );
        if (handle == 0)
            return;
        s_windows[handle] = this;
        Handle = handle;
        Label = Child("STATIC", LabelText, WS_VISIBLE, 10, 10, 80, 20, 101);
        Edit = Child("EDIT", "", WS_VISIBLE | WS_BORDER, 100, 10, 300, 20, 102);
        if (_hiddenSaveFirst)
            HiddenSaveButton = Child("BUTTON", SaveText, 0, 10, 85, 80, 25, 106);
        SaveButton = Child("BUTTON", SaveText, WS_VISIBLE | BS_DEFPUSHBUTTON, 10, 50, 80, 25, SaveButtonId);
        SecondSaveButton = Child("BUTTON", SaveText, WS_VISIBLE, 100, 50, 80, 25, 103);
        HiddenButton = Child("BUTTON", HiddenText, 0, 190, 50, 80, 25, 104);
        QuotedButton = Child("BUTTON", QuotedText, WS_VISIBLE, 280, 50, 120, 25, 105);

        nint Child(string className, string text, uint style, int x, int y, int width, int height, int id)
        {
            var child = CreateWindowExW(0, className, text, WS_CHILD | style, x, y, width, height, handle, id, instance, 0);
            if (child != 0)
            {
                var procedure = (nint)(delegate* unmanaged<nint, uint, nint, nint, nint>)&ChildProc;
                s_children[child] = (this, SetWindowLongPtrW(child, GWLP_WNDPROC, procedure));
            }
            return child;
        }
    }

    [UnmanagedCallersOnly]
    static nint WindowProc(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        if (msg is >= WM_LBUTTONDOWN and <= WM_MBUTTONDBLCLK && s_windows.TryGetValue(hwnd, out var target))
            target.Record(hwnd, msg);
        if (msg == WM_COMMAND && (int)((wParam >> 16) & 0xFFFF) == BN_CLICKED && s_windows.TryGetValue(hwnd, out var window))
            window._clicks.AddOrUpdate((int)(wParam & 0xFFFF), 1, (_, count) => count + 1);
        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    [UnmanagedCallersOnly]
    static nint ChildProc(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        if (!s_children.TryGetValue(hwnd, out var child))
            return DefWindowProcW(hwnd, msg, wParam, lParam);
        if (msg is >= WM_LBUTTONDOWN and <= WM_MBUTTONDBLCLK)
            child.Owner.Record(hwnd, msg);
        return CallWindowProcW(child.Previous, hwnd, msg, wParam, lParam);
    }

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

    [DllImport("gdi32.dll")]
    static extern nint GetStockObject(int index);

    [DllImport("user32.dll")]
    static extern nint DefWindowProcW(nint hwnd, uint msg, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    static extern nint SetWindowLongPtrW(nint hwnd, int index, nint value);

    [DllImport("user32.dll")]
    static extern nint CallWindowProcW(nint previous, nint hwnd, uint msg, nint wParam, nint lParam);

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

    [DllImport("user32.dll")]
    static extern uint InSendMessageEx(nint reserved);

    [DllImport("user32.dll")]
    static extern nint GetMessageExtraInfo();

    [DllImport("user32.dll")]
    static extern uint GetMessagePos();

    [DllImport("user32.dll")]
    static extern int GetMessageTime();
}
