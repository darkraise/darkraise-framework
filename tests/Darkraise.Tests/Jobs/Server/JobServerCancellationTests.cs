using Darkraise.DependencyInjection;
using Darkraise.Jobs;

namespace Darkraise.Tests.Jobs.Server;

public class ServerCancellableJob : IJob
{
    public Task ExecuteAsync(JobContext context, CancellationToken cancellationToken = default) =>
        Task.Delay(TimeSpan.FromSeconds(30), cancellationToken);
}

public class JobServerCancellationTests : IDisposable
{
    private readonly string _testDir = Path.Combine(
        Path.GetTempPath(),
        "darkraise_srvcancel_" + Guid.NewGuid().ToString("N")[..8]
    );

    public void Dispose()
    {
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
    public async Task AJobRunningOnTheServerIsCancellableThroughTheResolvedSignal()
    {
        var container = new ServiceContainer();
        container.Register(typeof(ServerCancellableJob), typeof(ServerCancellableJob), ServiceLifetime.Scoped);
        container
            .AddJobs(o => o.PollingInterval = TimeSpan.FromMilliseconds(50))
            .ConfigureFileStorage(fs => fs.Directory = _testDir);

        var client = container.GetRequiredService<IJobClient>();
        var signal = container.GetRequiredService<IJobCancellationSignal>();
        var server = container.GetRequiredService<IJobServer>();
        var storage = container.GetRequiredService<Darkraise.Jobs.Storage.IJobStorage>();

        await server.StartAsync();
        try
        {
            var jobId = await client.EnqueueAsync<ServerCancellableJob>();

            // Poll until the worker has picked the job up and the executor has registered it.
            var cancelled = false;
            for (var attempt = 0; attempt < 200 && !cancelled; attempt++)
            {
                cancelled = signal.TryCancel(jobId);
                if (!cancelled)
                    await Task.Delay(25);
            }

            Assert.True(cancelled, "The executor never registered the running job with the signal.");

            JobRecord? stored = null;
            for (var attempt = 0; attempt < 200; attempt++)
            {
                stored = await storage.GetJobAsync(jobId);
                if (stored?.State == JobState.Cancelled)
                    break;
                await Task.Delay(25);
            }

            Assert.Equal(JobState.Cancelled, stored!.State);
        }
        finally
        {
            await server.StopAsync();
        }
    }
}
