using System.Globalization;
using Darkraise.Jobs;

namespace Darkraise.Data.Testing.Jobs;

/// <summary>
/// What the job store's behaviour rows share: a job or a recurring job as text, a scalar read, and the commands and log
/// lines of a call.
/// </summary>
internal static class JobStoreChecks
{
#if DATA_DRIVER_POSTGRES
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

#if DATA_DRIVER_POSTGRES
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
