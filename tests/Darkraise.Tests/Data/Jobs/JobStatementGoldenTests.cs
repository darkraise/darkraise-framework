using System.Text.RegularExpressions;
using Darkraise.Data;
using Darkraise.Jobs;
using Darkraise.Jobs.Storage.Database;
using Darkraise.Tests.Data.Saving.Fakes;

namespace Darkraise.Tests.Data.Jobs;

public sealed partial class JobStatementGoldenTests
{
    // Every string, date and number a test passes carries one of these, so a text holding one wrote a value as a literal.
    private static readonly string[] ValueMarkers = ["zq9", "2031", "7341"];

    private const string Id = "zq9-job";
    private const string Claim = "zq9-claim";
    private const string Server = "zq9-server";
    private static readonly string[] Ids = ["zq9-a", "zq9-b"];
    private static readonly DateTime Now = new(2031, 2, 3, 4, 5, 6, DateTimeKind.Utc);

    private const string UpdateToProcessingClaim =
        "UPDATE \"Jobs\" AS \"t0\" SET \"JobTypeName\" = $1, \"ArgsTypeName\" = $2, \"SerializedArgs\" = $3, "
        + "\"State\" = $4, \"CreatedAt\" = $5, \"ScheduledAt\" = $6, \"StartedAt\" = $7, \"CompletedAt\" = $8, "
        + "\"RetryCount\" = $9, \"MaxRetries\" = $10, \"NextRetryAt\" = $11, \"LastError\" = $12, "
        + "\"LastErrorStackTrace\" = $13, \"ParentJobId\" = $14::character varying, \"RecurringJobId\" = "
        + "$15::character varying, \"ServerName\" = $16, \"TimeoutSeconds\" = $17, \"RetryBaseDelaySeconds\" = "
        + "$18, \"CancellationRequestedAt\" = $19, \"ClaimId\" = $20::character varying, \"HeartbeatAt\" = CASE "
        + "WHEN \"t0\".\"HeartbeatAt\" IS NULL OR COALESCE(\"t0\".\"HeartbeatAt\" < $21, FALSE) THEN $22 ELSE "
        + "\"t0\".\"HeartbeatAt\" END WHERE \"t0\".\"Id\" = $23::character varying AND \"t0\".\"State\" = $24 AND "
        + "\"t0\".\"ClaimId\" = $25::character varying";

    private const string UpdateToProcessingNullClaim =
        "UPDATE \"Jobs\" AS \"t0\" SET \"JobTypeName\" = $1, \"ArgsTypeName\" = $2, \"SerializedArgs\" = $3, "
        + "\"State\" = $4, \"CreatedAt\" = $5, \"ScheduledAt\" = $6, \"StartedAt\" = $7, \"CompletedAt\" = $8, "
        + "\"RetryCount\" = $9, \"MaxRetries\" = $10, \"NextRetryAt\" = $11, \"LastError\" = $12, "
        + "\"LastErrorStackTrace\" = $13, \"ParentJobId\" = $14::character varying, \"RecurringJobId\" = "
        + "$15::character varying, \"ServerName\" = $16, \"TimeoutSeconds\" = $17, \"RetryBaseDelaySeconds\" = "
        + "$18, \"CancellationRequestedAt\" = $19, \"ClaimId\" = $20::character varying, \"HeartbeatAt\" = CASE "
        + "WHEN \"t0\".\"HeartbeatAt\" IS NULL OR COALESCE(\"t0\".\"HeartbeatAt\" < $21, FALSE) THEN $22 ELSE "
        + "\"t0\".\"HeartbeatAt\" END WHERE \"t0\".\"Id\" = $23::character varying AND \"t0\".\"State\" = $24 AND "
        + "\"t0\".\"ClaimId\" IS NULL";

