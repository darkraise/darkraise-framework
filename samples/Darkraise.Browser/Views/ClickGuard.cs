using Darkraise.Browser.Platform;

namespace Darkraise.Browser.Views;

/// <summary>
/// Whether a click may agree to something that a page can bring up at any moment. One that comes just as it appears was meant for
/// what stood there before, and so was a key that is held down: it counts once the thing has stood there unchanged for half a
/// second, no button and no key that answers is down, and no click has come for it in that time.
/// </summary>
internal sealed class ClickGuard(TimeProvider clock, IBrowserHost host) : IDisposable
{
    private static readonly TimeSpan Settled = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan NextLook = TimeSpan.FromMilliseconds(100);

    private object? _shown;
    private ITimer? _timer;
    private int _round;

    private bool _isOpen;

    /// <summary>Gets whether a click that has come counts. One that does not starts the time again: more may follow it.</summary>
    public bool Takes()
    {
        if (!_isOpen && _shown is not null)
            LookIn(Settled);
        return _isOpen;
    }

    /// <summary>Says what stands there now; null for nothing. Another thing starts the time again.</summary>
    public void Show(object? shown)
    {
        if (Equals(shown, _shown))
            return;
        _shown = shown;
        _isOpen = false;
        _round++;
        if (shown is null)
            Stop();
        else
            LookIn(Settled);
    }

    public void Dispose() => Show(null);

    private void Stop()
    {
        _timer?.Dispose();
        _timer = null;
    }

    private void LookIn(TimeSpan time)
    {
        int round = _round;
        Stop();
        _timer = clock.CreateTimer(_ => host.Post(() => Look(round)), null, time, Timeout.InfiniteTimeSpan);
    }

    private void Look(int round)
    {
        if (round != _round)
            return;
        if (host.IsInputDown)
        {
            LookIn(NextLook);
            return;
        }
        _isOpen = true;
        Stop();
    }
}
