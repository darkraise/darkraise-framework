using System;
using System.Threading;
using System.Threading.Tasks;

namespace Darkraise;

public sealed class InterruptionTokenSource : IDisposable
{
    private readonly object _resetLock = new();
    private CancellationTokenSource _cancellationTokenSource;

    public CancellationTokenSource CancellationTokenSource
    {
        get
        {
            lock (_resetLock)
            {
                return _cancellationTokenSource;
            }
        }
    }

    public PauseTokenSource PauseTokenSource { get; }

    public InterruptionTokenSource()
    {
        _cancellationTokenSource = new CancellationTokenSource();
        PauseTokenSource = new PauseTokenSource();
    }

    public CancellationToken CancellationToken
    {
        get
        {
            lock (_resetLock)
            {
                return _cancellationTokenSource.Token;
            }
        }
    }

    public InterruptionToken Token
    {
        get
        {
            lock (_resetLock)
            {
                return new(_cancellationTokenSource, PauseTokenSource);
            }
        }
    }

    public bool IsCancellationRequested
    {
        get
        {
            lock (_resetLock)
            {
                return _cancellationTokenSource.IsCancellationRequested;
            }
        }
    }

    public bool IsPaused => PauseTokenSource.IsPaused;

    public void Cancel()
    {
        lock (_resetLock)
        {
            _cancellationTokenSource.Cancel();
        }
    }

    public Task PauseAsync()
    {
        return PauseTokenSource.PauseAsync();
    }

    public void Resume()
    {
        PauseTokenSource.Resume();
    }

    public void Reset()
    {
        lock (_resetLock)
        {
            if (_cancellationTokenSource.IsCancellationRequested)
            {
                _cancellationTokenSource.Dispose();
                _cancellationTokenSource = new CancellationTokenSource();
            }
        }
    }

    public void Dispose()
    {
        lock (_resetLock)
        {
            _cancellationTokenSource.Dispose();
        }
    }
}
