using System.Collections.Concurrent;
using Darkraise.Win32UI.Core;
using Marshal = global::System.Runtime.InteropServices.Marshal;

namespace Darkraise.Win32UI.Automation.Input;

/// <summary>
/// Registers a system-wide hotkey using the Win32 RegisterHotKey API.
/// The hotkey runs on a dedicated background thread that owns a message-only window.
/// The callback is invoked on that thread each time the hotkey fires.
/// </summary>
/// <remarks>
/// Dispose to unregister the hotkey and release all associated resources.
/// </remarks>
public sealed class RegisteredHotkey : IDisposable
{
    static int _nextId;

    // The window class is registered once per process, so its procedure must serve every hotkey and outlive each one.
    static readonly NativeMethods.WndProc _classWndProc = ClassWndProc;
    static readonly ConcurrentDictionary<nint, RegisteredHotkey> _byWindow = new();

    readonly int _id;
    readonly Action _callback;
    Thread? _thread;
    volatile nint _hwnd;
    volatile bool _running;
    bool _disposed;

    RegisteredHotkey(int id, Action callback)
    {
        _id = id;
        _callback = callback;
    }

    internal int Id => _id;

    internal nint WindowHandle => _hwnd;

    /// <summary>
    /// Registers a global hotkey. The <paramref name="callback"/> is invoked on a
    /// background message-pump thread each time the key combination is pressed.
    /// </summary>
    /// <param name="key">The virtual key code.</param>
    /// <param name="modifiers">The modifier keys (Ctrl, Alt, Shift, Win).</param>
    /// <param name="callback">Action to invoke when the hotkey fires.</param>
    /// <returns>A <see cref="RegisteredHotkey"/> that unregisters on dispose.</returns>
    /// <exception cref="InvalidOperationException">
    /// Thrown if the hotkey could not be registered (e.g., already in use by another process).
    /// </exception>
    public static RegisteredHotkey Register(KeyCode key, ModifierKeys modifiers, Action callback)
    {
        ArgumentNullException.ThrowIfNull(callback);

        var id = Interlocked.Increment(ref _nextId);
        var fsModifiers = MapModifiers(modifiers) | NativeMethods.MOD_NOREPEAT;

        var hotkey = new RegisteredHotkey(id, callback);
        var startState = new StartState(new ManualResetEventSlim(false), (uint)key, fsModifiers);

        var thread = new Thread(hotkey.MessageLoop) { IsBackground = true, Name = $"Darkraise.Hotkey[{id}]" };
        hotkey._thread = thread;
        thread.Start(startState);

        startState.Ready.Wait();

        if (startState.Exception is not null)
            throw startState.Exception;

        return hotkey;
    }

    void MessageLoop(object? state)
    {
        if (state is not StartState s)
            return;

        const string className = "Darkraise.RegisteredHotkey";

        var wc = new WNDCLASS { LpfnWndProc = _classWndProc, LpszClassName = className };

        // Ignore failure — class may already be registered in this process.
        NativeMethods.RegisterClassW(ref wc);

        var hwnd = NativeMethods.CreateWindowExW(
            dwExStyle: 0,
            lpClassName: className,
            lpWindowName: null,
            dwStyle: 0,
            x: 0,
            y: 0,
            nWidth: 0,
            nHeight: 0,
            hWndParent: -3, // HWND_MESSAGE
            hMenu: 0,
            hInstance: 0,
            lpParam: 0
        );

        if (hwnd == 0)
        {
            s.Exception = new InvalidOperationException($"CreateWindowExW failed: 0x{Marshal.GetLastWin32Error():X8}");
            s.Ready.Set();
            return;
        }

        _hwnd = hwnd;
        _byWindow[hwnd] = this;

        if (!NativeMethods.RegisterHotKey(hwnd, _id, s.Modifiers, s.Key))
        {
            // DestroyWindow records its own last error, so RegisterHotKey's is read before it runs.
            var error = Marshal.GetLastWin32Error();
            NativeMethods.DestroyWindow(hwnd);
            _byWindow.TryRemove(hwnd, out _);
            s.Exception = new InvalidOperationException(
                $"RegisterHotKey failed: 0x{error:X8}. " + "The combination may already be in use by another process."
            );
            s.Ready.Set();
            return;
        }

        _running = true;
        s.Ready.Set();

        while (_running && NativeMethods.GetMessage(out var msg, hwnd, 0, 0) > 0)
        {
            NativeMethods.TranslateMessage(in msg);
            NativeMethods.DispatchMessageW(in msg);
        }

        NativeMethods.UnregisterHotKey(hwnd, _id);
        NativeMethods.DestroyWindow(hwnd);
        _byWindow.TryRemove(hwnd, out _);
    }

    static nint ClassWndProc(nint hWnd, uint msg, nint wParam, nint lParam)
    {
        if (msg == NativeConstants.WM_HOTKEY && _byWindow.TryGetValue(hWnd, out var hotkey) && (int)wParam == hotkey._id)
        {
            try
            {
                hotkey._callback();
            }
            catch
            { /* silently absorb — keep the message loop alive */
            }
            return 0;
        }
        return NativeMethods.DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    /// <summary>Unregisters the hotkey and stops the background message loop.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        _running = false;

        var hwnd = _hwnd;
        if (hwnd != 0)
            NativeMethods.PostMessage(hwnd, (uint)NativeConstants.WM_QUIT, 0, 0);

        _thread?.Join(2000);
    }

    static uint MapModifiers(ModifierKeys modifiers)
    {
        uint flags = 0;
        if ((modifiers & ModifierKeys.Alt) != 0)
            flags |= NativeMethods.MOD_ALT;
        if ((modifiers & ModifierKeys.Ctrl) != 0)
            flags |= NativeMethods.MOD_CONTROL;
        if ((modifiers & ModifierKeys.Shift) != 0)
            flags |= NativeMethods.MOD_SHIFT;
        if ((modifiers & ModifierKeys.Win) != 0)
            flags |= NativeMethods.MOD_WIN;
        return flags;
    }

    sealed class StartState(ManualResetEventSlim ready, uint key, uint modifiers)
    {
        public readonly ManualResetEventSlim Ready = ready;
        public readonly uint Key = key;
        public readonly uint Modifiers = modifiers;
        public Exception? Exception;
    }
}
