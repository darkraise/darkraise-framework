using System.Globalization;
using Darkraise.Jobs;

namespace Darkraise.Data.Testing.Jobs;

/// <summary>
/// What the job store's behaviour rows share: a job or a recurring job as text, a scalar read, and the commands and log
/// lines of a call.
/// </summary>
internal static class JobStoreChecks
{
#if DATA_DRIVER_POSTGRES || DATA_DRIVER_MYSQL || DATA_DRIVER_SQLSERVER
    internal static async Task<long> ScalarAsync(
        Darkraise.Data.Drivers.DatabaseConnection connection,
        string sql,
        CancellationToken cancellation
    )
    {
        Darkraise.Data.Drivers.RowReader reader = await connection
            .CreateCommand(sql)
            .ExecuteReaderAsync(cancellation)
            .ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            Check.True(await reader.ReadAsync(cancellation).ConfigureAwait(false), "a scalar read returns a row");
            return reader.GetInt64(0);
        }
    }

    // Takes the lock of one row of `table` on `holder`, inside the caller's transaction, and returns the count of rows
    // locked.
    internal static Task<long> LockRowAsync(
        JobStoreScope scope,
        Darkraise.Data.Drivers.DatabaseConnection holder,
        string table,
        string id,
        CancellationToken cancellation
    ) =>
        ScalarAsync(
            holder,
            scope.Server.Ddl(
                $"SELECT count(*) FROM (SELECT 1 FROM \"{table}\" WHERE \"Id\" = '{id}' FOR UPDATE) AS held",
                $"SELECT count(*) FROM `{table}` WHERE `Id` = '{id}' FOR UPDATE",
                $"SELECT count(*) FROM [{table}] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = '{id}'"
            ),
            cancellation
        );

    // A query counting the sessions that wait on a lock `holder` holds. MySQL shows lock waits only to a user with
    // PROCESS, but a user sees its own sessions in PROCESSLIST: a session of the scope's database other than the watcher
    // still running an UPDATE or a DELETE while `holder` sits idle in its transaction is the one waiting on its lock.
    // With `queued`, PostgreSQL's count takes a session that waits behind one the holder blocks too: the second writer of
    // a row queues behind the first, not behind the holder.
    internal static async Task<string> LockWaitersQueryAsync(
        JobStoreScope scope,
        Darkraise.Data.Drivers.DatabaseConnection holder,
        CancellationToken cancellation,
        bool queued = false
    )
    {
        if (scope.Server.By(postgres: false, mysql: false, sqlserver: true))
        {
            string session = (await ScalarAsync(holder, "SELECT @@SPID", cancellation).ConfigureAwait(false)).ToString(
                CultureInfo.InvariantCulture
            );
            string blocked = $"SELECT session_id FROM sys.dm_exec_requests WHERE blocking_session_id = {session}";
            return $"SELECT count(*) FROM sys.dm_exec_requests WHERE blocking_session_id = {session}"
                + (queued ? $" OR blocking_session_id IN ({blocked})" : "");
        }
        if (scope.Server.By(postgres: false, mysql: true, sqlserver: false))
            return $"SELECT count(*) FROM information_schema.PROCESSLIST WHERE DB = '{scope.Home}' AND COMMAND <> 'Sleep' "
                + "AND ID <> CONNECTION_ID() AND (INFO LIKE 'UPDATE %' OR INFO LIKE 'DELETE %')";
        string pid = (await ScalarAsync(holder, "SELECT pg_backend_pid()::int8", cancellation).ConfigureAwait(false)).ToString(
            CultureInfo.InvariantCulture
        );
        return queued
            ? "SELECT count(*) FROM pg_stat_activity AS a WHERE a.wait_event_type = 'Lock' AND ("
                + pid
                + " = ANY(pg_blocking_pids(a.pid)) OR EXISTS (SELECT 1 FROM pg_stat_activity AS b WHERE "
                + "b.wait_event_type = 'Lock' AND "
                + pid
                + " = ANY(pg_blocking_pids(b.pid)) AND b.pid = ANY(pg_blocking_pids(a.pid))))"
            : "SELECT count(*) FROM pg_stat_activity AS a WHERE a.wait_event_type = 'Lock' AND "
                + pid
                + " = ANY(pg_blocking_pids(a.pid))";
    }
#endif

    // Every column of a job, the claim and the heartbeat included, so that two jobs compare as text; a long text is
    // its length.
    internal static string Describe(JobRecord job) =>
        string.Join(
            '|',
            job.Id,
            job.JobTypeName,
            job.ArgsTypeName,
            job.SerializedArgs,
            job.State,
            Ticks(job.CreatedAt),
            Ticks(job.ScheduledAt),
            Ticks(job.StartedAt),
            Ticks(job.CompletedAt),
            job.RetryCount.ToString(CultureInfo.InvariantCulture),
            job.MaxRetries.ToString(CultureInfo.InvariantCulture),
            Ticks(job.NextRetryAt),
            Text(job.LastError),
            Text(job.LastErrorStackTrace),
            job.ParentJobId,
            job.RecurringJobId,
            job.ServerName,
            job.TimeoutSeconds?.ToString(CultureInfo.InvariantCulture),
            job.RetryBaseDelaySeconds?.ToString(CultureInfo.InvariantCulture),
            Ticks(job.CancellationRequestedAt),
            job.ClaimId,
            Ticks(job.HeartbeatAt)
        );

    // Every column of a recurring job, a time as the instant the store keeps.
    internal static string Describe(RecurringJobRecord recurring) =>
        string.Join(
            '|',
            recurring.Id,
            recurring.JobTypeName,
            recurring.ArgsTypeName,
            recurring.SerializedArgs,
            recurring.CronExpression,
            Ticks(recurring.CreatedAt),
            Ticks(recurring.LastExecutedAt),
            Ticks(recurring.NextExecutionAt),
            recurring.LastJobId,
            recurring.LastJobState?.ToString()
        );

#if DATA_DRIVER_POSTGRES || DATA_DRIVER_MYSQL || DATA_DRIVER_SQLSERVER
    // The commands a store sent from index `from` on: R for a read, C for a conditional update, ? for anything else.
    internal static string Shape(JobStoreScope scope, int from) =>
        string.Concat(
            scope
                .CommandTexts.Skip(from)
                .Select(text =>
                    text.StartsWith("SELECT ", StringComparison.Ordinal) ? "R"
                    : text.StartsWith("UPDATE ", StringComparison.Ordinal) ? "C"
                    : "?"
                )
        );

    // The lines the stores logged from index `from` on.
    internal static string Logged(JobStoreScope scope, int from) =>
        string.Join('|', scope.StoreLog.Skip(from).Select(line => $"{line.Level}: {line.Message}"));
#endif

    private static string? Text(string? text) =>
        text is { Length: > 64 } ? string.Create(CultureInfo.InvariantCulture, $"[{text.Length} characters]") : text;

    internal static string? Ticks(DateTime? time) =>
        time is { } value ? $"{value.Ticks.ToString(CultureInfo.InvariantCulture)}{value.Kind}" : null;
}
