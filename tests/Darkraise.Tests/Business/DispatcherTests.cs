using Darkraise.Business.Cqrs;
using Darkraise.DependencyInjection;
using Xunit;

namespace Darkraise.Tests.Business;

public sealed class DispatcherTests
{
    public sealed class PingQuery : IQuery<string>;

    public sealed class PingHandler : IQueryHandler<PingQuery, string>
    {
        public Task<string> Handle(PingQuery query, CancellationToken cancellationToken = default) => Task.FromResult("pong");
    }

    public sealed class OtherPingHandler : IQueryHandler<PingQuery, string>
    {
        public Task<string> Handle(PingQuery query, CancellationToken cancellationToken = default) => Task.FromResult("other");
    }

    public sealed class SaveCommand : ICommand;

    public sealed class SaveLog
    {
        public bool Saved { get; set; }
    }

    public sealed class SaveHandler(SaveLog log) : ICommandHandler<SaveCommand>
    {
        public Task Handle(SaveCommand command, CancellationToken cancellationToken = default)
        {
            log.Saved = true;
            return Task.CompletedTask;
        }
    }

    internal sealed record AddCommand(int A, int B) : ICommand<int>;

    internal sealed class AddHandler : ICommandHandler<AddCommand, int>
    {
        public Task<int> Handle(AddCommand command, CancellationToken cancellationToken = default) =>
            Task.FromResult(command.A + command.B);
    }

    public sealed class ThrowingQuery : IQuery<int>;

    public sealed class ThrowingHandler : IQueryHandler<ThrowingQuery, int>
    {
        public Task<int> Handle(ThrowingQuery query, CancellationToken cancellationToken = default) =>
            throw new ArgumentOutOfRangeException(nameof(query));
    }

    public sealed class UnregisteredQuery : IQuery<int>;

    [Fact]
    public async Task Dispatches_query_command_and_command_with_result()
    {
        var container = new ServiceContainer();
        container.AddQueryHandler<PingQuery, string, PingHandler>();
        container.AddCommandHandler<SaveCommand, SaveHandler>();
        container.AddCommandHandler<AddCommand, int, AddHandler>();
        var log = new SaveLog();
        container.AddSingleton(log);
        using var scope = container.CreateScope();
        var dispatcher = scope.Resolver.GetRequiredService<IDispatcher>();

        Assert.Equal("pong", await dispatcher.Query(new PingQuery()));
        await dispatcher.Execute(new SaveCommand());
        Assert.True(log.Saved);
        Assert.Equal(5, await dispatcher.Execute(new AddCommand(2, 3)));
    }

    [Fact]
    public void Handlers_resolve_by_their_interface()
    {
        var container = new ServiceContainer();
        container.AddQueryHandler<PingQuery, string, PingHandler>();
        container.AddCommandHandler<SaveCommand, SaveHandler>();
        container.AddCommandHandler<AddCommand, int, AddHandler>();
        container.AddSingleton(new SaveLog());
        using var scope = container.CreateScope();

        Assert.IsType<PingHandler>(scope.Resolver.GetService<IQueryHandler<PingQuery, string>>());
        Assert.IsType<SaveHandler>(scope.Resolver.GetService<ICommandHandler<SaveCommand>>());
        Assert.IsType<AddHandler>(scope.Resolver.GetService<ICommandHandler<AddCommand, int>>());
    }

    [Fact]
    public async Task Missing_handler_names_the_type()
    {
        var container = new ServiceContainer();
        container.AddQueryHandler<PingQuery, string, PingHandler>();
        using var scope = container.CreateScope();
        var dispatcher = scope.Resolver.GetRequiredService<IDispatcher>();

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => dispatcher.Query(new UnregisteredQuery()));

        Assert.Equal("No handler registered for query type UnregisteredQuery; register it with AddQueryHandler", ex.Message);
    }

    [Fact]
    public async Task Handler_exception_is_not_wrapped()
    {
        var container = new ServiceContainer();
        container.AddQueryHandler<ThrowingQuery, int, ThrowingHandler>();
        using var scope = container.CreateScope();
        var dispatcher = scope.Resolver.GetRequiredService<IDispatcher>();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => dispatcher.Query(new ThrowingQuery()));
    }

    [Fact]
    public async Task Two_containers_keep_their_own_handlers()
    {
        var a = new ServiceContainer();
        a.AddQueryHandler<PingQuery, string, PingHandler>();
        var b = new ServiceContainer();
        b.AddQueryHandler<PingQuery, string, OtherPingHandler>();

        using var scopeA = a.CreateScope();
        using var scopeB = b.CreateScope();

        Assert.Equal("pong", await scopeA.Resolver.GetRequiredService<IDispatcher>().Query(new PingQuery()));
        Assert.Equal("other", await scopeB.Resolver.GetRequiredService<IDispatcher>().Query(new PingQuery()));
    }

    [Fact]
    public async Task Container_only_handler_is_not_dispatched()
    {
        var container = new ServiceContainer();
        container.AddScoped<IQueryHandler<PingQuery, string>, PingHandler>();
        var dispatcher = new Dispatcher(container, new CqrsHandlerMap());

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => dispatcher.Query(new PingQuery()));

        Assert.Equal("No handler registered for query type PingQuery; register it with AddQueryHandler", ex.Message);
    }
}
