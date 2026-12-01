using Darkraise.Business;
using Darkraise.Business.Actions;
using Darkraise.Business.Cqrs;
using Darkraise.DataProvider;
using Darkraise.DataProvider.Interceptor;
using Darkraise.DataProvider.Repository;
using Darkraise.DependencyInjection;

namespace Darkraise.AotTests.Modules;

internal static class BusinessChecks
{
    internal static void Register(List<Check> checks)
    {
        checks.Add(new("Business/Cqrs", "Query dispatches through explicit registration", Query));
        checks.Add(new("Business/Cqrs", "Command dispatches through explicit registration", Command));
        checks.Add(new("Business/Cqrs", "Command with result dispatches through explicit registration", CommandWithResult));
        checks.Add(new("Business/Cqrs", "Missing handler names the request type", MissingHandler));
        checks.Add(new("Business/Actions", "Business action resolves by its interface", ActionByInterface));
    }

    internal sealed class PingQuery : IQuery<string>;

    internal sealed class PingHandler : IQueryHandler<PingQuery, string>
    {
        public Task<string> Handle(PingQuery query, CancellationToken cancellationToken = default) => Task.FromResult("pong");
    }

    internal sealed class UnhandledQuery : IQuery<int>;

    internal sealed class SaveLog
    {
        public bool Saved { get; set; }
    }

    internal sealed class SaveCommand : ICommand;

    internal sealed class SaveHandler(SaveLog log) : ICommandHandler<SaveCommand>
    {
        public Task Handle(SaveCommand command, CancellationToken cancellationToken = default)
        {
            log.Saved = true;
            return Task.CompletedTask;
        }
    }

    internal sealed record SumCommand(int A, int B) : ICommand<int>;

    internal sealed class SumHandler : ICommandHandler<SumCommand, int>
    {
        public Task<int> Handle(SumCommand command, CancellationToken cancellationToken = default) =>
            Task.FromResult(command.A + command.B);
    }

    internal sealed class StubContext : IBoundedContext
    {
        public IRepositoryContext RepoContext => throw new NotSupportedException("the stub context has no repositories");

        public IDataEvent Events => throw new NotSupportedException("the stub context has no events");

        public int SaveChanges() => 0;

        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(0);

        public void Dispose() { }
    }

    internal interface IGreetAction : IBusinessAction<string>;

    internal sealed class GreetAction(StubContext context) : Business<StubContext>.Action<string>(context), IGreetAction
    {
        public override Task<string> Handle(CancellationToken cancellationToken = default) => Task.FromResult("hello");
    }

    private static void Query(CheckContext context)
    {
        using var container = new ServiceContainer();
        container.AddQueryHandler<PingQuery, string, PingHandler>();
        container.AddQueryHandler<PingQuery, string, PingHandler>();
        using var scope = container.CreateScope();

        string result = scope.Resolver.GetRequiredService<IDispatcher>().Query(new PingQuery()).GetAwaiter().GetResult();
        context.Require(result == "pong", $"query returned '{result}', expected 'pong'");
    }

    private static void Command(CheckContext context)
    {
        using var container = new ServiceContainer();
        var log = new SaveLog();
        container.AddSingleton(log);
        container.AddCommandHandler<SaveCommand, SaveHandler>();
        using var scope = container.CreateScope();

        scope.Resolver.GetRequiredService<IDispatcher>().Execute(new SaveCommand()).GetAwaiter().GetResult();
        context.Require(log.Saved, "the command handler did not run");
    }

    private static void CommandWithResult(CheckContext context)
    {
        using var container = new ServiceContainer();
        container.AddCommandHandler<SumCommand, int, SumHandler>();
        using var scope = container.CreateScope();

        int result = scope.Resolver.GetRequiredService<IDispatcher>().Execute(new SumCommand(2, 3)).GetAwaiter().GetResult();
        context.Require(result == 5, $"command returned {result}, expected 5");
    }

    private static void MissingHandler(CheckContext context)
    {
        using var container = new ServiceContainer();
        container.AddQueryHandler<PingQuery, string, PingHandler>();
        using var scope = container.CreateScope();
        var dispatcher = scope.Resolver.GetRequiredService<IDispatcher>();

        try
        {
            dispatcher.Query(new UnhandledQuery()).GetAwaiter().GetResult();
            context.Require(false, "an unregistered query did not throw");
        }
        catch (InvalidOperationException ex)
        {
            const string expected = "No handler registered for query type UnhandledQuery; register it with AddQueryHandler";
            context.Require(ex.Message == expected, $"message '{ex.Message}', expected '{expected}'");
        }
    }

    private static void ActionByInterface(CheckContext context)
    {
        using var container = new ServiceContainer();
        container.AddScoped<StubContext>(_ => new StubContext());
        container.AddBusinessAction<GreetAction>();
        using var scope = container.CreateScope();

        var action = scope.Resolver.GetRequiredService<IGreetAction>();
        context.Require(action is GreetAction, $"resolved {action.GetType().Name}, expected {nameof(GreetAction)}");
        string greeting = action.Handle().GetAwaiter().GetResult();
        context.Require(greeting == "hello", $"action returned '{greeting}', expected 'hello'");
    }
}
