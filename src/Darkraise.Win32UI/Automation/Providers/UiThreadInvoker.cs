using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using Darkraise.Win32UI.Core;

namespace Darkraise.Win32UI.Automation.Providers;

/// <summary>
/// Runs a provider call on the UI thread of the window that owns the provider and returns its result.
/// </summary>
/// <remarks>
/// Providers declare <c>UseComThreading</c>, so UI Automation calls them on its own worker threads, while the control tree
/// they read belongs to the window's thread. The call is sent to the window itself, not to the process-wide
/// <see cref="MessageLoop"/> dispatcher, so it reaches the right thread even in a process with several UI threads, and a
/// modal loop on that thread still answers it.
/// </remarks>
internal static class UiThreadInvoker
{
    internal const int UIA_E_ELEMENTNOTAVAILABLE = unchecked((int)0x80040201);
    const int UIA_E_TIMEOUT = unchecked((int)0x80131505);
    const uint TimeoutMilliseconds = 5000;

    static readonly Lazy<uint> s_message = new(() => NativeMethods.RegisterWindowMessage("Darkraise.UiaProviderCall"));

    /// <summary>Test seam: receives the native id of the thread each provider call ran on.</summary>
    internal static Action<uint>? CallObservedForTest;

    /// <summary>The registered message a window passes to <see cref="Dispatch"/>.</summary>
    internal static uint Message => s_message.Value;

    // The generated COM stub returns an exception's HResult to the caller, so this is what UI Automation sees.
    internal static Exception ElementNotAvailable() => Marshal.GetExceptionForHR(UIA_E_ELEMENTNOTAVAILABLE)!;

    internal static T Invoke<T>(nint hwnd, Func<T> call)
    {
        if (hwnd == 0 || !NativeMethods.IsWindow(hwnd))
            throw ElementNotAvailable();
        if (NativeMethods.GetWindowThreadProcessId(hwnd, out _) == NativeMethods.GetCurrentThreadId())
            return Run(call);

        var work = new Work<T>(call);
        var handle = GCHandle.Alloc(work);
        var sent = NativeMethods.SendMessageTimeoutW(
            hwnd,
            Message,
            GCHandle.ToIntPtr(handle),
            0,
            NativeConstants.SMTO_NORMAL,
            TimeoutMilliseconds,
            out _
        );
        if (!work.TryAbandon())
        {
            handle.Free();
            work.Failure?.Throw();
            return work.Result;
        }
        // A send that returned, or a window that is gone, leaves nothing to run the work; after a timeout the window
        // may still take it, and Dispatch frees the handle then.
        var timedOut = sent == 0 && NativeMethods.IsWindow(hwnd);
        if (!timedOut)
            handle.Free();
        throw timedOut ? Marshal.GetExceptionForHR(UIA_E_TIMEOUT)! : ElementNotAvailable();
    }

    /// <summary>Queues <paramref name="action"/> on the window's thread without waiting for it; dropped when the
    /// window is gone.</summary>
    internal static void Post(nint hwnd, Action action)
    {
        var handle = GCHandle.Alloc(new Posted(action));
        if (!NativeMethods.PostMessage(hwnd, Message, GCHandle.ToIntPtr(handle), 0))
            handle.Free();
    }

    /// <summary>Runs the work a <see cref="Message"/> carries; called by the window on its own thread.</summary>
    internal static void Dispatch(nint wParam)
    {
        var handle = GCHandle.FromIntPtr(wParam);
        if (handle.Target is IWork work && !work.RunUnlessAbandoned())
            handle.Free();
    }

    static T Run<T>(Func<T> call)
    {
        CallObservedForTest?.Invoke(NativeMethods.GetCurrentThreadId());
        return call();
    }

    interface IWork
    {
        /// <summary>Runs the work; false when the caller had already given up on it, so the handle is the window's to free.</summary>
        bool RunUnlessAbandoned();
    }

    sealed class Posted(Action action) : IWork
    {
        public bool RunUnlessAbandoned()
        {
            CallObservedForTest?.Invoke(NativeMethods.GetCurrentThreadId());
            action();
            return false;
        }
    }

    sealed class Work<T>(Func<T> call) : IWork
    {
        const int Pending = 0;
        const int Running = 1;
        const int Abandoned = 2;
        const int Done = 3;

        int _state;

        public T Result { get; private set; } = default!;

        public ExceptionDispatchInfo? Failure { get; private set; }

        public bool RunUnlessAbandoned()
        {
            if (Interlocked.CompareExchange(ref _state, Running, Pending) != Pending)
                return false;
            try
            {
                Result = Run(call);
            }
            catch (Exception exception)
            {
                Failure = ExceptionDispatchInfo.Capture(exception);
            }
            return Interlocked.Exchange(ref _state, Done) != Abandoned;
        }

        /// <summary>True when the work had not finished, which marks it abandoned; false when its result is ready.</summary>
        public bool TryAbandon()
        {
            var previous = Interlocked.CompareExchange(ref _state, Abandoned, Pending);
            if (previous == Pending)
                return true;
            return previous == Running && Interlocked.CompareExchange(ref _state, Abandoned, Running) == Running;
        }
    }
}
