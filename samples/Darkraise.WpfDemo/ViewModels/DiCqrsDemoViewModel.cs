using System.Collections.ObjectModel;
using System.Windows.Input;
using Darkraise.Business.Cqrs;
using Darkraise.DependencyInjection;
using Darkraise.WpfEx;
using IWpfCommand = System.Windows.Input.ICommand;

namespace Darkraise.WpfDemo.ViewModels;

public class DiCqrsDemoViewModel : DarkraiseScreen
{
    private string _logOutput = "";

    public DiCqrsDemoViewModel()
    {
        DisplayName = "DI & CQRS";
    }

    public string LogOutput
    {
        get => _logOutput;
        set => Set(ref _logOutput, value);
    }

    public IWpfCommand RunDiDemoCommand => new RelayCommand(RunDiDemo);
    public IWpfCommand RunLifetimeDemoCommand => new RelayCommand(RunLifetimeDemo);
    public IWpfCommand RunCqrsDemoCommand => new RelayCommand(RunCqrsDemo);
    public IWpfCommand ClearLogCommand => new RelayCommand(ClearLog);

    private void Log(string message)
    {
        LogOutput += $"[{DateTime.Now:HH:mm:ss}] {message}\n";
    }

    private void ClearLog() => LogOutput = "";

    private void RunDiDemo()
    {
        Log("=== DI Container Demo ===");
        var container = new ServiceContainer();

        container.Register(typeof(IGreeter), typeof(Greeter), ServiceLifetime.Singleton);
        container.Register(typeof(ICalculator), typeof(Calculator), ServiceLifetime.Transient);

        Log($"IGreeter registered: {container.IsRegistered(typeof(IGreeter))}");
        Log($"ICalculator registered: {container.IsRegistered(typeof(ICalculator))}");
        Log($"IDisposable registered: {container.IsRegistered(typeof(IDisposable))}");

        var greeter = container.GetRequiredService<IGreeter>();
        Log($"Greeter says: {greeter.Greet("World")}");

        var calc = container.GetRequiredService<ICalculator>();
        Log($"Calculator: 2 + 3 = {calc.Add(2, 3)}");
        Log($"Calculator: 10 * 5 = {calc.Multiply(10, 5)}");

        container.Dispose();
        Log("Container disposed.");
    }

    private void RunLifetimeDemo()
    {
        Log("=== Lifetime Demo ===");
        var container = new ServiceContainer();

        container.Register(typeof(IdService), typeof(IdService), ServiceLifetime.Transient);
        container.Register(typeof(SingletonIdService), typeof(SingletonIdService), ServiceLifetime.Singleton);

        var t1 = container.GetRequiredService<IdService>();
        var t2 = container.GetRequiredService<IdService>();
        Log($"Transient #1 ID: {t1.Id}");
        Log($"Transient #2 ID: {t2.Id}");
        Log($"Transient same instance: {ReferenceEquals(t1, t2)}");

        var s1 = container.GetRequiredService<SingletonIdService>();
        var s2 = container.GetRequiredService<SingletonIdService>();
        Log($"Singleton #1 ID: {s1.Id}");
        Log($"Singleton #2 ID: {s2.Id}");
        Log($"Singleton same instance: {ReferenceEquals(s1, s2)}");

        Log("--- Scoped Demo ---");
        using var scope1 = container.CreateScope();
        container.Register(typeof(ScopedIdService), typeof(ScopedIdService), ServiceLifetime.Scoped);
        using var scope2 = container.CreateScope();
        var sc1a = scope1.Resolver.GetRequiredService<ScopedIdService>();
        var sc1b = scope1.Resolver.GetRequiredService<ScopedIdService>();
        var sc2a = scope2.Resolver.GetRequiredService<ScopedIdService>();
        Log($"Scope1 #1 ID: {sc1a.Id}");
        Log($"Scope1 #2 ID: {sc1b.Id}");
        Log($"Scope1 same: {ReferenceEquals(sc1a, sc1b)}");
        Log($"Scope2 #1 ID: {sc2a.Id}");
        Log($"Scope1 vs Scope2 same: {ReferenceEquals(sc1a, sc2a)}");

        container.Dispose();
    }

    private async void RunCqrsDemo()
    {
        Log("=== CQRS Demo ===");
        var container = new ServiceContainer();
        container.AddCqrs(typeof(DiCqrsDemoViewModel).Assembly);
        var dispatcher = container.GetRequiredService<IDispatcher>();

        Log("Executing GetGreetingQuery...");
        var greeting = await dispatcher.Query(new GetGreetingQuery("Darkraise User"));
        Log($"Query result: {greeting}");

        Log("Executing AddNumbersQuery...");
        var sum = await dispatcher.Query(new AddNumbersQuery(7, 13));
        Log($"Query result: 7 + 13 = {sum}");

        Log("Executing LogMessageCommand...");
        await dispatcher.Execute(new LogMessageCommand("Hello from CQRS!"));
        Log("Command executed successfully.");

        container.Dispose();
    }
}

#region Demo Services

internal interface IGreeter
{
    string Greet(string name);
}

internal class Greeter : IGreeter
{
    public string Greet(string name) => $"Hello, {name}!";
}

internal interface ICalculator
{
    int Add(int a, int b);
    int Multiply(int a, int b);
}

internal class Calculator : ICalculator
{
    public int Add(int a, int b) => a + b;
    public int Multiply(int a, int b) => a * b;
}

internal class IdService
{
    public string Id { get; } = Guid.NewGuid().ToString()[..8];
}

internal class SingletonIdService
{
    public string Id { get; } = Guid.NewGuid().ToString()[..8];
}

internal class ScopedIdService
{
    public string Id { get; } = Guid.NewGuid().ToString()[..8];
}

#endregion

#region CQRS Handlers

internal record GetGreetingQuery(string Name) : IQuery<string>;

internal class GetGreetingQueryHandler : IQueryHandler<GetGreetingQuery, string>
{
    public Task<string> Handle(GetGreetingQuery query, CancellationToken cancellationToken = default)
    {
        return Task.FromResult($"Greetings, {query.Name}! Welcome to Darkraise CQRS.");
    }
}

internal record AddNumbersQuery(int A, int B) : IQuery<int>;

internal class AddNumbersQueryHandler : IQueryHandler<AddNumbersQuery, int>
{
    public Task<int> Handle(AddNumbersQuery query, CancellationToken cancellationToken = default)
    {
        return Task.FromResult(query.A + query.B);
    }
}

internal record LogMessageCommand(string Message) : Darkraise.Business.Cqrs.ICommand;

internal class LogMessageCommandHandler : ICommandHandler<LogMessageCommand>
{
    public Task Handle(LogMessageCommand command, CancellationToken cancellationToken = default)
    {
        System.Diagnostics.Debug.WriteLine($"[CQRS Command] {command.Message}");
        return Task.CompletedTask;
    }
}

#endregion