    private const string UpdateToSucceededClaim =
        "UPDATE \"Jobs\" AS \"t0\" SET \"JobTypeName\" = $1, \"ArgsTypeName\" = $2, \"SerializedArgs\" = $3, "
        + "\"State\" = $4, \"CreatedAt\" = $5, \"ScheduledAt\" = $6, \"StartedAt\" = $7, \"CompletedAt\" = $8, "
        + "\"RetryCount\" = $9, \"MaxRetries\" = $10, \"NextRetryAt\" = $11, \"LastError\" = $12, "
        + "\"LastErrorStackTrace\" = $13, \"ParentJobId\" = $14::character varying, \"RecurringJobId\" = "
        + "$15::character varying, \"ServerName\" = $16, \"TimeoutSeconds\" = $17, \"RetryBaseDelaySeconds\" = "
        + "$18, \"CancellationRequestedAt\" = $19, \"ClaimId\" = $20::character varying, \"HeartbeatAt\" = $21 "
        + "WHERE \"t0\".\"Id\" = $22::character varying AND \"t0\".\"State\" = $23 AND \"t0\".\"ClaimId\" = "
        + "$24::character varying";

    private const string UpdateToSucceededNullClaim =
        "UPDATE \"Jobs\" AS \"t0\" SET \"JobTypeName\" = $1, \"ArgsTypeName\" = $2, \"SerializedArgs\" = $3, "
        + "\"State\" = $4, \"CreatedAt\" = $5, \"ScheduledAt\" = $6, \"StartedAt\" = $7, \"CompletedAt\" = $8, "
        + "\"RetryCount\" = $9, \"MaxRetries\" = $10, \"NextRetryAt\" = $11, \"LastError\" = $12, "
        + "\"LastErrorStackTrace\" = $13, \"ParentJobId\" = $14::character varying, \"RecurringJobId\" = "
        + "$15::character varying, \"ServerName\" = $16, \"TimeoutSeconds\" = $17, \"RetryBaseDelaySeconds\" = "
        + "$18, \"CancellationRequestedAt\" = $19, \"ClaimId\" = $20::character varying, \"HeartbeatAt\" = $21 "
        + "WHERE \"t0\".\"Id\" = $22::character varying AND \"t0\".\"State\" = $23 AND \"t0\".\"ClaimId\" IS NULL";

    private const string ClaimText =
        "UPDATE \"Jobs\" AS \"t0\" SET \"State\" = $1, \"StartedAt\" = $2, \"ServerName\" = $3, \"ClaimId\" = "
        + "$4::character varying, \"HeartbeatAt\" = $5 WHERE \"t0\".\"Id\" = $6::character varying AND "
        + "\"t0\".\"State\" = $7 AND \"t0\".\"RetryCount\" = $8";

    private const string Renew =
        "UPDATE \"Jobs\" AS \"t0\" SET \"HeartbeatAt\" = $1 WHERE \"t0\".\"Id\" = $2::character varying AND "
        + "\"t0\".\"State\" = $3 AND \"t0\".\"ClaimId\" = $4::character varying";

    private const string EnqueueScheduled =
        "UPDATE \"Jobs\" AS \"t0\" SET \"State\" = $1 WHERE \"t0\".\"Id\" = $2::character varying AND "
        + "\"t0\".\"State\" = $3 AND \"t0\".\"ScheduledAt\" <= $4";

    private const string UpdateRecurring =
        "UPDATE \"RecurringJobs\" AS \"t0\" SET \"JobTypeName\" = $1, \"ArgsTypeName\" = $2, \"SerializedArgs\" "
        + "= $3, \"CronExpression\" = $4, \"CreatedAt\" = $5, \"LastExecutedAt\" = $6, \"NextExecutionAt\" = $7, "
        + "\"LastJobId\" = $8::character varying, \"LastJobState\" = $9 WHERE \"t0\".\"Id\" = $10::character "
        + "varying";

    private const string AdvanceRecurring =
        "UPDATE \"RecurringJobs\" AS \"t0\" SET \"JobTypeName\" = $1, \"ArgsTypeName\" = $2, \"SerializedArgs\" "
        + "= $3, \"CronExpression\" = $4, \"CreatedAt\" = $5, \"LastExecutedAt\" = $6, \"NextExecutionAt\" = $7, "
        + "\"LastJobId\" = $8::character varying, \"LastJobState\" = $9 WHERE \"t0\".\"Id\" = $10::character "
        + "varying AND \"t0\".\"NextExecutionAt\" = $11";

