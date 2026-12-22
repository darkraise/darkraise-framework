using Darkraise.Data;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.MySql;
using Darkraise.Data.Providers;
using Darkraise.Data.Providers.MySql;
using Darkraise.Data.Providers.Postgres;
using Darkraise.Data.Sql;

namespace Darkraise.Tests.Data.Saving.Fakes;

/// <summary>The PostgreSQL dialect and mapping, or MySQL's, over a scripted source.</summary>
internal sealed class ScriptedProvider(ScriptedSource source) : DatabaseProvider
{
    public override DatabaseSource Source { get; } = source;

    /// <summary>Whether the provider takes MySQL's dialect and mapping; it chains no save then.</summary>
    public bool MySql { get; init; }

    public override StoreTypeMapping Mapping =>
        MySql ? MySqlStoreTypeMapping.For(MySqlGuidFormat.Char36) : PostgresStoreTypeMapping.Instance;

    public override SqlDialect Dialect => MySql ? MySqlSqlDialect.Instance : PostgresSqlDialect.Instance;

    public override string UseCall => MySql ? "UseMySql" : "UsePostgres";

    public override object ModelKey => (typeof(ScriptedProvider), MySql);

    public override DatabaseSchema Schema => ScriptedSchema;

    /// <summary>The schema the ensure tests set up: its database name, maintenance source and clear count.</summary>
    public ScriptedSchema ScriptedSchema { get; } = new();

    /// <summary>The maintenance database of <c>ManageDatabase</c>; null when the test does not opt in.</summary>
    public string? Maintenance { get; set; }

    public override string? MaintenanceDatabase => Maintenance;

    /// <summary>The setting of <c>UseChainedSaves</c>; true unless the test turns chaining off.</summary>
    public bool Chained { get; set; } = true;

    public override bool ChainedSaves => Chained && !MySql;

    /// <summary>The default splitting behaviour, as <c>UseQuerySplittingBehavior</c> sets it; null when unset.</summary>
    public bool? Split { get; set; }

    public override bool? SplitQuery => Split;
}

/// <summary>PostgreSQL's ensure statements and SQLSTATE rules over a test-set database name and maintenance source.</summary>
internal sealed class ScriptedSchema : TransactionalSchema
{
    public override string LockStatement => PostgresSchema.Lock;

    public override string ExistingTablesStatement => PostgresSchema.ExistingTables;

    public override string DatabaseExistsStatement => PostgresSchema.DatabaseExists;

    public override string? DatabaseName => Database;

    /// <summary>The context source's database name.</summary>
    public string? Database { get; set; }

    /// <summary>The source <see cref="CreateMaintenanceSource"/> returns.</summary>
    public ScriptedSource? Maintenance { get; set; }

    /// <summary>The names <see cref="CreateMaintenanceSource"/> was given, in order.</summary>
    public List<string> MaintenanceNames { get; } = [];

    public int ClearIdleCalls { get; private set; }

    public override DatabaseSource CreateMaintenanceSource(string maintenanceDatabase)
    {
        MaintenanceNames.Add(maintenanceDatabase);
        return Maintenance ?? throw new InvalidOperationException("The test set no maintenance source.");
    }

    public override bool IsAlreadyExists(DatabaseException error) => PostgresSchema.AlreadyExists(error);

    public override bool IsMissingDatabase(DatabaseException error) => PostgresSchema.MissingDatabase(error);

    public override void ClearIdle() => ClearIdleCalls++;
}

/// <summary>Context options over a scripted source.</summary>
internal static class Scripted
{
    public static DbContextOptions<TContext> Options<TContext>(
        ScriptedSource source,
        bool chainedSaves = true,
        bool mySql = false
    )
        where TContext : DbContext =>
        new DbContextOptionsBuilder<TContext>()
            .UseProvider(new ScriptedProvider(source) { Chained = chainedSaves, MySql = mySql })
            .Options;
}
