using Darkraise.DependencyInjection;

namespace Darkraise.Tests.DependencyInjection;

public class ServiceContainerConstructorTests
{
    private interface IDep;

    private sealed class Dep : IDep;

    private sealed class WithoutDependencyLater
    {
        public WithoutDependencyLater() { }

        public WithoutDependencyLater(IDep dep) => Dep = dep;

        public IDep? Dep { get; }
    }

    private sealed class WithDependencyLater
    {
        public WithDependencyLater() { }

        public WithDependencyLater(IDep dep) => Dep = dep;

        public IDep? Dep { get; }
    }

    private sealed class RegisteredLater
    {
        public RegisteredLater() { }

        public RegisteredLater(IDep dep) => Dep = dep;

        public IDep? Dep { get; }
    }

    private sealed class ScopedService
    {
        public ScopedService() { }

        public ScopedService(IDep dep) => Dep = dep;

        public IDep? Dep { get; }
    }

    [Fact]
    public void A_second_container_without_the_dependency_uses_the_parameterless_constructor()
    {
        using var first = new ServiceContainer();
        first.AddSingleton<IDep, Dep>();
        first.AddTransient<WithoutDependencyLater, WithoutDependencyLater>();
        Assert.NotNull(first.GetRequiredService<WithoutDependencyLater>().Dep);

        using var second = new ServiceContainer();
        second.AddTransient<WithoutDependencyLater, WithoutDependencyLater>();

        Assert.Null(second.GetRequiredService<WithoutDependencyLater>().Dep);
    }

    [Fact]
    public void A_second_container_with_the_dependency_receives_it()
    {
        using var first = new ServiceContainer();
        first.AddTransient<WithDependencyLater, WithDependencyLater>();
        Assert.Null(first.GetRequiredService<WithDependencyLater>().Dep);

        var dep = new Dep();
        using var second = new ServiceContainer();
        second.AddSingleton<IDep>(dep);
        second.AddTransient<WithDependencyLater, WithDependencyLater>();

        Assert.Same(dep, second.GetRequiredService<WithDependencyLater>().Dep);
    }

    [Theory]
    [InlineData("type")]
    [InlineData("instance")]
    [InlineData("factory")]
    public void A_registration_added_later_changes_the_choice(string arrival)
    {
        using var container = new ServiceContainer();
        container.AddTransient<RegisteredLater, RegisteredLater>();
        Assert.Null(container.GetRequiredService<RegisteredLater>().Dep);

        switch (arrival)
        {
            case "type":
                container.AddSingleton<IDep, Dep>();
                break;
            case "instance":
                container.RegisterInstance(typeof(IDep), new Dep());
                break;
            default:
                container.AddSingleton<IDep>(_ => new Dep());
                break;
        }

        Assert.NotNull(container.GetRequiredService<RegisteredLater>().Dep);
    }

    [Fact]
    public void A_scope_uses_its_containers_choice()
    {
        using var first = new ServiceContainer();
        first.AddSingleton<IDep, Dep>();
        first.AddScoped<ScopedService, ScopedService>();
        using (var scope = first.CreateScope())
        {
            Assert.NotNull(scope.Resolver.GetRequiredService<ScopedService>().Dep);
        }

        using var second = new ServiceContainer();
        second.AddScoped<ScopedService, ScopedService>();
        using var secondScope = second.CreateScope();

        Assert.Null(secondScope.Resolver.GetRequiredService<ScopedService>().Dep);
    }
}
