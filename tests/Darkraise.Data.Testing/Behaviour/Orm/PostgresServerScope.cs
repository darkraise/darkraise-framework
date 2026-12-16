#if DATA_DRIVER_POSTGRES
using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Postgres;
using Darkraise.Data.Testing.Behaviour.Postgres;

namespace Darkraise.Data.Testing.Behaviour.Orm;

/// <summary>A PostgreSQL scope: a <see cref="SchemaScope"/>, whose schema is first on every source's search path.</summary>
public sealed class PostgresServerScope : ServerScope
{
    private readonly DatabaseServer server;
    private readonly SchemaScope schema;

    private PostgresServerScope(DatabaseServer server, SchemaScope schema)
    {
        this.server = server;
        this.schema = schema;
    }

    public override string Provider => "postgres";

    public override string DatabaseName => server.Database;

    public override string Home => schema.Schema;

    public override DatabaseSource Source => schema.Source;

    /// <summary>The schema behind the scope, for rows that stay PostgreSQL's alone.</summary>
    public SchemaScope Schema => schema;

    internal static async Task<PostgresServerScope> CreateAsync(DatabaseServer server, CancellationToken cancellationToken) =>
        new(server, await SchemaScope.CreateAsync(server, cancellationToken).ConfigureAwait(false));

    private protected override DbContextOptionsBuilder<TContext> UseProvider<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TContext
    >(DbContextOptionsBuilder<TContext> builder, bool chained, QuerySplittingBehavior? splitting) =>
        builder.UsePostgres(
            schema.Source,
            options =>
            {
                options.UseChainedSaves(chained);
                if (splitting is { } behavior)
                    options.UseQuerySplittingBehavior(behavior);
            }
        );

    private protected override DatabaseSource CreateSource(SourceSettings settings)
    {
        PostgresSourceOptions options = PostgresServers.Options(server);
        options.SearchPath = $"{schema.Schema}, public";
        options.MaximumPoolSize = settings.MaximumPoolSize;
        options.NoResetOnClose = !settings.ConnectionReset;
        options.IncludeErrorDetail = settings.IncludeErrorDetail;
        return new PostgresSource(options);
    }

    private protected override ValueTask DisposeScopeAsync() => schema.DisposeAsync();
}
#endif
