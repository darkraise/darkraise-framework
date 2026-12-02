using Darkraise.DependencyInjection;
using Darkraise.Jobs;

namespace Darkraise.Tests.Jobs;

public sealed class JobRegistryTests
{
    public sealed class PlainJob : IJob
    {
        public Task ExecuteAsync(JobContext context, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    public sealed class TypedArgs
    {
        public int N { get; set; }
    }

    public sealed class OtherArgs;

    public sealed class GenericArgs<T>
    {
        public T? Value { get; set; }
    }

    public sealed class TypedJob : IJob<TypedArgs>
    {
        public Task ExecuteAsync(JobContext context, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task ExecuteAsync(TypedArgs args, JobContext context, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    public sealed class GenericJob : IJob<GenericArgs<int>>
    {
        public Task ExecuteAsync(JobContext context, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task ExecuteAsync(GenericArgs<int> args, JobContext context, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    public sealed class MultiJob : IJob<TypedArgs>, IJob<OtherArgs>
    {
        public Task ExecuteAsync(JobContext context, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task ExecuteAsync(TypedArgs args, JobContext context, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task ExecuteAsync(OtherArgs args, JobContext context, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    public sealed class OtherPlainJob : IJob
    {
        public Task ExecuteAsync(JobContext context, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private static string ShortName(Type type) => $"{type.FullName}, {type.Assembly.GetName().Name}";

    [Fact]
    public void Second_type_with_the_same_stored_name_throws_and_keeps_the_first()
    {
        var registry = new JobRegistry();
        registry.Add<PlainJob>();
        var impostor = new JobRegistryEntry(
            typeof(OtherPlainJob),
            ShortName(typeof(PlainJob)) + ", Version=2.0.0.0, Culture=neutral, PublicKeyToken=null",
            null,
            static (job, _, _, context, ct) => job.ExecuteAsync(context, ct)
        );

        var ex = Assert.Throws<InvalidOperationException>(() => registry.Add(impostor));

        Assert.Contains(typeof(OtherPlainJob).AssemblyQualifiedName!, ex.Message);
        Assert.Contains(typeof(PlainJob).AssemblyQualifiedName!, ex.Message);
        Assert.False(registry.Contains(typeof(OtherPlainJob)));
        Assert.True(registry.TryGet(ShortName(typeof(PlainJob)), out var entry));
        Assert.Equal(typeof(PlainJob), entry.JobType);
    }

    [Fact]
    public void Normalize_strips_version_culture_and_token_everywhere()
    {
        Assert.Equal("A.Job, Asm", JobRegistry.Normalize("A.Job, Asm, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null"));
        Assert.Equal(
            "A.Args`1[[System.Int32, System.Private.CoreLib]], Asm",
            JobRegistry.Normalize(
                "A.Args`1[[System.Int32, System.Private.CoreLib, Version=10.0.0.0, Culture=neutral, "
                    + "PublicKeyToken=7cec85d7bea7798e]], Asm, Version=2.0.0.0, Culture=neutral, PublicKeyToken=null"
            )
        );
    }

    [Fact]
    public void Registered_job_is_found_by_current_and_legacy_names()
    {
        var container = new ServiceContainer();
        container.AddJobs().AddJob<PlainJob>();
        var registry = container.GetRequiredService<JobRegistry>();

        Assert.True(registry.TryGet(ShortName(typeof(PlainJob)), out var entry));
        Assert.Equal(typeof(PlainJob), entry.JobType);
        Assert.True(
            registry.TryGet(
                ShortName(typeof(PlainJob)) + ", Version=9.9.9.9, Culture=neutral, PublicKeyToken=null",
                out var legacy
            )
        );
        Assert.Same(entry, legacy);
        Assert.False(registry.TryGet(ShortName(typeof(TypedJob)), out _));
    }

    [Fact]
    public void Generic_arguments_are_found_by_their_stored_name()
    {
        var container = new ServiceContainer();
        container.AddJobs().AddJob<GenericJob, GenericArgs<int>>();
        var registry = container.GetRequiredService<JobRegistry>();

        Assert.True(registry.TryGet(ShortName(typeof(GenericJob)), out var entry));
        Assert.Equal(ShortName(typeof(GenericArgs<int>)), entry.ArgsStoredName);
    }

    [Fact]
    public void AddJob_on_a_typed_job_throws()
    {
        var builder = new ServiceContainer().AddJobs();

        var ex = Assert.Throws<InvalidOperationException>(() => builder.AddJob<TypedJob>());

        Assert.Equal($"{typeof(TypedJob).FullName} implements IJob<TArgs>; register it with AddJob<TJob, TArgs>()", ex.Message);
    }

    [Fact]
    public void Same_job_twice_is_a_no_op_and_other_args_throw()
    {
        var container = new ServiceContainer();
        var builder = container.AddJobs();
        builder.AddJob<TypedJob, TypedArgs>();
        builder.AddJob<TypedJob, TypedArgs>();
        var registry = container.GetRequiredService<JobRegistry>();

        Assert.True(registry.Contains(typeof(TypedJob)));
        Assert.True(registry.TryGet(ShortName(typeof(TypedJob)), out var entry));
        Assert.Equal(ShortName(typeof(TypedArgs)), entry.ArgsStoredName);

        builder.AddJob<MultiJob, TypedArgs>();
        var ex = Assert.Throws<InvalidOperationException>(() => builder.AddJob<MultiJob, OtherArgs>());
        Assert.Equal(
            $"Job type {typeof(MultiJob).FullName} is already registered with arguments {typeof(TypedArgs).FullName}; "
                + $"cannot register {typeof(OtherArgs).FullName}",
            ex.Message
        );
    }

    [Fact]
    public void Second_AddJobs_keeps_earlier_jobs()
    {
        var container = new ServiceContainer();
        container.AddJobs().AddJob<PlainJob>();
        container.AddJobs().AddJob<TypedJob, TypedArgs>();
        var registry = container.GetRequiredService<JobRegistry>();

        Assert.True(registry.TryGet(ShortName(typeof(PlainJob)), out _));
        Assert.True(registry.TryGet(ShortName(typeof(TypedJob)), out _));
    }
}
