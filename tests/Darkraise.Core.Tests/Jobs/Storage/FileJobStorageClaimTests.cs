using System.Text;
using Darkraise.Jobs;
using Darkraise.Jobs.Storage;

namespace Darkraise.Tests.Jobs.Storage;

public class FileJobStorageClaimTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "darkraise_claim_" + Guid.NewGuid().ToString("N")[..8]);
    private readonly ManualClock _clock = new();
    private readonly List<FileJobStorage> _stores = [];

    public void Dispose()
    {
        foreach (var store in _stores)
        {
            store.Dispose();
        }

        try
        {
            Directory.Delete(_directory, true);
        }
        catch { }

        GC.SuppressFinalize(this);
    }

    private DateTime Now => _clock.GetUtcNow().UtcDateTime;

    private string JobsPath => Path.Combine(_directory, "jobs.json");

    private FileJobStorage Open()
    {
        var store = new FileJobStorage(new FileStorageOptions { Directory = _directory }, null, _clock);
        _stores.Add(store);
        return store;
    }

    private static JobRecord Job(string id, DateTime createdAt, JobState state = JobState.Enqueued) =>
        new()
        {
            Id = id,
            JobTypeName = "TestJob, TestAssembly",
            State = state,
            CreatedAt = createdAt,
            MaxRetries = 3,
        };

    private async Task<JobRecord> EnqueueAndFetchAsync(FileJobStorage store, string id)
    {
        await store.CreateJobAsync(Job(id, Now));
        var fetched = await store.FetchNextJobAsync("server");
        Assert.NotNull(fetched);
        Assert.Equal(id, fetched.Id);
        return fetched;
    }

    [Fact]
    public async Task Fetch_sets_a_new_claim_and_heartbeat()
    {
        var store = Open();
        await store.CreateJobAsync(Job("first", Now));
        await store.CreateJobAsync(Job("second", Now.AddTicks(1)));
        var t = Now;

        var first = await store.FetchNextJobAsync("server");
        var second = await store.FetchNextJobAsync("server");

        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.NotNull(first.ClaimId);
        Assert.NotNull(second.ClaimId);
        Assert.NotEqual(first.ClaimId, second.ClaimId);
        foreach (var fetched in new[] { first, second })
        {
            Assert.Equal(t, fetched.HeartbeatAt);
            Assert.Equal(t, fetched.StartedAt);
            var stored = await store.GetJobAsync(fetched.Id);
            Assert.NotNull(stored);
            Assert.Equal(fetched.ClaimId, stored.ClaimId);
            Assert.Equal(t, stored.HeartbeatAt);
            Assert.Equal(t, stored.StartedAt);
        }
    }

    [Fact]
    public async Task An_update_under_a_stale_claim_is_refused()
    {
        var store = Open();
        var copyA = await EnqueueAndFetchAsync(store, "job");
        var requeued = await store.RequeueAbandonedJobsAsync(Now);
        Assert.Equal("job", Assert.Single(requeued).Id);
        var copyB = await Open().FetchNextJobAsync("other");
        Assert.NotNull(copyB);

        copyA.State = JobState.Succeeded;
        copyA.CompletedAt = Now;
        var applied = await Open().UpdateJobAsync(copyA, JobState.Processing);

        Assert.False(applied);
        var stored = await store.GetJobAsync("job");
        Assert.NotNull(stored);
        Assert.Equal(JobState.Processing, stored.State);
        Assert.Equal(copyB.ClaimId, stored.ClaimId);
        Assert.NotEqual(copyA.ClaimId, stored.ClaimId);
    }

    [Fact]
    public async Task An_update_out_of_Processing_clears_the_claim()
    {
        var store = Open();
        var fetched = await EnqueueAndFetchAsync(store, "job");
        Assert.NotNull(fetched.ClaimId);

        fetched.State = JobState.Succeeded;
        fetched.CompletedAt = Now;
        var applied = await store.UpdateJobAsync(fetched, JobState.Processing);

        Assert.True(applied);
        var stored = await store.GetJobAsync("job");
        Assert.NotNull(stored);
        Assert.Equal(JobState.Succeeded, stored.State);
        Assert.Null(stored.ClaimId);
        Assert.Null(stored.HeartbeatAt);
        Assert.Null(fetched.ClaimId);
        Assert.Null(fetched.HeartbeatAt);
    }

    [Fact]
    public async Task An_update_that_stays_Processing_keeps_the_later_heartbeat()
    {
        var store = Open();
        var t = Now;
        var fetched = await EnqueueAndFetchAsync(store, "job");
        var fresh = await store.GetJobAsync("job");
        Assert.NotNull(fresh);
        Assert.True(await store.RenewClaimAsync(fresh, t.AddSeconds(10)));

        fetched.CancellationRequestedAt = t;
        var applied = await store.UpdateJobAsync(fetched, JobState.Processing);

        Assert.True(applied);
        var stored = await store.GetJobAsync("job");
        Assert.NotNull(stored);
        Assert.Equal(t.AddSeconds(10), stored.HeartbeatAt);
        Assert.Equal(t, stored.CancellationRequestedAt);
        Assert.Equal(fetched.ClaimId, stored.ClaimId);
        Assert.Equal(t.AddSeconds(10), fetched.HeartbeatAt);
    }

    [Fact]
    public async Task Renew_writes_only_the_heartbeat()
    {
        var store = Open();
        var t = Now;
        var fetched = await EnqueueAndFetchAsync(store, "job");
        var fresh = await Open().GetJobAsync("job");
        Assert.NotNull(fresh);
        fresh.CancellationRequestedAt = t;
        Assert.True(await Open().UpdateJobAsync(fresh, JobState.Processing));

        var renewed = await store.RenewClaimAsync(fetched, t.AddSeconds(5));

        Assert.True(renewed);
        Assert.Equal(t.AddSeconds(5), fetched.HeartbeatAt);
        var stored = await store.GetJobAsync("job");
        Assert.NotNull(stored);
        Assert.Equal(t.AddSeconds(5), stored.HeartbeatAt);
        Assert.Equal(t, stored.CancellationRequestedAt);
        Assert.Equal(JobState.Processing, stored.State);
    }

    [Theory]
    [InlineData("requeued")]
    [InlineData("requeued and fetched again")]
    [InlineData("deleted")]
    [InlineData("updated to Deleted")]
    public async Task Renew_returns_false_once_the_claim_is_gone(string change)
    {
        var store = Open();
        var t = Now;
        var fetched = await EnqueueAndFetchAsync(store, "job");
        var other = Open();
        switch (change)
        {
            case "requeued":
                Assert.Single(await other.RequeueAbandonedJobsAsync(t));
                break;
            case "requeued and fetched again":
                Assert.Single(await other.RequeueAbandonedJobsAsync(t));
                Assert.NotNull(await other.FetchNextJobAsync("other"));
                break;
            case "deleted":
                await other.DeleteJobAsync("job");
                break;
            case "updated to Deleted":
                var fresh = await other.GetJobAsync("job");
                Assert.NotNull(fresh);
                fresh.State = JobState.Deleted;
                Assert.True(await other.UpdateJobAsync(fresh, JobState.Processing));
                break;
        }
        var before = await File.ReadAllBytesAsync(JobsPath);

        var renewed = await store.RenewClaimAsync(fetched, t.AddSeconds(5));

        Assert.False(renewed);
        Assert.Equal(before, await File.ReadAllBytesAsync(JobsPath));
    }

    [Fact]
    public async Task Requeue_takes_jobs_at_or_before_the_threshold()
    {
        var store = Open();
        var t = Now;
        JobRecord Processing(string id, DateTime heartbeat)
        {
            var job = Job(id, t.AddHours(-2), JobState.Processing);
            job.StartedAt = t.AddHours(-1);
            job.ServerName = "server";
            job.CancellationRequestedAt = t.AddMinutes(-30);
            job.ClaimId = "claim-" + id;
            job.HeartbeatAt = heartbeat;
            return job;
        }
        await store.CreateJobAsync(Processing("before", t.AddSeconds(-1)));
        await store.CreateJobAsync(Processing("at", t));
        await store.CreateJobAsync(Processing("after", t.AddSeconds(1)));

        var requeued = await store.RequeueAbandonedJobsAsync(t);

        Assert.Equal(new[] { "at", "before" }, requeued.Select(job => job.Id).Order().ToArray());
        foreach (var id in new[] { "before", "at" })
        {
            var stored = await store.GetJobAsync(id);
            Assert.NotNull(stored);
            Assert.Equal(JobState.Enqueued, stored.State);
            Assert.Null(stored.StartedAt);
            Assert.Null(stored.ServerName);
            Assert.Null(stored.CancellationRequestedAt);
            Assert.Null(stored.ClaimId);
            Assert.Null(stored.HeartbeatAt);
        }
        var kept = await store.GetJobAsync("after");
        Assert.NotNull(kept);
        Assert.Equal(JobState.Processing, kept.State);
        Assert.Equal(t.AddHours(-1), kept.StartedAt);
        Assert.Equal("server", kept.ServerName);
        Assert.Equal(t.AddMinutes(-30), kept.CancellationRequestedAt);
        Assert.Equal("claim-after", kept.ClaimId);
        Assert.Equal(t.AddSeconds(1), kept.HeartbeatAt);
    }

    [Fact]
    public async Task A_file_written_before_the_claim_loads_and_requeues_by_StartedAt()
    {
        var t = Now;
        Directory.CreateDirectory(_directory);
        var startedAt = t.AddHours(-1).ToString("O");
        var json = $$"""
            [
              {
                "id": "old",
                "jobTypeName": "TestJob, TestAssembly",
                "state": 2,
                "createdAt": "{{startedAt}}",
                "startedAt": "{{startedAt}}",
                "serverName": "old-server",
                "maxRetries": 3
              }
            ]
            """;
        await File.WriteAllTextAsync(JobsPath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        var store = Open();

        var loaded = await store.GetJobAsync("old");
        var requeued = await store.RequeueAbandonedJobsAsync(t);

        Assert.NotNull(loaded);
        Assert.Equal(JobState.Processing, loaded.State);
        Assert.Equal(t.AddHours(-1), loaded.StartedAt);
        Assert.Null(loaded.ClaimId);
        Assert.Null(loaded.HeartbeatAt);
        Assert.Equal("old", Assert.Single(requeued).Id);
        var stored = await store.GetJobAsync("old");
        Assert.NotNull(stored);
        Assert.Equal(JobState.Enqueued, stored.State);
        Assert.Null(stored.StartedAt);
    }

    [Fact]
    public async Task A_renewal_racing_a_requeue_ends_in_one_of_two_states()
    {
        var renewing = Open();
        var sweeping = Open();
        var t = Now;
        for (var repetition = 0; repetition < 200; repetition++)
        {
            var id = "job-" + repetition;
            var fetched = await EnqueueAndFetchAsync(renewing, id);
            using var barrier = new Barrier(2);

            var renewal = Task.Run(async () =>
            {
                Assert.True(barrier.SignalAndWait(TimeSpan.FromSeconds(10)));
                return await renewing.RenewClaimAsync(fetched, t.AddHours(2));
            });
            var requeue = Task.Run(async () =>
            {
                Assert.True(barrier.SignalAndWait(TimeSpan.FromSeconds(10)));
                return await sweeping.RequeueAbandonedJobsAsync(t.AddHours(1));
            });
            await Task.WhenAll(renewal, requeue);

            var renewed = await renewal;
            var stored = await sweeping.GetJobAsync(id);
            Assert.NotNull(stored);
            if (renewed)
            {
                Assert.Equal(JobState.Processing, stored.State);
                Assert.Equal(t.AddHours(2), stored.HeartbeatAt);
                Assert.Empty(await requeue);
            }
            else
            {
                Assert.Equal(JobState.Enqueued, stored.State);
                Assert.Equal(id, Assert.Single(await requeue).Id);
            }
            await renewing.DeleteJobAsync(id);
        }
    }
}
