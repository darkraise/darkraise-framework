using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Postgres;
using Darkraise.Data.Sql;

namespace Darkraise.Data.Providers.Postgres;

/// <summary>The PostgreSQL provider over one source.</summary>
[Experimental("DRDATA001")]
internal sealed class PostgresProvider(PostgresSource source) : DatabaseProvider
{
    /// <inheritdoc/>
    public override DatabaseSource Source { get; } = source;

    /// <inheritdoc/>
    public override StoreTypeMapping Mapping => PostgresStoreTypeMapping.Instance;

    /// <inheritdoc/>
    public override SqlDialect Dialect => PostgresSqlDialect.Instance;

    /// <inheritdoc/>
    // No option of the provider changes type mapping yet, so every PostgreSQL context of one type shares a model.
    public override object ModelKey => typeof(PostgresProvider);
}
