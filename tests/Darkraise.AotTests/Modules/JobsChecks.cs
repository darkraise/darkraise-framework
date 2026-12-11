using System.Text.Json;
using System.Text.Json.Serialization;
using Darkraise.DependencyInjection;
using Darkraise.Jobs;

namespace Darkraise.AotTests.Modules;

internal sealed class ListedJobArgs
{
    public string Name { get; set; } = "";

    public int Count { get; set; }
}

internal sealed class UnlistedJobArgs
{
    public string Name { get; set; } = "";
}

[JsonSerializable(typeof(ListedJobArgs))]
internal sealed partial class JobsChecksContext : JsonSerializerContext;

internal static class JobsChecks
{
    internal static void Register(List<Check> checks)
    {
        checks.Add(new("Jobs", "Typed job runs over FileJobStorage with its arguments", TypedJobRuns));
        checks.Add(new("Jobs", "Unlisted arguments type follows the runtime", Unlisted));
    }

    internal sealed class Received
    {
        public TaskCompletionSource<ListedJobArgs> Args { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    internal sealed class ListedJob(Received received) : IJob<ListedJobArgs>
    {
        public Task ExecuteAsync(JobContext context, CancellationToken cancellationToken = default) =>
            Task.FromException(new InvalidOperationException("the untyped overload ran"));

        public Task ExecuteAsync(ListedJobArgs args, JobContext context, CancellationToken cancellationToken = default)
        {
            received.Args.TrySetResult(args);
            return Task.CompletedTask;
        }
    }

    internal sealed class UnlistedJob : IJob<UnlistedJobArgs>
    {
        public Task ExecuteAsync(JobContext context, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task ExecuteAsync(UnlistedJobArgs args, JobContext context, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private static void TypedJobRuns(CheckContext context)
    {
        string directory = context.CreateTempDirectory();
        var received = new Received();
        var container = new ServiceContainer();
        container.AddSingleton(received);
        container
            .AddJobs(o =>
            {
                o.PollingInterval = TimeSpan.FromMilliseconds(50);
                o.TypeInfoResolver = JobsChecksContext.Default;
            })
            .ConfigureFileStorage(f => f.Directory = directory)
            .AddJob<ListedJob, ListedJobArgs>();

        var sent = new ListedJobArgs { Name = "native", Count = 3 };
        container.GetRequiredService<IJobClient>().EnqueueAsync<ListedJob, ListedJobArgs>(sent).GetAwaiter().GetResult();

        var server = container.GetRequiredService<IJobServer>();
        server.StartAsync().GetAwaiter().GetResult();
        try
        {
            var got = received.Args.Task.WaitAsync(TimeSpan.FromSeconds(30)).GetAwaiter().GetResult();
            context.Require(
                got.Name == sent.Name && got.Count == sent.Count,
                $"received ({got.Name}, {got.Count}), expected ({sent.Name}, {sent.Count})"
            );
        }
        finally
        {
            server.StopAsync().GetAwaiter().GetResult();
        }
    }

    private static void Unlisted(CheckContext context)
    {
        string directory = context.CreateTempDirectory();
        var container = new ServiceContainer();
        container
            .AddJobs(o => o.TypeInfoResolver = JobsChecksContext.Default)
            .ConfigureFileStorage(f => f.Directory = directory)
            .AddJob<UnlistedJob, UnlistedJobArgs>();
        var client = container.GetRequiredService<IJobClient>();
        var args = new UnlistedJobArgs { Name = "unlisted" };

        if (JsonSerializer.IsReflectionEnabledByDefault)
        {
            string id = client.EnqueueAsync<UnlistedJob, UnlistedJobArgs>(args).GetAwaiter().GetResult();
            context.Require(!string.IsNullOrEmpty(id), "enqueue returned no job id");
            return;
        }

        try
        {
            client.EnqueueAsync<UnlistedJob, UnlistedJobArgs>(args).GetAwaiter().GetResult();
            context.Require(false, "an unlisted arguments type did not throw");
        }
        catch (NotSupportedException ex)
        {
            context.Require(
                ex.Message.Contains(nameof(UnlistedJobArgs), StringComparison.Ordinal),
                $"message lacks the type: {ex.Message}"
            );
        }
    }
}