    private const string AdvanceRecurringNullExpected =
        "UPDATE \"RecurringJobs\" AS \"t0\" SET \"JobTypeName\" = $1, \"ArgsTypeName\" = $2, \"SerializedArgs\" "
        + "= $3, \"CronExpression\" = $4, \"CreatedAt\" = $5, \"LastExecutedAt\" = $6, \"NextExecutionAt\" = $7, "
        + "\"LastJobId\" = $8::character varying, \"LastJobState\" = $9 WHERE \"t0\".\"Id\" = $10::character "
        + "varying AND \"t0\".\"NextExecutionAt\" IS NULL";

    private const string Requeue =
        "UPDATE \"Jobs\" AS \"t0\" SET \"State\" = $1, \"StartedAt\" = $2, \"ServerName\" = $3, "
        + "\"CancellationRequestedAt\" = $4, \"ClaimId\" = $5::character varying, \"HeartbeatAt\" = $6 WHERE "
        + "\"t0\".\"Id\" = $7::character varying AND \"t0\".\"State\" = $8 AND \"t0\".\"ClaimId\" = $9::character "
        + "varying AND COALESCE(\"t0\".\"HeartbeatAt\", \"t0\".\"StartedAt\") <= $10";

    private const string RequeueNullClaim =
        "UPDATE \"Jobs\" AS \"t0\" SET \"State\" = $1, \"StartedAt\" = $2, \"ServerName\" = $3, "
        + "\"CancellationRequestedAt\" = $4, \"ClaimId\" = $5::character varying, \"HeartbeatAt\" = $6 WHERE "
        + "\"t0\".\"Id\" = $7::character varying AND \"t0\".\"State\" = $8 AND \"t0\".\"ClaimId\" IS NULL AND "
        + "COALESCE(\"t0\".\"HeartbeatAt\", \"t0\".\"StartedAt\") <= $9";

    private const string DeletePurgedJobs =
        "DELETE FROM \"Jobs\" AS \"t0\" WHERE \"t0\".\"Id\" = ANY($1::character varying[]) AND (\"t0\".\"State\" "
        + "= $2 AND \"t0\".\"CompletedAt\" < $3 OR \"t0\".\"State\" = $4 AND \"t0\".\"CompletedAt\" < $5 OR "
        + "\"t0\".\"State\" = $6 AND \"t0\".\"CompletedAt\" < $7 OR \"t0\".\"State\" = $8)";

    private const string DeleteHistoryWithoutJob =
        "DELETE FROM \"JobHistory\" AS \"t0\" WHERE \"t0\".\"JobId\" = ANY($1::character varying[]) AND NOT "
        + "EXISTS (SELECT 1 FROM \"Jobs\" AS \"t1\" WHERE \"t1\".\"Id\" = \"t0\".\"JobId\")";

    private static readonly Dictionary<string, (Func<JobStorageContext, CancellationToken, Task<int>> Run, string Text)> Writes =
        new()
        {
            ["update to Processing, claim"] = (
                (db, ct) => JobStatements.UpdateJobAsync(db, Job(JobState.Processing, Claim), JobState.Enqueued, ct),
                UpdateToProcessingClaim
            ),
            ["update to Processing, null claim"] = (
                (db, ct) => JobStatements.UpdateJobAsync(db, Job(JobState.Processing, null), JobState.Enqueued, ct),
                UpdateToProcessingNullClaim
            ),
            ["update to Succeeded, claim"] = (
                (db, ct) => JobStatements.UpdateJobAsync(db, Job(JobState.Succeeded, Claim), JobState.Processing, ct),
                UpdateToSucceededClaim
            ),
            ["update to Succeeded, null claim"] = (
                (db, ct) => JobStatements.UpdateJobAsync(db, Job(JobState.Succeeded, null), JobState.Processing, ct),
                UpdateToSucceededNullClaim
            ),
            ["claim"] = ((db, ct) => JobStatements.ClaimAsync(db, Id, 7341, Now, Server, Claim, ct), ClaimText),
            ["renew, claim"] = ((db, ct) => JobStatements.RenewAsync(db, Id, Claim, Now, ct), Renew),
            ["enqueue scheduled"] = ((db, ct) => JobStatements.EnqueueScheduledAsync(db, Id, Now, ct), EnqueueScheduled),
            ["update recurring"] = ((db, ct) => JobStatements.UpdateRecurringAsync(db, Recurring(), ct), UpdateRecurring),
            ["advance recurring, expected next"] = (
                (db, ct) => JobStatements.AdvanceRecurringAsync(db, Recurring(), Now, ct),
                AdvanceRecurring
            ),
            ["advance recurring, null expected next"] = (
                (db, ct) => JobStatements.AdvanceRecurringAsync(db, Recurring(), null, ct),
                AdvanceRecurringNullExpected
            ),
            ["requeue, claim"] = ((db, ct) => JobStatements.RequeueAsync(db, Id, Claim, Now, ct), Requeue),
            ["requeue, null claim"] = ((db, ct) => JobStatements.RequeueAsync(db, Id, null, Now, ct), RequeueNullClaim),
            ["delete purged jobs"] = (
                (db, ct) => JobStatements.DeletePurgedJobsAsync(db, Ids, Now, Now.AddDays(-1), ct),
                DeletePurgedJobs
            ),
            ["delete history without job"] = (
                (db, ct) => JobStatements.DeleteHistoryWithoutJobAsync(db, Ids, ct),
                DeleteHistoryWithoutJob
            ),
        };

