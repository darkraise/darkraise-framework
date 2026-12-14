using Darkraise.DependencyInjection;

namespace Darkraise.Tests.DependencyInjection;

public class ServiceScopeConcurrencyTests
{
    private sealed class Second;

    private sealed class First(Second? second)
    {
        public Second? Second { get; } = second;
    }

    private sealed class Counted;

    private sealed class Left(Right right)
    {
        public Right Right { get; } = right;
    }

    private sealed class Right(Left left)
    {
        public Left Left { get; } = left;
    }

    private sealed class Flaky;

    private sealed class Tracked : IDisposable
    {
        public bool IsDisposed { get; private set; }

        public void Dispose() => IsDisposed = true;
    }

    [Fact]
    public void A_scoped_factory_can_wait_for_another_thread_that_resolves_a_second_scoped_service()
    {
        using var container = new ServiceContainer();
        bool? waited = null;
        container.AddScoped<Second, Second>();
        container.AddScoped(resolver =>
        {
            var other = Task.Run(() => resolver.GetRequiredService<Second>());
            waited = other.Wait(TimeSpan.FromSeconds(10));
            return new First(waited == true ? other.Result : null);
        });
        using var scope = container.CreateScope();

        var first = scope.Resolver.GetRequiredService<First>();

        Assert.True(waited);
        Assert.Same(scope.Resolver.GetRequiredService<Second>(), first.Second);
    }

    [Fact]
    public void Sixteen_threads_resolving_one_scoped_service_get_one_instance()
    {
        using var container = new ServiceContainer();
        var created = 0;
        container.AddScoped(_ =>
        {
            Interlocked.Increment(ref created);
            return new Counted();
        });
        using var scope = container.CreateScope();
        using var gate = new ManualResetEventSlim();
        var results = new Counted?[16];
        var threads = new Thread[results.Length];
        for (var i = 0; i < threads.Length; i++)
        {
            var index = i;
            threads[i] = new Thread(() =>
            {
                if (gate.Wait(TimeSpan.FromSeconds(10)))
                    results[index] = scope.Resolver.GetRequiredService<Counted>();
            });
            threads[i].Start();
        }

        gate.Set();
        foreach (var thread in threads)
            Assert.True(thread.Join(TimeSpan.FromSeconds(10)));

        Assert.NotNull(results[0]);
        Assert.All(results, result => Assert.Same(results[0], result));
        Assert.Equal(1, created);
    }

    [Fact]
    public void A_scoped_cycle_on_one_thread_is_reported()
    {
        using var container = new ServiceContainer();
        container.AddScoped<Left, Left>();
        container.AddScoped<Right, Right>();
        using var scope = container.CreateScope();

        var error = Assert.Throws<InvalidOperationException>(() => scope.Resolver.GetRequiredService<Left>());

        Assert.Contains("Circular dependency detected", error.Message);
    }

    [Fact]
    public void A_scoped_factory_that_throws_caches_nothing()
    {
        using var container = new ServiceContainer();
        var calls = 0;
        container.AddScoped(_ => ++calls == 1 ? throw new InvalidOperationException("first") : new Flaky());
        using var scope = container.CreateScope();

        var error = Assert.Throws<InvalidOperationException>(() => scope.Resolver.GetRequiredService<Flaky>());
        var second = scope.Resolver.GetRequiredService<Flaky>();
        var third = scope.Resolver.GetRequiredService<Flaky>();

        Assert.Equal("first", error.Message);
        Assert.Same(second, third);
        Assert.Equal(2, calls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_resolve_past_the_disposed_check_does_not_run_the_factory_again(bool scoped)
    {
        var container = new ServiceContainer();
        var calls = 0;
        Tracked? first = null;
        using var entered = new ManualResetEventSlim();
        using var gate = new ManualResetEventSlim();
        Tracked Factory()
        {
            var instance = new Tracked();
            if (Interlocked.Increment(ref calls) == 1)
            {
                first = instance;
                entered.Set();
                gate.Wait(TimeSpan.FromSeconds(10));
            }
            return instance;
        }
        if (scoped)
            container.AddScoped(_ => Factory());
        else
            container.AddSingleton(_ => Factory());
        var descriptor = container.GetDescriptor(typeof(Tracked))!;
        var scope = scoped ? (ServiceScope)container.CreateScope() : null;
        IServiceResolver resolver = scope is null ? container : scope;
        Exception? resolveFailure = null;
        var resolving = new Thread(() =>
        {
            try
            {
                resolver.GetRequiredService<Tracked>();
            }
            catch (Exception ex)
            {
                resolveFailure = ex;
            }
        });
        resolving.Start();
        Assert.True(entered.Wait(TimeSpan.FromSeconds(10)));

        if (scope is null)
            container.Dispose();
        else
            scope.Dispose();
        Assert.Throws<ObjectDisposedException>(() =>
        {
            _ = scope is null ? container.ResolveDescriptor(descriptor, null) : scope.GetOrCreate(descriptor, Factory);
        });
        Assert.Equal(1, calls);

        gate.Set();
        Assert.True(resolving.Join(TimeSpan.FromSeconds(10)));
        Assert.IsType<ObjectDisposedException>(resolveFailure);
        Assert.True(first!.IsDisposed);
        container.Dispose();
    }

    [Theory]
    [InlineData("scoped")]
    [InlineData("transient")]
    [InlineData("singleton")]
    public void An_instance_tracked_after_the_drain_is_disposed(string lifetime)
    {
        var container = new ServiceContainer();
        Tracked? instance = null;
        Func<IServiceResolver, Tracked> factory = _ => instance = new Tracked();
        if (lifetime == "scoped")
            container.AddScoped(factory);
        else if (lifetime == "transient")
            container.AddTransient(factory);
        else
            container.AddSingleton(factory);
        var scope = lifetime == "singleton" ? null : (ServiceScope)container.CreateScope();
        var fired = false;
        void DisposeOnce()
        {
            if (fired)
                return;
            fired = true;
            if (scope is null)
                container.Dispose();
            else
                scope.Dispose();
        }
        if (scope is null)
            container.BeforeTrackForTest = DisposeOnce;
        else
            scope.BeforeTrackForTest = DisposeOnce;
        IServiceResolver resolver = scope is null ? container : scope;

        Assert.Throws<ObjectDisposedException>(() =>
        {
            _ = resolver.GetRequiredService<Tracked>();
        });

        Assert.True(instance!.IsDisposed);
        Assert.Throws<ObjectDisposedException>(() =>
        {
            _ = resolver.GetRequiredService<Tracked>();
        });
        container.Dispose();
    }

    [Fact]
    public void A_singleton_stored_after_the_drain_is_not_handed_out()
    {
        var container = new ServiceContainer();
        Tracked? instance = null;
        container.AddSingleton(_ => instance = new Tracked());
        container.BeforeCacheForTest = () =>
        {
            container.BeforeCacheForTest = null;
            container.Dispose();
        };

        Assert.Throws<ObjectDisposedException>(() =>
        {
            _ = container.GetRequiredService<Tracked>();
        });

        Assert.True(instance!.IsDisposed);
    }

    [Fact]
    public void RegisterInstance_after_Dispose_throws_and_leaves_the_instance()
    {
        var container = new ServiceContainer();
        container.Dispose();
        var instance = new Tracked();

        Assert.Throws<ObjectDisposedException>(() =>
        {
            container.RegisterInstance(typeof(Tracked), instance);
        });
        Assert.Throws<ObjectDisposedException>(() =>
        {
            container.RegisterInstance("key", typeof(Tracked), instance);
        });
        Assert.False(instance.IsDisposed);
    }
}
