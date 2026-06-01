using System;
using System.Threading;
using System.Threading.Tasks;

namespace Darkraise.Helpers;

public static class TaskHelper
{
    private static readonly TaskFactory _taskFactory = new(
        CancellationToken.None,
        TaskCreationOptions.None,
        TaskContinuationOptions.None,
        TaskScheduler.Default
    );

    public static void RunSync(Func<Task> func)
    {
        _taskFactory.StartNew(func).Unwrap().GetAwaiter().GetResult();
    }

    public static TResult RunSync<TResult>(Func<Task<TResult>> func)
    {
        return _taskFactory.StartNew(func).Unwrap().GetAwaiter().GetResult();
    }
}
