using Darkraise.Win32UI.Automation;
using Darkraise.Win32UI.Automation.Triggers;

namespace Darkraise.Win32UI.Tests.Automation.Triggers;

// Installs no real hook: counts install attempts and live hooks per kind ("keyboard", "mouse", "winEvent").
internal sealed class FakeHooks
{
    readonly object _lock = new();
    readonly Dictionary<string, int> _live = [];
    readonly Dictionary<string, int> _attempts = [];
    readonly List<int> _installThreads = [];
    volatile string? _failKind;

    // The kind whose installs throw AutomationException; null for none.
    public string? FailKind
    {
        get => _failKind;
        set => _failKind = value;
    }

    public IReadOnlyList<int> InstallThreads
    {
        get
        {
            lock (_lock)
                return [.. _installThreads];
        }
    }

    public int LiveTotal
    {
        get
        {
            lock (_lock)
                return _live.Values.Sum();
        }
    }

    public int Live(string kind)
    {
        lock (_lock)
            return _live.GetValueOrDefault(kind);
    }

    public int Attempts(string kind)
    {
        lock (_lock)
            return _attempts.GetValueOrDefault(kind);
    }

    public IDisposable Keyboard(Func<KeyboardHookData, bool> callback) => Install("keyboard");

    public IDisposable Mouse(Func<MouseHookData, bool> callback) => Install("mouse");

    public IDisposable WinEvent(WinEventCallback callback) => Install("winEvent");

    public TriggerEnvironment ToEnvironment() =>
        new()
        {
            KeyboardHook = Keyboard,
            MouseHook = Mouse,
            WinEventHook = WinEvent,
        };

    Hook Install(string kind)
    {
        lock (_lock)
        {
            _attempts[kind] = _attempts.GetValueOrDefault(kind) + 1;
            _installThreads.Add(Environment.CurrentManagedThreadId);
            if (_failKind == kind)
                throw new AutomationException($"The fake {kind} hook failed to install.");
            _live[kind] = _live.GetValueOrDefault(kind) + 1;
        }
        return new Hook(this, kind);
    }

    void Release(string kind)
    {
        lock (_lock)
            _live[kind]--;
    }

    sealed class Hook(FakeHooks owner, string kind) : IDisposable
    {
        int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
                owner.Release(kind);
        }
    }
}
