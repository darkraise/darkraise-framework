using Darkraise.Data.Drivers;
using Darkraise.DependencyInjection;

namespace Darkraise.Data.Sample;

internal static class Program
{
    private const string ConnectionVariable = "DARKRAISE_SAMPLE_CONNECTION";

    private static async Task<int> Main(string[] args)
    {
        string? connection = ReadConnection(args);
        if (connection is null)
        {
            await Console.Error.WriteLineAsync("usage: darkraise-data-sample [--connection <string>]");
            await Console.Error.WriteLineAsync($"       or set {ConnectionVariable}");
            return 2;
        }

        await using var services = new ServiceContainer();
        services.AddDbContext<CatalogueContext>(options =>
            options.UsePostgres(connection, postgres => postgres.ManageDatabase())
        );
        var contexts = new Contexts(services);
        var scenarios = new Scenarios(contexts);

        bool failed = false;
        int passed = 0;
        foreach ((string name, Func<CatalogueContext, Task> run) in scenarios.All)
        {
            if (failed && name != Scenarios.Cleanup)
                continue;
            if (await RunAsync(contexts, name, run))
                passed++;
            else
                failed = true;
        }

        if (failed)
            return 1;
        Console.WriteLine($"{passed} scenarios passed");
        return 0;
    }

    private static string? ReadConnection(string[] args)
    {
        string? connection = args switch
        {
            [] => Environment.GetEnvironmentVariable(ConnectionVariable),
            ["--connection", string value] => value,
            _ => null,
        };
        return string.IsNullOrWhiteSpace(connection) ? null : connection;
    }

    private static async Task<bool> RunAsync(Contexts contexts, string name, Func<CatalogueContext, Task> run)
    {
        try
        {
            await contexts.UseAsync(run);
            Console.WriteLine($"ok {name}");
            return true;
        }
        catch (ScenarioFailure failure)
        {
            Console.WriteLine($"FAIL {name}: {failure.Expected} / {failure.Read}");
        }
#pragma warning disable CA1031 // Any exception a scenario did not expect is reported as its failure, without a stack trace.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            string state = exception is DatabaseServerException server ? $" (SQLSTATE {server.SqlState})" : "";
            Console.WriteLine($"FAIL {name}: {exception.GetType().Name}: {OneLine(exception.Message)}{state}");
        }
        return false;
    }

    private static string OneLine(string text) => text.ReplaceLineEndings(" ");
}

/// <summary>Gives each use a new context in a new scope, as a request-scoped application does.</summary>
internal sealed class Contexts(IServiceScopeFactory scopes)
{
    public async Task UseAsync(Func<CatalogueContext, Task> body)
    {
        using IServiceScope scope = scopes.CreateScope();
        CatalogueContext? context = null;
        try
        {
            context = scope.Resolver.GetRequiredService<CatalogueContext>();
            await body(context);
        }
        finally
        {
            // A synchronous Dispose returns before the connection is released, and the scope has no asynchronous
            // disposal, so the context goes first: no connection of a failed use keeps the database in use.
            if (context is not null)
                await context.DisposeAsync();
        }
    }

    public async Task<T> UseAsync<T>(Func<CatalogueContext, Task<T>> body)
    {
        T result = default!;
        await UseAsync(async context =>
        {
            result = await body(context);
        });
        return result;
    }
}
