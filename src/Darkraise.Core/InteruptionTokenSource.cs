using System;
using System.Threading;
using System.Threading.Tasks;

namespace Darkraise;

public sealed class InteruptionTokenSource : IDisposable
{
    public CancellationTokenSource CancellationTokenSource { get; private set; }
    public PauseTokenSource PauseTokenSource { get; }

    public InteruptionTokenSource()
    {
        CancellationTokenSource = new CancellationTokenSource();
        PauseTokenSource = new PauseTokenSource();
    }

    public CancellationToken CancellationToken => CancellationTokenSource.Token;
    public InterruptionToken Token => new(CancellationTokenSource, PauseTokenSource);

    public bool IsCancellationRequested => CancellationTokenSource.IsCancellationRequested;
    public bool IsPaused => PauseTokenSource.IsPaused;

    public void Cancel()
    {
        CancellationTokenSource.Cancel();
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
        if (IsCancellationRequested)
        {
            CancellationTokenSource.Dispose();
            CancellationTokenSource = new CancellationTokenSource();
        }
    }

    public void Dispose()
    {
        CancellationTokenSource.Dispose();
    }
}
