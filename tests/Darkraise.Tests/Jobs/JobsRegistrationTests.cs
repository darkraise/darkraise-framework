using Darkraise.DependencyInjection;
using Darkraise.Jobs;
using Darkraise.Jobs.Client;
using Darkraise.Jobs.Server;
using Darkraise.Jobs.Storage;

namespace Darkraise.Tests.Jobs;

// Registration test jobs
public class RegTestJob : IJob
{
    public Task ExecuteAsync(JobContext context, CancellationToken cancellationToken = default) => Task.CompletedTask;
}

public class RegTestArgs
{
    public int Value { get; set; }
}

public class RegTypedJob : IJob<RegTestArgs>
{
    public Task ExecuteAsync(JobContext context, CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task ExecuteAsync(RegTestArgs args, JobContext context, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;
}

public class JobsRegistrationTests : IDisposable
{
    private readonly string _testDir;

    public JobsRegistrationTests()
    {
        _testDir = Path.Combine(Path.GetTempPath(), "darkraise_reg_test_" + Guid.NewGuid().ToString("N")[..8]);
    }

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
    public void AddJobs_RegistersAllCoreServices()
    {
        var container = new ServiceContainer();
        container.AddJobs(opts => opts.WorkerCount = 2).ConfigureFileStorage(fs => fs.Directory = _testDir);

        Assert.True(container.IsRegistered(typeof(JobsOptions)));
        Assert.True(container.IsRegistered(typeof(IJobStorage)));
        Assert.True(container.IsRegistered(typeof(IJobClient)));
        Assert.True(container.IsRegistered(typeof(IJobMonitor)));
        Assert.True(container.IsRegistered(typeof(IJobServer)));
    }

    [Fact]
    public void AddJobs_ResolvesOptions()
    {
        var container = new ServiceContainer();
        container
            .AddJobs(opts =>
            {
                opts.WorkerCount = 8;
                opts.PollingInterval = TimeSpan.FromSeconds(10);
            })
            .ConfigureFileStorage(fs => fs.Directory = _testDir);

        var options = container.GetRequiredService<JobsOptions>();
        Assert.Equal(8, options.WorkerCount);
        Assert.Equal(TimeSpan.FromSeconds(10), options.PollingInterval);
    }

    [Fact]
    public void AddJobs_ResolvesStorage()
    {
        var container = new ServiceContainer();
        container.AddJobs().ConfigureFileStorage(fs => fs.Directory = _testDir);

        var storage = container.GetRequiredService<IJobStorage>();
        Assert.NotNull(storage);
        Assert.IsType<FileJobStorage>(storage);
    }

    [Fact]
    public void AddJobs_ResolvesClient()
    {
        var container = new ServiceContainer();
        container.AddJobs().ConfigureFileStorage(fs => fs.Directory = _testDir);

        var client = container.GetRequiredService<IJobClient>();
        Assert.NotNull(client);
        Assert.IsType<JobClient>(client);
    }

    [Fact]
    public void AddJobs_ResolvesMonitor()
    {
        var container = new ServiceContainer();
        container.AddJobs().ConfigureFileStorage(fs => fs.Directory = _testDir);

        var monitor = container.GetRequiredService<IJobMonitor>();
        Assert.NotNull(monitor);
        Assert.IsType<JobMonitor>(monitor);
    }

    [Fact]
    public void AddJobs_ResolvesServer()
    {
        var container = new ServiceContainer();
        container.AddJobs().ConfigureFileStorage(fs => fs.Directory = _testDir);

        var server = container.GetRequiredService<IJobServer>();
        Assert.NotNull(server);
        Assert.IsType<JobServer>(server);
    }

    [Fact]
    public void AddJobs_RegistersCancellationSignalAsSingleton()
    {
        var container = new ServiceContainer();
        container.AddJobs().ConfigureFileStorage(fs => fs.Directory = _testDir);

        var first = container.GetRequiredService<IJobCancellationSignal>();
        var second = container.GetRequiredService<IJobCancellationSignal>();

        Assert.True(container.IsRegistered(typeof(IJobCancellationSignal)));
        Assert.IsType<JobCancellationSignal>(first);
        Assert.Same(first, second);
    }

    [Fact]
    public void AddJob_RegistersJobType()
    {
        var container = new ServiceContainer();
        container.AddJobs().ConfigureFileStorage(fs => fs.Directory = _testDir).AddJob<RegTestJob>();

        Assert.True(container.IsRegistered(typeof(RegTestJob)));
    }

    [Fact]
    public void AddJob_RegistersPlainAndTypedJobTypes()
    {
        var container = new ServiceContainer();
        container
            .AddJobs()
            .ConfigureFileStorage(fs => fs.Directory = _testDir)
            .AddJob<RegTestJob>()
            .AddJob<RegTypedJob, RegTestArgs>();

        Assert.True(container.IsRegistered(typeof(RegTestJob)));
        Assert.True(container.IsRegistered(typeof(RegTypedJob)));
    }

    [Fact]
    public async Task Server_StartAndStop()
    {
        var container = new ServiceContainer();
        container.AddJobs(opts => opts.WorkerCount = 1).ConfigureFileStorage(fs => fs.Directory = _testDir);

        var server = container.GetRequiredService<IJobServer>();
        Assert.False(server.IsRunning);

        await server.StartAsync();
        Assert.True(server.IsRunning);

        await server.StopAsync();
        Assert.False(server.IsRunning);
    }

    [Fact]
    public void CustomOptions_Applied()
    {
        var container = new ServiceContainer();
        container
            .AddJobs(opts =>
            {
                opts.WorkerCount = 16;
                opts.MaxRetries = 10;
                opts.RetryBaseDelay = TimeSpan.FromMinutes(1);
                opts.ServerName = "test-server";
            })
            .ConfigureFileStorage(fs => fs.Directory = _testDir);

        var options = container.GetRequiredService<JobsOptions>();
        Assert.Equal(16, options.WorkerCount);
        Assert.Equal(10, options.MaxRetries);
        Assert.Equal(TimeSpan.FromMinutes(1), options.RetryBaseDelay);
        Assert.Equal("test-server", options.ServerName);
    }

    [Fact]
    public void UseStorage_CustomStorage()
    {
        var customStorage = new FileJobStorage(new FileStorageOptions { Directory = _testDir });
        var container = new ServiceContainer();
        container.AddJobs().UseStorage(customStorage);

        var resolved = container.GetRequiredService<IJobStorage>();
        Assert.Same(customStorage, resolved);
    }
}
