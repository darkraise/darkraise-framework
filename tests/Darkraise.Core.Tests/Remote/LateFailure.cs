namespace Darkraise.Tests.Remote;

// An exception that comes when nobody waits for it any more, from a callback that a cancelled connect has left behind say. One
// that no code looks at ends up in TaskScheduler.UnobservedTaskException, where many applications end their process.
internal static class LateFailure
{
    // `abandon` starts something, gives up on it and then lets it fail with the exception it is given.
    public static async Task IsObservedAsync(Func<Exception, Task> abandon)
    {
        var late = new InvalidOperationException("late");
        int seen = 0;
        EventHandler<UnobservedTaskExceptionEventArgs> handler = (_, unobserved) =>
        {
            // Those of other tests come here too.
            if (unobserved.Exception.InnerExceptions.Any(e => ComesFrom(e, late)))
            {
                Interlocked.Increment(ref seen);
            }
        };
        TaskScheduler.UnobservedTaskException += handler;
        try
        {
            await abandon(late);
            for (int i = 0; i < 100; i++)
            {
                await Task.Yield();
            }

            // The finalizer of the task that holds the exception is what reports it. The task is young, so the old generation,
            // which holds what all the other tests have made, is left alone.
            GC.Collect(1);
            GC.WaitForPendingFinalizers();
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= handler;
        }

        Assert.Equal(0, seen);
    }

    private static bool ComesFrom(Exception? error, Exception cause) =>
        error is not null && (ReferenceEquals(error, cause) || ComesFrom(error.InnerException, cause));
}
