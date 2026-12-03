#if DATA_DRIVER_POSTGRES
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Postgres;

namespace Darkraise.Data.Testing.Behaviour.Postgres;

/// <summary>
/// A schema of one test (C14): <c>drt_</c> and 16 hexadecimal digits, with a source whose search path starts there.
/// Disposing it disposes the source, then drops the schema with <c>CASCADE</c> on a connection of its own.
/// </summary>
public sealed class SchemaScope : IAsyncDisposable
{
    private readonly DatabaseServer server;

    private SchemaScope(DatabaseServer server, string schema, PostgresSource source)
    {
        this.server = server;
        Schema = schema;
        Source = source;
    }

    /// <summary>The schema's name.</summary>
    public string Schema { get; }

    /// <summary>The scope's own source; its search path is the schema, then <c>public</c> (where citext is).</summary>
    public PostgresSource Source { get; }

    public static async Task<SchemaScope> CreateAsync(DatabaseServer server, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(server);
        // BehaviourIsolationTests recognises a test schema by the literal "drt_" prefix.
        string schema = "drt_" + RandomNumberGenerator.GetHexString(16, lowercase: true);
        PostgresSourceOptions options = PostgresServers.Options(server);
        options.SearchPath = $"{schema}, public";
        var scope = new SchemaScope(server, schema, new PostgresSource(options));
        try
        {
            await scope.ExecuteAsync($"CREATE SCHEMA {schema}", cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await scope.DisposeAsync().ConfigureAwait(false);
            throw;
        }
        return scope;
    }

    public DbContextOptions<TContext> Options<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TContext
    >()
        where TContext : DbContext => new DbContextOptionsBuilder<TContext>().UsePostgres(Source).Options;

    /// <summary>Runs one statement (DDL, or SQL a test checks against) on a connection of the scope's source.</summary>
    public async Task ExecuteAsync(string sql, CancellationToken cancellationToken)
    {
        DatabaseConnection connection = await Source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
            await connection.CreateCommand(sql).ExecuteAsync(cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        await Source.DisposeAsync().ConfigureAwait(false);
        await using var dropping = new PostgresSource(PostgresServers.Options(server));
        DatabaseConnection connection = await dropping.OpenConnectionAsync(CancellationToken.None).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            await connection
                .CreateCommand($"DROP SCHEMA IF EXISTS {Schema} CASCADE")
                .ExecuteAsync(CancellationToken.None)
                .ConfigureAwait(false);
        }
    }
}
#endif
