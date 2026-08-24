using Darkraise.DependencyInjection;

namespace Darkraise.Tests.DependencyInjection;

public class ServiceContainerLifetimeTests
{
    private interface IDep;

    private sealed class Dep(List<string> log) : IDep, IDisposable
    {
        public void Dispose() => log.Add("dep");
    }

    private sealed class Dependent(IDep dep, List<string> log) : IDisposable
    {
        public IDep Dep { get; } = dep;

        public void Dispose() => log.Add("dependent");
    }

    private sealed class Tracked : IDisposable
    {
        public bool Disposed { get; private set; }

        public void Dispose() => Disposed = true;
    }

    private sealed class CountingDisposable : IDisposable
    {
        public int DisposeCount { get; private set; }

        public void Dispose() => DisposeCount++;
    }

    private sealed class Cyclic(Cyclic other)
    {
        public Cyclic Other { get; } = other;
    }

    private sealed class NeedsDep(IDep dep)
    {
        public IDep Dep { get; } = dep;
    }

    [Fact]
    public void Singleton_ResolvedThroughAScope_DoesNotCaptureThatScope()
    {
        var container = new ServiceContainer();
        container.AddScoped<Tracked, Tracked>();
        container.AddSingleton<IDep>(_ => new Dep([]));

        Tracked scopedInstance;
        using (var scope = container.CreateScope())
        {
            scopedInstance = scope.Resolver.GetRequiredService<Tracked>();
            scope.Resolver.GetRequiredService<IDep>();
        }

        Assert.True(scopedInstance.Disposed);

        // The singleton was built from the root, so it outlives the scope that first asked.
        Assert.NotNull(container.GetRequiredService<IDep>());
    }

    [Fact]
    public void Dispose_RunsInReverseCreationOrder()
    {
        var log = new List<string>();

        var container = new ServiceContainer();
        container.AddSingleton<List<string>>(log);
        container.AddSingleton<IDep>(r => new Dep(r.GetRequiredService<List<string>>()));
        container.AddSingleton<Dependent>(r => new Dependent(r.GetRequiredService<IDep>(), r.GetRequiredService<List<string>>()));

        container.GetRequiredService<Dependent>();
        container.Dispose();

        // Dependent was created after Dep, so it must be disposed before it.
        Assert.Equal(["dependent", "dep"], log);
    }

    [Fact]
    public void RegisterInstance_IsDisposedWithTheContainer()
    {
        var container = new ServiceContainer();
        var instance = new Tracked();
        container.AddSingleton(instance);

        container.Dispose();

        Assert.True(instance.Disposed);
    }

    [Fact]
    public void SameInstanceUnderTwoServiceTypes_IsDisposedOnce()
    {
        var container = new ServiceContainer();
        var instance = new CountingDisposable();
        container.AddSingleton(instance);
        container.AddSingleton<IDisposable>(instance);

        container.Dispose();

        Assert.Equal(1, instance.DisposeCount);
    }

    [Fact]
    public void FactoryThatResolvesItself_ReportsACycleInsteadOfOverflowing()
    {
        var container = new ServiceContainer();
        container.AddSingleton<IDep>(r => r.GetRequiredService<IDep>());

        var ex = Assert.Throws<InvalidOperationException>(() => container.GetRequiredService<IDep>());
        Assert.Contains("Circular dependency", ex.Message);
    }

    [Fact]
    public void ConstructorCycle_IsReported()
    {
        var container = new ServiceContainer();
        container.AddTransient<Cyclic, Cyclic>();

        var ex = Assert.Throws<InvalidOperationException>(() => container.GetRequiredService<Cyclic>());
        Assert.Contains("Circular dependency", ex.Message);
    }

    [Fact]
    public async Task ParallelResolution_DoesNotReportPhantomCycles()
    {
        var container = new ServiceContainer();
        container.AddSingleton<IDep>(_ => new Dep([]));
        container.AddTransient<NeedsDep, NeedsDep>();

        var tasks = Enumerable.Range(0, 64).Select(_ => Task.Run(() => container.GetRequiredService<NeedsDep>())).ToArray();

        var results = await Task.WhenAll(tasks);

        Assert.All(results, Assert.NotNull);
    }
}
