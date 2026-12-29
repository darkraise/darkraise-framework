using System.Runtime.InteropServices;
using Darkraise.Win32UI.Tests.Automation.Windows;

namespace Darkraise.Win32UI.Tests.Automation.Providers;

[Collection(AutomationWindowsCollectionDefinition.Name)]
public sealed class UiaTestClientTests : IDisposable
{
    readonly UiaTestClient _client = new();

    public void Dispose() => _client.Dispose();

    [Fact]
    public void ElementFromHandle_ReadsWindowTitle()
    {
        using var window = new PumpedTestWindow("Probe");

        var element = _client.ElementFromHandle(window.Handle);

        Assert.Equal("Probe", element.CurrentName);
        Assert.Equal(window.Handle, element.CurrentNativeWindowHandle);
    }

    [Fact]
    public void ChildrenAndPatterns_ReadThroughTheClientThread()
    {
        using var window = new ButtonProbeWindow("Probe", "Go", 1001);
        var root = _client.ElementFromHandle(window.Handle);

        var children = _client.Children(root);
        var button = _client.FindByAutomationId(root, "1001");

        Assert.Contains(children, child => child.CurrentName == "Go");
        Assert.NotNull(button);
        Assert.Equal("Go", button.CurrentName);
        Assert.Equal(window.Handle, _client.Parent(button)!.CurrentNativeWindowHandle);
        Assert.True(button.Supports(UiaIds.InvokePattern));
        Assert.False(button.Supports(UiaIds.TogglePattern));
        Assert.Null(_client.FindByAutomationId(root, "missing"));

        button.Invoke();

        Assert.True(SpinWait.SpinUntil(() => window.Clicks > 0, TimeSpan.FromSeconds(5)));
    }

    /// <summary>
    /// A never-activated top-level window far off-screen holding one push button, pumped on its own thread; it counts
    /// BN_CLICKED. It is visible because UI Automation leaves out the child windows of a hidden window.
    /// </summary>
    sealed class ButtonProbeWindow : IDisposable
    {
        const uint WS_POPUP = 0x80000000;
        const uint WS_CHILD = 0x40000000;
        const uint WS_VISIBLE = 0x10000000;
        const uint WS_EX_TOOLWINDOW = 0x00000080;
        const uint WS_EX_NOACTIVATE = 0x08000000;
        const uint WM_COMMAND = 0x0111;
        const uint WM_QUIT = 0x0012;
        const int GWLP_WNDPROC = -4;

        readonly Thread _thread;
        readonly ManualResetEventSlim _ready = new();
        readonly string _title;
        readonly string _buttonText;
        readonly int _buttonId;
        WndProc? _proc;
        nint _previousProc;
        uint _threadId;
        int _clicks;

        public ButtonProbeWindow(string title, string buttonText, int buttonId)
        {
            _title = title;
            _buttonText = buttonText;
            _buttonId = buttonId;
            _thread = new Thread(Run) { IsBackground = true, Name = nameof(ButtonProbeWindow) };
            _thread.Start();
            if (!_ready.Wait(TimeSpan.FromSeconds(10)) || Handle == 0)
                throw new InvalidOperationException("The probe window was not created.");
        }

        public nint Handle { get; private set; }

        public int Clicks => Volatile.Read(ref _clicks);

        public void Dispose()
        {
            PostThreadMessageW(_threadId, WM_QUIT, 0, 0);
            _thread.Join(TimeSpan.FromSeconds(10));
        }

        void Run()
        {
            _threadId = GetCurrentThreadId();
            Handle = CreateWindowExW(
                WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE,
                "STATIC",
                _title,
                WS_POPUP | WS_VISIBLE,
                -20000,
                -20000,
                200,
                100,
                0,
                0,
                0,
                0
            );
            if (Handle != 0)
            {
                _proc = Subclassed;
                _previousProc = SetWindowLongPtrW(Handle, GWLP_WNDPROC, Marshal.GetFunctionPointerForDelegate(_proc));
                CreateWindowExW(0, "BUTTON", _buttonText, WS_CHILD | WS_VISIBLE, 10, 10, 80, 30, Handle, _buttonId, 0, 0);
            }
            _ready.Set();
            if (Handle == 0)
                return;

            while (GetMessageW(out var msg, 0, 0, 0) > 0)
            {
                TranslateMessage(ref msg);
                DispatchMessageW(ref msg);
            }
            DestroyWindow(Handle);
        }

        nint Subclassed(nint hwnd, uint message, nint wParam, nint lParam)
        {
            if (message == WM_COMMAND && (wParam & 0xFFFF) == _buttonId && ((wParam >> 16) & 0xFFFF) == 0)
                Interlocked.Increment(ref _clicks);
            return CallWindowProcW(_previousProc, hwnd, message, wParam, lParam);
        }

        delegate nint WndProc(nint hwnd, uint message, nint wParam, nint lParam);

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

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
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
        static extern nint SetWindowLongPtrW(nint hwnd, int index, nint value);

        [DllImport("user32.dll")]
        static extern nint CallWindowProcW(nint previous, nint hwnd, uint message, nint wParam, nint lParam);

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
}
