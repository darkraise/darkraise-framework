using Darkraise.Jobs.Storage;
using Darkraise.Logging;

namespace Darkraise.Jobs;

internal static class JobContinuations
{
    /// <summary>
    /// Fails every continuation still awaiting <paramref name="parentJobId"/>, and below each of them every continuation
    /// still awaiting it, since a parent that can no longer succeed leaves its whole chain waiting forever. A continuation
    /// whose update the store refuses has left <see cref="JobState.AwaitingParent"/> meanwhile; it and its own
    /// continuations are left alone.
    /// </summary>
    public static async Task FailChainAsync(
        IJobStorage storage,
        string parentJobId,
        string? serverName,
        ISimpleLogger? logger,
        DateTime now,
        CancellationToken cancellationToken = default
    )
    {
        var parents = new Queue<string>();
        parents.Enqueue(parentJobId);

        while (parents.TryDequeue(out var parentId))
        {
            var continuations = await storage.GetContinuationsAsync(parentId, cancellationToken);
            foreach (var continuation in continuations)
            {
                var reason = $"Parent job '{parentId}' permanently failed";
                continuation.State = JobState.Failed;
                continuation.CompletedAt = now;
                continuation.LastError = reason;
                if (!await storage.UpdateJobAsync(continuation, JobState.AwaitingParent, cancellationToken))
                    continue;

                await storage.AddHistoryEntryAsync(
                    continuation.Id,
                    new JobHistoryEntry
                    {
                        State = JobState.Failed,
                        Timestamp = now,
                        ServerName = serverName,
                        Reason = reason,
                    },
                    cancellationToken
                );

                logger?.Warning($"Continuation job {continuation.Id} failed because parent '{parentId}' permanently failed");
                parents.Enqueue(continuation.Id);
            }
        }
    }
}
