using System.Globalization;
using System.Runtime.ExceptionServices;

namespace Darkraise.Assets.Sweep;

internal enum SweepOutcome
{
    Ok,
    Failed,
    Crashed,
    Hung,
}

internal sealed record SweepItem(string Format, string Path);

internal sealed record SweepResult(SweepItem Item, SweepOutcome Outcome, string Reason);

internal enum ReceiveStatus
{
    Line,
    Exited,
    TimedOut,
}

/// <summary>One worker: request lines go in, reply lines come out. Disposing it ends the worker.</summary>
internal interface IWorkerChannel : IDisposable
{
    void Send(string request);

    /// <summary>
    /// Waits for the next reply. <paramref name="text"/> is the reply for <see cref="ReceiveStatus.Line"/> and what is
    /// known of the exit for <see cref="ReceiveStatus.Exited"/>.
    /// </summary>
    ReceiveStatus Receive(TimeSpan timeout, out string text);
}

/// <summary>Runs files through workers, replacing a worker that hangs, exits or answers out of protocol.</summary>
internal sealed class Sweeper(Func<IWorkerChannel> start, TimeSpan timeout, int workers)
{
    /// <summary>Checks every item and returns one result per item, in the items' order.</summary>
    /// <param name="items">The files to check.</param>
    /// <param name="progress">Told the number of files finished so far, from whichever thread finished one.</param>
    public IReadOnlyList<SweepResult> Run(IReadOnlyList<SweepItem> items, Action<int>? progress = null)
    {
        var results = new SweepResult[items.Count];
        int next = -1;
        int done = 0;
        Exception? failure = null;

        void Work()
        {
            IWorkerChannel? channel = null;
            try
            {
                while (Volatile.Read(ref failure) is null && Interlocked.Increment(ref next) is var index && index < items.Count)
                {
                    channel ??= start();
                    (SweepOutcome outcome, string reason, bool replace) = Check(channel, items[index]);
                    results[index] = new SweepResult(items[index], outcome, reason);
                    if (replace)
                    {
                        channel.Dispose();
                        channel = null;
                    }

                    progress?.Invoke(Interlocked.Increment(ref done));
                }
            }
            catch (Exception exception)
            {
                Interlocked.CompareExchange(ref failure, exception, null);
            }
            finally
            {
                channel?.Dispose();
            }
        }

        // Threads of their own: each one spends its life blocked on a worker's reply. This thread is one of them.
        int others = Math.Max(0, Math.Min(workers, items.Count) - 1);
        Thread[] threads = [.. Enumerable.Range(0, others).Select(_ => new Thread(Work))];
        foreach (Thread thread in threads)
            thread.Start();
        Work();
        foreach (Thread thread in threads)
            thread.Join();

        if (failure is not null)
            ExceptionDispatchInfo.Capture(failure).Throw();
        return results;
    }

    private (SweepOutcome Outcome, string Reason, bool Replace) Check(IWorkerChannel channel, SweepItem item)
    {
        channel.Send(Worker.Request(item.Format, item.Path));
        switch (channel.Receive(timeout, out string text))
        {
            case ReceiveStatus.TimedOut:
                return (
                    SweepOutcome.Hung,
                    string.Create(CultureInfo.InvariantCulture, $"no answer in {timeout.TotalSeconds:0.###} s"),
                    true
                );
            case ReceiveStatus.Exited:
                return (SweepOutcome.Crashed, $"worker exited: {text}", true);
            default:
                string[] fields = text.Split('\t', 2);
                return (fields[0], fields.Length) switch
                {
                    (Worker.Ok, 1) => (SweepOutcome.Ok, "", false),
                    (Worker.Failed, 2) => (SweepOutcome.Failed, fields[1], false),
                    (Worker.Crashed, 2) => (SweepOutcome.Crashed, fields[1], false),
                    // Whatever wrote this line, the replies after it can no longer be paired with their requests.
                    _ => (SweepOutcome.Crashed, $"unexpected reply '{text}'", true),
                };
        }
    }
}
