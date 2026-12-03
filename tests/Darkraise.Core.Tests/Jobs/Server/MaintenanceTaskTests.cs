using Darkraise.Jobs;
using Darkraise.Jobs.Server;
using Darkraise.Jobs.Storage;

namespace Darkraise.Tests.Jobs.Server;

public class MaintenanceTaskTests : IDisposable
{
    private readonly string _testDir = Path.Combine(Path.GetTempPath(), "darkraise_maint_" + Guid.NewGuid().ToString("N")[..8]);
    private readonly FileJobStorage _storage;

    public MaintenanceTaskTests()
    {
        _storage = new FileJobStorage(new FileStorageOptions { Directory = _testDir });
    }

    public void Dispose()
    {
        _storage.Dispose();
        if (Directory.Exists(_testDir))
        {
            try
            {
                Directory.Delete(_testDir, true);
            }
            catch { }
        }
        GC.SuppressFinalize(this);
    }

    [Fact]
    public void AbandonedJobSweepInterval_DefaultsToOneMinute()
    {
        // The sweep used to ride on the hourly purge, so a crash could leave a job claimed for
        // up to two hours. Recovery latency is now bounded by this interval alone.
        Assert.Equal(TimeSpan.FromMinutes(1), new JobsOptions().AbandonedJobSweepInterval);
    }

    [Fact]
    public async Task SweepAbandonedJobsAsync_ReEnqueuesAJobStuckInProcessing()
    {
        var options = new JobsOptions { AbandonedJobTimeout = TimeSpan.FromSeconds(1) };
        var task = new MaintenanceTask(_storage, options, null);
        var job = new JobRecord
        {
            Id = "abandoned",
            JobTypeName = "T",
            State = JobState.Processing,
            CreatedAt = DateTime.UtcNow.AddMinutes(-10),
            StartedAt = DateTime.UtcNow.AddMinutes(-10),
            ServerName = "dead-server",
        };
        await _storage.CreateJobAsync(job);

        await task.SweepAbandonedJobsAsync(DateTime.UtcNow, CancellationToken.None);

        var stored = await _storage.GetJobAsync("abandoned");
        Assert.Equal(JobState.Enqueued, stored!.State);
        Assert.Null(stored.StartedAt);
        Assert.Null(stored.ServerName);
    }

    [Fact]
    public async Task SweepAbandonedJobsAsync_LeavesARecentlyStartedJobAlone()
    {
        var options = new JobsOptions { AbandonedJobTimeout = TimeSpan.FromHours(1) };
        var task = new MaintenanceTask(_storage, options, null);
        var job = new JobRecord
        {
            Id = "healthy",
            JobTypeName = "T",
            State = JobState.Processing,
            CreatedAt = DateTime.UtcNow,
            StartedAt = DateTime.UtcNow,
            ServerName = "live-server",
        };
        await _storage.CreateJobAsync(job);

        await task.SweepAbandonedJobsAsync(DateTime.UtcNow, CancellationToken.None);

        var stored = await _storage.GetJobAsync("healthy");
        Assert.Equal(JobState.Processing, stored!.State);
    }

    [Fact]
    public async Task SweepAbandonedJobsAsync_ClearsTheCancellationMarkerWhenItReclaimsAJob()
    {
        // A job whose cancellation was requested, and whose server then died, must not be
        // re-enqueued still carrying the request: it would run to completion elsewhere and be
        // recorded Succeeded, after CancelAsync had already returned true to the caller.
        // Reclaiming it means the cancellation never took effect, so the marker goes with it.
        var options = new JobsOptions { AbandonedJobTimeout = TimeSpan.FromSeconds(1) };
        var task = new MaintenanceTask(_storage, options, null);
        var job = new JobRecord
        {
            Id = "abandoned-cancelling",
            JobTypeName = "T",
            State = JobState.Processing,
            CreatedAt = DateTime.UtcNow.AddMinutes(-10),
            StartedAt = DateTime.UtcNow.AddMinutes(-10),
            ServerName = "dead-server",
            CancellationRequestedAt = DateTime.UtcNow.AddMinutes(-9),
        };
        await _storage.CreateJobAsync(job);

        await task.SweepAbandonedJobsAsync(DateTime.UtcNow, CancellationToken.None);

        var stored = await _storage.GetJobAsync("abandoned-cancelling");
        Assert.Equal(JobState.Enqueued, stored!.State);
        Assert.Null(stored.CancellationRequestedAt);
    }
}
