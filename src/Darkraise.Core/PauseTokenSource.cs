namespace Darkraise;

public class PauseTokenSource
{
    internal static readonly Task completedTask = Task.FromResult(false);

    private readonly object locker = new();

    private bool paused;

    private SynchronizationContext? pauseResponseContext;
    private TaskCompletionSource<bool>? pauseResponseTcs;

    private SynchronizationContext? resumeRequestContext;
    private TaskCompletionSource<bool>? resumeRequestTcs;

    public PauseToken Token => new(this);

    public bool IsPaused
    {
        get
        {
            lock (locker)
            {
                return paused;
            }
        }
    }

    // resume
    public void Resume()
    {
        TaskCompletionSource<bool>? resumeRequestTcs = null;
        SynchronizationContext? resumeRequestContext = null;

        lock (locker)
        {
            resumeRequestTcs = this.resumeRequestTcs;
            resumeRequestContext = this.resumeRequestContext;

            this.resumeRequestTcs = null;
            this.resumeRequestContext = null;

            if (!paused)
            {
                return;
            }

            paused = false;
        }

        if (resumeRequestTcs != null)
        {
            Reply(() => resumeRequestTcs.TrySetResult(true), resumeRequestContext!);
        }
    }

    // pause with feedback
    public Task PauseAsync()
    {
        Task? responseTask = null;

        lock (locker)
        {
            if (paused)
            {
                return pauseResponseTcs!.Task;
            }

            paused = true;

            pauseResponseContext = SynchronizationContext.Current;
            pauseResponseTcs = new TaskCompletionSource<bool>();
            responseTask = pauseResponseTcs.Task;

            resumeRequestTcs = null;
            resumeRequestContext = null;
        }

        return responseTask;
    }

    // wait while paused
    internal Task WaitForResumeAsync()
    {
        Task resumeTask = completedTask;
        TaskCompletionSource<bool>? pauseResponseTcs = null;
        SynchronizationContext? pauseResponseContext = null;

        lock (locker)
        {
            if (!paused)
            {
                return completedTask;
            }

            resumeRequestContext = SynchronizationContext.Current;
            resumeRequestTcs = new TaskCompletionSource<bool>();
            resumeTask = resumeRequestTcs.Task;

            pauseResponseTcs = this.pauseResponseTcs;
            pauseResponseContext = this.pauseResponseContext;

            this.pauseResponseTcs = null;
            this.pauseResponseContext = null;
        }

        if (pauseResponseTcs != null)
        {
            Reply(() => pauseResponseTcs.TrySetResult(true), pauseResponseContext!);
        }

        return resumeTask;
    }

    // reply helper
    private static void Reply(Action action, SynchronizationContext context)
    {
        // avoid deadlocks
        if (context == null)
        {
             ThreadPool.QueueUserWorkItem(
                (a) =>
                {
                    if (a != null)
                    {
                        ((Action)a)();
                    }
                },
                action
            );
        }
        else
        {
            context.Post(
                (a) =>
                {
                    if (a != null)
                    {
                        ((Action)a)();
                    }
                },
                action
            );
        }
    }
}
