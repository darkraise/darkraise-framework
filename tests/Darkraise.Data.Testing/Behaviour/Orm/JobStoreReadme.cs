#if DATA_DRIVER_POSTGRES || DATA_DRIVER_MYSQL || DATA_DRIVER_SQLSERVER
using Darkraise.DependencyInjection;
using Darkraise.Jobs;
using Darkraise.Jobs.Storage;
using Darkraise.Data.Testing.Jobs;
using Darkraise.Jobs.Storage.Database;

namespace Darkraise.Data.Testing.Behaviour.Orm;

// The sample of src/Darkraise/Jobs/Storage/Database/README.md: JobStoreReadmeTests holds the README's first code block
// equal to the lines between the two markers, and the row below runs the sample against the server.
public static class JobStoreReadme
{
    // README:job-store
    public sealed class ReportJob : IJob
    {
        public Task ExecuteAsync(JobContext context, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    public static async Task<JobState> JobStoreSampleAsync(
        Action<DbContextOptionsBuilder<JobStorageContext>> useDatabase, // db.UsePostgres(…), UseMySql(…) or UseSqlServer(…)
        CancellationToken cancellation
    )
    {
        await using var container = new ServiceContainer();
        container
            .AddJobs()
            .UseDatabaseStorage(useDatabase) // a source or a connection string; retries are on
            .AddJob<ReportJob>();

        // Fail fast: a wrong connection or a missing right stops the start-up here, not a worker's first poll.
        var store = (DatabaseJobStorage)container.GetRequiredService<IJobStorage>();
        await store.EnsureCreatedAsync(cancellation); // creates the three tables when none of them exists

        string id = await container.GetRequiredService<IJobClient>().EnqueueAsync<ReportJob>();
        IJobServer server = container.GetRequiredService<IJobServer>();
        await server.StartAsync(cancellation);
        try
        {
            JobRecord? job = await store.GetJobAsync(id, cancellation);
            while (job?.State is not (JobState.Succeeded or JobState.Failed))
            {
                await Task.Delay(100, cancellation);
                job = await store.GetJobAsync(id, cancellation);
            }
            return job.State; // Succeeded
        }
        finally
        {
            await server.StopAsync();
        }
    }

    // README:end

    public static async Task Jobs_readme_sample_runs(DatabaseServer server, CancellationToken cancellation)
    {
        await using var schema = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);

        // Below the 60 seconds the suite gives a row, so that a job that never finishes ends the sample's wait here.
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limit.CancelAfter(TimeSpan.FromSeconds(45));
        JobState state = await JobStoreSampleAsync(db => JobStoreScope.Use(db, schema), limit.Token).ConfigureAwait(false);

        Check.Equal(JobState.Succeeded, state, "the state of the sample's job");
    }
}
#endif
