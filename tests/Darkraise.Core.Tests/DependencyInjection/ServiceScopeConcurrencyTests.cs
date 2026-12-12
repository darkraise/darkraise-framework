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
}
