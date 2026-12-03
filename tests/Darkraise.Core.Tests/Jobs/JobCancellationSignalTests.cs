namespace Darkraise.Tests.Jobs;

using Darkraise.Jobs;

public class JobCancellationSignalTests
{
    [Fact]
    public void TryCancel_ReturnsFalse_WhenJobIsNotRegistered()
    {
        var signal = new JobCancellationSignal();

        Assert.False(signal.TryCancel("missing"));
    }

    [Fact]
    public void TryCancel_CancelsTheRegisteredTokenSource()
    {
        var signal = new JobCancellationSignal();
        using var cts = new CancellationTokenSource();
        signal.Register("j1", cts);

        Assert.True(signal.TryCancel("j1"));
        Assert.True(cts.IsCancellationRequested);
    }

    [Fact]
    public void TryCancel_ReturnsFalse_AfterUnregister()
    {
        var signal = new JobCancellationSignal();
        using var cts = new CancellationTokenSource();
        signal.Register("j1", cts);
        signal.Unregister("j1");

        Assert.False(signal.TryCancel("j1"));
        Assert.False(cts.IsCancellationRequested);
    }

    [Fact]
    public void TryCancel_ReturnsFalse_WhenTokenSourceWasAlreadyDisposed()
    {
        var signal = new JobCancellationSignal();
        var cts = new CancellationTokenSource();
        signal.Register("j1", cts);
        cts.Dispose();

        Assert.False(signal.TryCancel("j1"));
    }

    [Fact]
    public void Register_ReplacesAnEarlierRegistrationForTheSameJob()
    {
        var signal = new JobCancellationSignal();
        using var first = new CancellationTokenSource();
        using var second = new CancellationTokenSource();
        signal.Register("j1", first);
        signal.Register("j1", second);

        Assert.True(signal.TryCancel("j1"));
        Assert.False(first.IsCancellationRequested);
        Assert.True(second.IsCancellationRequested);
    }
}
