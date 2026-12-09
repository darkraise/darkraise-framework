using Darkraise.Data;
using Darkraise.Logging;

namespace Darkraise.Jobs.Storage.Database;

/// <content>The claim: <see cref="FetchNextJobAsync"/>.</content>
public sealed partial class DatabaseJobStorage
{
    // A candidate read after a lost race returns this many jobs, and this many such reads follow the first, which
    // returns one: a call ends after 1 + 4 * 8 = 33 lost races.
    private const int CandidatesAfterALostRace = 8;
    private const int ReadsAfterALostRace = 4;

    /// <summary>
    /// Claims the oldest enqueued job (by creation time, then by id) for <paramref name="serverName"/>: the job becomes
    /// <see cref="JobState.Processing"/> with a new claim id, and its start time and heartbeat are the current instant.
    /// Of several callers that read the same job only one claims it; the others try the next jobs.
    /// </summary>
    /// <param name="serverName">The server claiming the job.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>
    /// The claimed job as read, with the values this call wrote; null when no job is enqueued, or when other callers
    /// claimed every job this call tried (33 at most), so that a null under contention means the queue is moving and
    /// the caller polls again.
    /// </returns>
    /// <remarks>
    /// A claim whose outcome is unknown, because the connection broke after it was sent, is not sent again: the
    /// exception propagates, and a job the server did claim is re-enqueued by
    /// <see cref="IJobStorage.RequeueAbandonedJobsAsync"/> once its heartbeat is old enough.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="serverName"/> is null.</exception>
    public async Task<JobRecord?> FetchNextJobAsync(string serverName, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(serverName);
        await EnterAsync(cancellationToken).ConfigureAwait(false);
        JobStorageContext db = CreateContext();
        await using (db.ConfigureAwait(false))
        {
            int lost = 0;
            for (int read = 0; read <= ReadsAfterALostRace; read++)
            {
                List<JobRow> candidates = await JobStatements
                    .OldestEnqueued(db, read == 0 ? 1 : CandidatesAfterALostRace)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);
                if (candidates.Count == 0)
                    return null;

                foreach (JobRow candidate in candidates)
                {
                    DateTime now = StoreValues.ToStored(_timeProvider.GetUtcNow().UtcDateTime);
                    string claimId = Guid.NewGuid().ToString("N");
                    // The retry count read with the candidate is part of the condition: a job that failed and was
                    // enqueued again since the read has other values than the candidate, and its claim loses.
                    int claimed = await JobStatements
                        .ClaimAsync(db, candidate.Id, candidate.RetryCount, now, serverName, claimId, cancellationToken)
                        .ConfigureAwait(false);
                    if (claimed == 0)
                    {
                        lost++;
                        continue;
                    }

                    // No second read: one that failed here would leave the job claimed by nobody until the sweep. The
                    // claim wrote these five values and nothing else, so the candidate with them is the stored row.
                    candidate.State = JobState.Processing;
                    candidate.StartedAt = now;
                    candidate.ServerName = serverName;
                    candidate.ClaimId = claimId;
                    candidate.HeartbeatAt = now;
                    return RowMapping.ToRecord(candidate);
                }
            }

            _logger?.Debug($"A claim call gave up after {lost} lost races");
            return null;
        }
    }
}
