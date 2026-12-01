using Darkraise.Api;
using Darkraise.Api.Extensions;
using Darkraise.Business;
using Darkraise.Business.Cqrs;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Darkraise.Tests.Api;

public sealed class ApiRegistrationTests
{
    public sealed class PingQuery : IQuery<string>;

    public sealed class PingHandler : IQueryHandler<PingQuery, string>
    {
        public Task<string> Handle(PingQuery query, CancellationToken cancellationToken = default) => Task.FromResult("pong");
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

    public interface IGreetAction : IBusinessAction<string>;

    public sealed class GreetAction : IGreetAction
    {
        public Task<string> Handle(CancellationToken cancellationToken = default) => Task.FromResult("hello");
    }

    [Fact]
    public async Task Api_handlers_dispatch_through_ms_di()
    {
        var builder = DarkraiseApi.CreateBuilder([]);
        builder.AddQueryHandler<PingQuery, string, PingHandler>();
        builder.AddCommandHandler<SaveCommand, SaveHandler>();
        builder.AddCommandHandler<AddCommand, int, AddHandler>();
        var log = new SaveLog();
        builder.Services.AddSingleton(log);
        await using var provider = builder.Services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var dispatcher = scope.ServiceProvider.GetRequiredService<IDispatcher>();

        Assert.Equal("pong", await dispatcher.Query(new PingQuery()));
        await dispatcher.Execute(new SaveCommand());
        Assert.True(log.Saved);
        Assert.Equal(5, await dispatcher.Execute(new AddCommand(2, 3)));
    }

    [Fact]
    public async Task Api_handlers_resolve_by_their_interface()
    {
        var builder = DarkraiseApi.CreateBuilder([]);
        builder.AddQueryHandler<PingQuery, string, PingHandler>();
        builder.AddCommandHandler<SaveCommand, SaveHandler>();
        builder.AddCommandHandler<AddCommand, int, AddHandler>();
        builder.Services.AddSingleton(new SaveLog());
        await using var provider = builder.Services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();

        Assert.IsType<PingHandler>(scope.ServiceProvider.GetService<IQueryHandler<PingQuery, string>>());
        Assert.IsType<SaveHandler>(scope.ServiceProvider.GetService<ICommandHandler<SaveCommand>>());
        Assert.IsType<AddHandler>(scope.ServiceProvider.GetService<ICommandHandler<AddCommand, int>>());
    }

    [Fact]
    public async Task Api_business_action_resolves_by_interface()
    {
        var builder = DarkraiseApi.CreateBuilder([]);
        builder.AddBusinessAction<GreetAction>();
        await using var provider = builder.Services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();

        Assert.IsType<GreetAction>(scope.ServiceProvider.GetRequiredService<IGreetAction>());
    }
}