    public static TheoryData<string> WriteNames => [.. Writes.Keys];

    [GeneratedRegex(@"(FROM|USING) \(SELECT")]
    private static partial Regex Keyed();

    [GeneratedRegex(@"ORDER BY .*""t0""\.""Id""( LIMIT \$\d+)?$")]
    private static partial Regex OrderEndsWithId();

    [GeneratedRegex(@" WHERE ""t0""\.""State"" = \$\d+ (AND|ORDER BY) ")]
    private static partial Regex StateFirst();

    private static JobStorageContext Context(ScriptedSource source) =>
        new(new DbContextOptionsBuilder<JobStorageContext>().UseProvider(new ScriptedProvider(source)).Options, "", null);

    private static ScriptStep Affected(long count) => ScriptStep.Rows(new StatementResult(count));

    private static ScriptStep NoRows() => ScriptStep.Rows(new StatementResult(0, []));

    private static JobRow Job(JobState state, string? claimId) =>
        new()
        {
            Id = Id,
            JobTypeName = "zq9-type",
            State = state,
            CreatedAt = Now,
            StartedAt = Now,
            MaxRetries = 7341,
            ServerName = Server,
            ClaimId = claimId,
            HeartbeatAt = Now,
        };

    private static RecurringJobRow Recurring() =>
        new()
        {
            Id = "zq9-recurring",
            JobTypeName = "zq9-type",
            CronExpression = "zq9 * * * *",
            CreatedAt = Now,
            NextExecutionAt = Now,
        };

    [Theory]
    [MemberData(nameof(WriteNames))]
    public async Task Conditional_writes_have_their_pinned_direct_texts(string name)
    {
        (Func<JobStorageContext, CancellationToken, Task<int>> run, string golden) = Writes[name];
        var source = new ScriptedSource(Affected(1));
        await using JobStorageContext context = Context(source);

        Assert.Equal(1, await run(context, TestContext.Current.CancellationToken));

        string text = Assert.Single(Assert.Single(source.Sent));
        Assert.Equal(golden, text);
        Assert.True(
            text.StartsWith("UPDATE \"", StringComparison.Ordinal) || text.StartsWith("DELETE FROM \"", StringComparison.Ordinal)
        );
        Assert.DoesNotMatch(Keyed(), text);
        Assert.All(ValueMarkers, marker => Assert.DoesNotContain(marker, text, StringComparison.Ordinal));
    }

    [Fact]
    public async Task UpdateJob_texts_over_the_servers_transitions_stay_under_the_bound()
    {
        (JobRow Values, JobState Expected)[] transitions = [.. Transitions(full: false), .. Transitions(full: true)];
        var source = new ScriptedSource([.. transitions.Select(_ => Affected(1))]);
        await using JobStorageContext context = Context(source);

        foreach ((JobRow values, JobState expected) in transitions)
        {
            await JobStatements.UpdateJobAsync(context, values, expected, TestContext.Current.CancellationToken);
        }

        int distinct = source.Sent.Select(trip => Assert.Single(trip)).Distinct(StringComparer.Ordinal).Count();
        Assert.True(distinct <= 64, $"UpdateJobAsync wrote {distinct} distinct texts over {transitions.Length} transitions.");
    }

