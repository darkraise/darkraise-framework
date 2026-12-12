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

    [Fact]
    public void Unregister_with_an_older_source_keeps_the_newer_registration()
    {
        var signal = new JobCancellationSignal();
        using var a = new CancellationTokenSource();
        using var b = new CancellationTokenSource();
        signal.Register("j", a);
        signal.Register("j", b);

        signal.Unregister("j", a);

        Assert.True(signal.TryCancel("j"));
        Assert.True(b.IsCancellationRequested);
        Assert.False(a.IsCancellationRequested);
    }

    [Fact]
    public void Unregister_with_its_own_source_removes_the_registration()
    {
        var signal = new JobCancellationSignal();
        using var a = new CancellationTokenSource();
        signal.Register("j", a);

        signal.Unregister("j", a);

        Assert.False(signal.TryCancel("j"));
        Assert.False(a.IsCancellationRequested);
    }

    [Fact]
    public void The_default_two_argument_Unregister_removes_by_id()
    {
        var signal = new RecordingSignal();
        using var a = new CancellationTokenSource();

        ((IJobCancellationSignal)signal).Unregister("j", a);

        Assert.Equal(new[] { "j" }, signal.Unregistered);
    }

    private sealed class RecordingSignal : IJobCancellationSignal
    {
        public List<string> Unregistered { get; } = [];

        public void Register(string jobId, CancellationTokenSource cancellationTokenSource) { }

        public void Unregister(string jobId) => Unregistered.Add(jobId);

        public bool TryCancel(string jobId) => false;
    }
}
