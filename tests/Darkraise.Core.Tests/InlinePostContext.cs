namespace Darkraise.Tests;

internal sealed class InlinePostContext : SynchronizationContext
{
    private int _posts;

    public int Posts => Volatile.Read(ref _posts);

    public override void Post(SendOrPostCallback d, object? state)
    {
        Interlocked.Increment(ref _posts);
        d(state);
    }

    public override void Send(SendOrPostCallback d, object? state) => throw new NotSupportedException();

    public override SynchronizationContext CreateCopy() => this;

    public static IDisposable Install(out InlinePostContext context)
    {
        var previous = Current;
        var installed = new InlinePostContext();
        SetSynchronizationContext(installed);
        context = installed;
        return new Restore(previous);
    }

    // Makes the call on a thread that has a context, lets what it waits for happen on another one, and tells how much of the
    // call came back to the context. A call that waits for nothing would say nothing, so it fails.
    public static async Task<int> PostsOfAsync(Func<Task> call, Action release)
    {
        InlinePostContext context;
        Task pending;
        using (Install(out context))
            pending = call();

        Assert.False(pending.IsCompleted);
        release();
        await pending.WaitAsync(TimeSpan.FromSeconds(30));
        return context.Posts;
    }

    private sealed class Restore(SynchronizationContext? previous) : IDisposable
    {
        public void Dispose() => SetSynchronizationContext(previous);
    }
}
