using Darkraise.Business.Cqrs;
using Darkraise.DependencyInjection;
using Xunit;

namespace Darkraise.Tests.Business;

public sealed class CqrsHandlerMapTests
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

    public sealed class DualRequest : ICommand, ICommand<int>;

    public sealed class DualPlainHandler : ICommandHandler<DualRequest>
    {
        public bool Ran { get; private set; }

        public Task Handle(DualRequest command, CancellationToken cancellationToken = default)
        {
            Ran = true;
            return Task.CompletedTask;
        }
    }

    public sealed class DualResultHandler : ICommandHandler<DualRequest, int>
    {
        public Task<int> Handle(DualRequest command, CancellationToken cancellationToken = default) => Task.FromResult(42);
    }

    [Fact]
    public async Task Query_invoker_runs_the_registered_handler()
    {
        var container = new ServiceContainer();
        container.AddTransient<PingHandler, PingHandler>();
        var map = new CqrsHandlerMap();
        map.AddQueryHandler<PingQuery, string, PingHandler>();

        Assert.True(map.TryGetQuery<string>(typeof(PingQuery), out var invoke));
        Assert.Equal("pong", await invoke(container, new PingQuery(), default));
    }

    [Fact]
    public void Same_handler_twice_is_a_no_op()
    {
        var map = new CqrsHandlerMap();
        map.AddQueryHandler<PingQuery, string, PingHandler>();

        map.AddQueryHandler<PingQuery, string, PingHandler>();
    }

    [Fact]
    public void Different_handler_throws_naming_both()
    {
        var map = new CqrsHandlerMap();
        map.AddQueryHandler<PingQuery, string, PingHandler>();

        var ex = Assert.Throws<InvalidOperationException>(() => map.AddQueryHandler<PingQuery, string, OtherPingHandler>());

        Assert.Equal(
            $"Request type {typeof(PingQuery).FullName} already has handler {typeof(PingHandler).FullName}; "
                + $"cannot register {typeof(OtherPingHandler).FullName}",
            ex.Message
        );
    }

    [Fact]
    public async Task One_request_two_interfaces_dispatch_to_each()
    {
        var plain = new DualPlainHandler();
        var container = new ServiceContainer();
        container.AddTransient<DualPlainHandler>(_ => plain);
        container.AddTransient<DualResultHandler, DualResultHandler>();
        var map = new CqrsHandlerMap();
        map.AddCommandHandler<DualRequest, DualPlainHandler>();
        map.AddCommandHandler<DualRequest, int, DualResultHandler>();

        Assert.True(map.TryGetCommand(typeof(DualRequest), out var execute));
        await execute(container, new DualRequest(), default);
        Assert.True(plain.Ran);

        Assert.True(map.TryGetCommand<int>(typeof(DualRequest), out var executeWithResult));
        Assert.Equal(42, await executeWithResult(container, new DualRequest(), default));
    }
}
