using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.SqlServer;
using Darkraise.Data.Sql;

namespace Darkraise.Data.Providers.SqlServer;

/// <summary>The SQL Server provider over one source.</summary>
[Experimental("DRDATA001")]
internal sealed class SqlServerProvider(SqlServerSource source, bool managesDatabase = false, bool? splitQuery = null)
    : DatabaseProvider
{
    /// <inheritdoc/>
    public override DatabaseSource Source { get; } = source;

    /// <inheritdoc/>
    public override StoreTypeMapping Mapping => SqlServerStoreTypeMapping.Instance;

    /// <inheritdoc/>
    public override SqlDialect Dialect => SqlServerSqlDialect.Instance;

    /// <inheritdoc/>
    public override string UseCall => "UseSqlServer";

    /// <inheritdoc/>
    public override object ModelKey => typeof(SqlServerProvider);

    /// <inheritdoc/>
    public override DatabaseSchema Schema { get; } = new SqlServerSchema(source);

    /// <inheritdoc/>
    public override bool ManagesDatabase { get; } = managesDatabase;

    /// <inheritdoc/>
    public override bool ChainedSaves => false;

    /// <inheritdoc/>
    public override bool? SplitQuery { get; } = splitQuery;
}
