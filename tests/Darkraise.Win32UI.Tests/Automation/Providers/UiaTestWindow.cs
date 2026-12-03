using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests.Automation.Providers;

/// <summary>
/// A Darkraise <see cref="Window"/> shown inactive far off-screen and pumped on its own STA thread, so a
/// <see cref="UiaTestClient"/> on another thread can reach its provider. The thread is exempt from the suite's HWND guard
/// because it pumps, which is the reason the guard exists.
/// </summary>
internal sealed class UiaTestWindow : IDisposable
{
    const uint WM_CLOSE = 0x0010;
    const uint WM_QUIT = 0x0012;
    const uint WM_APP_RUN = 0x8000 + 0x19;

    readonly Thread _thread;
    readonly ManualResetEventSlim _ready = new();
    readonly Action<Window>? _configure;
    readonly System.Collections.Concurrent.ConcurrentQueue<Action> _work = new();
    ExceptionDispatchInfo? _failure;
    uint _threadId;

    public UiaTestWindow(string title, Action<Window>? configure = null)
    {
        Title = title;
        _configure = configure;
        _thread = new Thread(Run) { IsBackground = true, Name = nameof(UiaTestWindow) };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        if (!_ready.Wait(TimeSpan.FromSeconds(20)))
            throw new TimeoutException("The test window was not shown within 20 seconds.");
        _failure?.Throw();
    }

    public string Title { get; }

    public Window Window { get; private set; } = null!;

    public nint Handle { get; private set; }

    /// <summary>The native id of the window's UI thread.</summary>
    public uint UiThreadId => _threadId;

    /// <summary>Closes the window on its own thread and waits until the handle is gone.</summary>
    public void Destroy()
    {
        PostMessageW(Handle, WM_CLOSE, 0, 0);
        if (!SpinWait.SpinUntil(() => !NativeMethods.IsWindow(Handle), TimeSpan.FromSeconds(10)))
            throw new TimeoutException("The test window was not destroyed within 10 seconds.");
    }

    /// <summary>Runs <paramref name="call"/> on the window's UI thread and returns its result.</summary>
    public T Run<T>(Func<T> call)
    {
        T result = default!;
        ExceptionDispatchInfo? failure = null;
        using var done = new ManualResetEventSlim();
        _work.Enqueue(() =>
        {
            try
            {
                result = call();
            }
            catch (Exception exception)
            {
                failure = ExceptionDispatchInfo.Capture(exception);
            }
            done.Set();
        });
        PostThreadMessageW(_threadId, WM_APP_RUN, 0, 0);
        if (!done.Wait(TimeSpan.FromSeconds(10)))
            throw new TimeoutException("The test window's thread did not run the call within 10 seconds.");
        failure?.Throw();
        return result;
    }

    public void Run(Action call) =>
        Run(() =>
        {
            call();
            return 0;
        });

    public void Dispose()
    {
        if (NativeMethods.IsWindow(Handle))
            PostMessageW(Handle, WM_CLOSE, 0, 0);
        PostThreadMessageW(_threadId, WM_QUIT, 0, 0);
        _thread.Join(TimeSpan.FromSeconds(10));
    }

    void Run()
    {
        _threadId = NativeMethods.GetCurrentThreadId();
        NativeWindow.AllowHandleCreationOnThisThread = true;
        try
        {
            ThemeManager.Initialize();
            var window = new Window
            {
                Title = Title,
                X = -20000,
                Y = -20000,
                Width = 320,
                Height = 200,
                ShowMode = WindowShowMode.Inactive,
            };
            _configure?.Invoke(window);
            window.Show();
            Window = window;
            Handle = window.Handle;
        }
        catch (Exception exception)
        {
            _failure = ExceptionDispatchInfo.Capture(exception);
            _ready.Set();
            return;
        }
        _ready.Set();

        while (GetMessageW(out var msg, 0, 0, 0) > 0)
        {
            if (msg.hwnd == 0 && msg.message == WM_APP_RUN)
            {
                while (_work.TryDequeue(out var work))
                    work();
                continue;
            }
            TranslateMessage(ref msg);
            DispatchMessageW(ref msg);
        }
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
}
