#if DATA_DRIVER_POSTGRES
using Darkraise.Data.Testing.Behaviour.Orm;
using Darkraise.Data.Testing.Jobs;
using static Darkraise.Data.Testing.Jobs.JobStoreChecks;

namespace Darkraise.Data.Testing.Behaviour.Postgres;

// The purge's transactions on PostgreSQL (job storage spec §3.5, A11): this row stays PostgreSQL's (PostgresOnlyRows).
public static class JobStorePurgeIsolation
{
    public static async Task Jobs_a_purge_batch_is_one_read_committed_transaction(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using JobStoreScope scope = await JobStoreScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await JobStorePurge.SeedOldAsync(scope, 1500, cancellation).ConfigureAwait(false);
        int sent = scope.CommandTexts.Count;
        int logged = scope.StoreLog.Count;

        int purged = await scope
            .Store.PurgeJobsAsync(JobStorePurge.CompletedBefore, JobStorePurge.FailedBefore, cancellation)
            .ConfigureAwait(false);

        Check.Equal(1500, purged, "the jobs the purge returned");
        // A read of at most 1,000 ids before each batch and one that finds none, all outside the transactions.
        Check.Equal("R[JH]R[JH]R", JobStorePurge.Commands(scope, sent), "the commands of the purge");
        Check.Equal("", Logged(scope, logged), "the lines the store logged");
        Check.Equal(
            0L,
            await JobStorePurge.CountAsync(scope, "Jobs", cancellation).ConfigureAwait(false),
            "the jobs after the purge"
        );
        Check.Equal(
            0L,
            await JobStorePurge.CountAsync(scope, "JobHistory", cancellation).ConfigureAwait(false),
            "the history after"
        );
    }
}
#endif
