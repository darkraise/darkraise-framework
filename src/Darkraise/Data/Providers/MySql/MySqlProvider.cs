using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.MySql;
using Darkraise.Data.Sql;

namespace Darkraise.Data.Providers.MySql;

/// <summary>The MySQL provider over one source.</summary>
[Experimental("DRDATA001")]
internal sealed class MySqlProvider(MySqlSource source, bool managesDatabase = false, bool? splitQuery = null) : DatabaseProvider
{
    /// <inheritdoc/>
    public override DatabaseSource Source { get; } = source;

    /// <inheritdoc/>
    public override StoreTypeMapping Mapping => MySqlStoreTypeMapping.For(source.Options.GuidFormat);

    /// <inheritdoc/>
    public override SqlDialect Dialect => MySqlSqlDialect.Instance;

    /// <inheritdoc/>
    public override string UseCall => "UseMySql";

    /// <inheritdoc/>
    // The source's Guid Format changes a Guid column's store type, so it splits the model cache.
    public override object ModelKey { get; } = (typeof(MySqlProvider), source.Options.GuidFormat);

    /// <inheritdoc/>
    public override DatabaseSchema Schema => schema ??= new MySqlSchema(source, () => settings.Settings);

    /// <inheritdoc/>
    public override bool ManagesDatabase { get; } = managesDatabase;

    /// <inheritdoc/>
    public override bool ChainedSaves => false;

    /// <inheritdoc/>
    public override bool? SplitQuery { get; } = splitQuery;

    // Per source, not per provider: every UseMySql(string) call on one connection string shares a source.
    private static readonly ConditionalWeakTable<MySqlSource, MySqlServerSettings.Cache> Settings = new();

    private readonly MySqlServerSettings.Cache settings = Settings.GetValue(source, static _ => new());

    private MySqlSchema? schema;

    /// <inheritdoc/>
    // Every rent passes here, so it is also where the rent's DATETIME reads become Utc (owner decision 6) and its
    // DECIMAL reads round to the digits C#'s decimal arithmetic keeps.
    public override ValueTask CheckServerAsync(DatabaseConnection connection, CancellationToken cancellationToken)
    {
        if (MySqlConnection.Of(connection) is { } physical)
        {
            physical.DateTimeReadKind = DateTimeKind.Utc;
            physical.RoundsDecimals = true;
        }

        return settings.CheckAsync(connection, cancellationToken);
    }
}