    [Fact]
    public async Task Bounded_reads_order_by_their_index_keys()
    {
        var source = new ScriptedSource(NoRows(), NoRows(), NoRows(), NoRows(), NoRows());
        await using JobStorageContext context = Context(source);
        CancellationToken cancellation = TestContext.Current.CancellationToken;

        await JobStatements.OldestEnqueued(context, 8).ToListAsync(cancellation);
        await JobStatements.DueScheduled(context, Now).Take(1000).ToListAsync(cancellation);
        await JobStatements.ReadyForRetry(context, Now).Take(1000).ToListAsync(cancellation);
        await JobStatements.Abandoned(context, Now).Take(1000).ToListAsync(cancellation);
        await JobStatements.PurgeCandidates(context, Now, Now.AddDays(-1)).Take(1000).ToListAsync(cancellation);

        string[] texts = [.. source.Sent.Select(trip => Assert.Single(trip))];
        Assert.Equal(5, texts.Length);
        Assert.All(
            texts,
            text =>
            {
                Assert.StartsWith("SELECT ", text, StringComparison.Ordinal);
                Assert.Equal(0, text.LastIndexOf("SELECT ", StringComparison.Ordinal));
                Assert.Matches(OrderEndsWithId(), text);
                Assert.All(ValueMarkers, marker => Assert.DoesNotContain(marker, text, StringComparison.Ordinal));
            }
        );
        Assert.All(texts[..4], text => Assert.Matches(StateFirst(), text));
    }

    // One UpdateJobAsync call per transition the Jobs server writes, with the nullable columns that transition sets;
    // a full job also has arguments, a timeout, a retry delay and a recurring job.
    private static IEnumerable<(JobRow Values, JobState Expected)> Transitions(bool full)
    {
        JobRow Start(JobState state, string? claimId)
        {
            JobRow row = Job(state, claimId);
            row.StartedAt = null;
            row.ServerName = null;
            row.HeartbeatAt = null;
            if (full)
            {
                row.ArgsTypeName = "zq9-args";
                row.SerializedArgs = "{\"zq9\":1}";
                row.TimeoutSeconds = 7341;
                row.RetryBaseDelaySeconds = 7341;
                row.RecurringJobId = "zq9-recurring";
            }
            return row;
        }

        JobRow Ran(JobState state)
        {
            JobRow row = Start(state, Claim);
            row.StartedAt = Now;
            row.ServerName = Server;
            return row;
        }

        JobRow succeeded = Ran(JobState.Succeeded);
        succeeded.CompletedAt = Now;
        yield return (succeeded, JobState.Processing);

        JobRow failedWithRetry = Ran(JobState.Failed);
        failedWithRetry.RetryCount = 1;
        failedWithRetry.NextRetryAt = Now;
        failedWithRetry.LastError = "zq9 error";
        failedWithRetry.LastErrorStackTrace = "zq9 stack";
        yield return (failedWithRetry, JobState.Processing);

        JobRow failedForGood = Ran(JobState.Failed);
        failedForGood.CompletedAt = Now;
        failedForGood.LastError = "zq9 error";
        failedForGood.LastErrorStackTrace = "zq9 stack";
        yield return (failedForGood, JobState.Processing);

        yield return (Start(JobState.Enqueued, Claim), JobState.Processing);

        JobRow cancelled = Ran(JobState.Cancelled);
        cancelled.CompletedAt = Now;
        cancelled.CancellationRequestedAt = Now;
        yield return (cancelled, JobState.Processing);

        yield return (Ran(JobState.Deleted), JobState.Processing);

        JobRow due = Start(JobState.Enqueued, null);
        due.ScheduledAt = Now;
        yield return (due, JobState.Scheduled);

        JobRow released = Start(JobState.Enqueued, null);
        released.ParentJobId = "zq9-parent";
        yield return (released, JobState.AwaitingParent);

        JobRow orphaned = Start(JobState.Failed, null);
        orphaned.ParentJobId = "zq9-parent";
        orphaned.CompletedAt = Now;
        orphaned.LastError = "zq9 parent failed";
        yield return (orphaned, JobState.AwaitingParent);

        yield return (Start(JobState.Enqueued, null), JobState.Failed);
    }
}
