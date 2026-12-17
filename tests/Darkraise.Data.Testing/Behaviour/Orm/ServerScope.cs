#if DATA_DRIVER_POSTGRES || DATA_DRIVER_MYSQL || DATA_DRIVER_SQLSERVER
using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;
using Darkraise.Data.Drivers;

namespace Darkraise.Data.Testing.Behaviour.Orm;

/// <summary>
/// The server-side home of one provider-neutral row, taken with <c>await using</c>: a PostgreSQL schema (<c>drt_</c> and
/// 16 hexadecimal digits, first on the search path), a MySQL database of the same name, or a SQL Server schema with a
/// login of its own, dropped when disposed.
/// </summary>
public abstract partial class ServerScope : IAsyncDisposable
{
    private readonly List<DatabaseSource> createdSources = [];
    private bool disposed;

    private protected ServerScope() { }

    /// <summary>The provider of the server: <c>postgres</c>, <c>mysql</c> or <c>sqlserver</c>.</summary>
    public abstract string Provider { get; }

    /// <summary>The database the scope's sources connect to: the scope's own on MySQL, one the scopes share elsewhere.</summary>
    public abstract string DatabaseName { get; }

    /// <summary>Where the scope's tables are: its schema, or on MySQL its database.</summary>
    public abstract string Home { get; }

    /// <summary>The scope's own source.</summary>
    public abstract DatabaseSource Source { get; }

    /// <summary>Opens a scope on the server, creating its schema or database.</summary>
    public static async Task<ServerScope> OpenAsync(DatabaseServer server, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(server);
        return server.Provider switch
        {
#if DATA_DRIVER_POSTGRES
            "postgres" => await PostgresServerScope.CreateAsync(server, cancellationToken).ConfigureAwait(false),
#endif
#if DATA_DRIVER_MYSQL
            "mysql" => await MySqlServerScope.CreateAsync(server, cancellationToken).ConfigureAwait(false),
#endif
#if DATA_DRIVER_SQLSERVER
            "sqlserver" => await SqlServerServerScope.CreateAsync(server, cancellationToken).ConfigureAwait(false),
#endif
            _ => throw new ArgumentException($"No server scope for the provider {server.Provider}.", nameof(server)),
        };
    }

    /// <summary>
    /// Context options over <see cref="Source"/>, after <paramref name="configure"/> has run on the builder.
    /// <paramref name="chained"/> false turns PostgreSQL's chained saves off; the other providers never chain.
    /// </summary>
    public DbContextOptions<TContext> Options<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TContext
    >(Action<DbContextOptionsBuilder<TContext>>? configure = null, bool chained = true, QuerySplittingBehavior? splitting = null)
        where TContext : DbContext
    {
        DbContextOptionsBuilder<TContext> builder = UseProvider(new DbContextOptionsBuilder<TContext>(), chained, splitting);
        configure?.Invoke(builder);
        return builder.Options;
    }

    /// <summary>A second source on the scope with the stated settings; the scope disposes it.</summary>
    public DatabaseSource CreateSource(Action<SourceSettings> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var settings = new SourceSettings();
        configure(settings);
        DatabaseSource source = CreateSource(settings);
        createdSources.Add(source);
        return source;
    }

    /// <summary>The text for the scope's provider: a hand-written seed or an expected statement.</summary>
    public string Ddl(string postgres, string mysql, string sqlserver) => By(postgres, mysql, sqlserver);

    /// <summary>
    /// The value for the scope's provider. Every difference between providers in a neutral row goes through this call, so
    /// that a new provider is refused rather than sent down another's arm.
    /// </summary>
    public T By<T>(T postgres, T mysql, T sqlserver) =>
        Provider switch
        {
            "postgres" => postgres,
            "mysql" => mysql,
            "sqlserver" => sqlserver,
            _ => throw new InvalidOperationException($"The row names no value for the provider {Provider}."),
        };

    /// <summary><paramref name="postgres"/> with its double-quoted identifiers quoted as the scope's provider writes them.</summary>
    public string Quoted(string postgres)
    {
        ArgumentNullException.ThrowIfNull(postgres);
        return By(postgres, postgres.Replace('"', '`'), QuotedIdentifier().Replace(postgres, "[$1]"));
    }

    [GeneratedRegex("\"([^\"]*)\"", RegexOptions.CultureInvariant)]
    private static partial Regex QuotedIdentifier();

    /// <summary>
    /// <paramref name="sql"/>, written with the information schema's names in lower case, for the scope's provider: a SQL
    /// Server database with a binary collation knows them in upper case alone.
    /// </summary>
    public string InformationSchema(string sql)
    {
        ArgumentNullException.ThrowIfNull(sql);
        return By(sql, sql, InformationSchemaName().Replace(sql, name => name.Value.ToUpperInvariant()));
    }

    [GeneratedRegex(@"\binformation_schema\.\w+|\b(?:table|schema)_(?:name|schema)\b", RegexOptions.CultureInvariant)]
    private static partial Regex InformationSchemaName();

    /// <summary>
    /// <paramref name="insert"/>, an insert that names the keys of <paramref name="table"/>: SQL Server takes one into an
    /// identity column only with the table's IDENTITY_INSERT on, and refuses the setting for a table without one.
    /// </summary>
    public string WithKeys(string table, string insert)
    {
        string set = $"IF OBJECTPROPERTY(OBJECT_ID(N'[{table}]'), 'TableHasIdentity') = 1 SET IDENTITY_INSERT [{table}]";
        return By(insert, insert, $"{set} ON; {insert}; {set} OFF");
    }

    /// <summary>
    /// Checks that another session does not see what an open transaction wrote to <paramref name="table"/>:
    /// <paramref name="judge"/> reads the rows last committed, or, on SQL Server without READ_COMMITTED_SNAPSHOT, where a
    /// reader waits for the writer, a read that may not wait fails on the writer's lock.
    /// </summary>
    public async Task UnseenElsewhereAsync(string table, Func<Task> judge, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(judge);
        if (By(postgres: true, mysql: true, sqlserver: false))
        {
            await judge().ConfigureAwait(false);
            return;
        }
        DatabaseServerException locked = await Check
            .ThrowsAsync<DatabaseServerException>(
                () => ExecuteAsync($"SET LOCK_TIMEOUT 0; SELECT * FROM [{table}]; SET LOCK_TIMEOUT -1", cancellationToken),
                $"another session's read of {table} under the open transaction's lock"
            )
            .ConfigureAwait(false);
        Check.Equal(1222, locked.ErrorNumber, "the error of a read that may not wait for a lock");
    }

    /// <summary>Runs one statement (DDL, or SQL a test checks against) on a connection of the scope's source.</summary>
    public async Task ExecuteAsync(string sql, CancellationToken cancellationToken)
    {
        DatabaseConnection connection = await Source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
            await connection.CreateCommand(sql).ExecuteAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The rows of one query on a connection of the scope's source. A value is null for NULL, otherwise the first of
    /// <see cref="long"/>, <see cref="decimal"/>, <see cref="double"/>, <see cref="bool"/>, <see cref="string"/>,
    /// <see cref="Guid"/>, <see cref="T:byte[]"/>, <see cref="DateTime"/>, <see cref="DateTimeOffset"/>,
    /// <see cref="DateOnly"/>, <see cref="TimeOnly"/> and <see cref="TimeSpan"/> its column reads as.
    /// </summary>
    public async Task<IReadOnlyList<object?[]>> ReadAsync(string sql, CancellationToken cancellationToken)
    {
        var rows = new List<object?[]>();
        DatabaseConnection connection = await Source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            RowReader reader = await connection.CreateCommand(sql).ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    var row = new object?[reader.FieldCount];
                    for (int i = 0; i < row.Length; i++)
                        row[i] = reader.IsNull(i) ? null : Value(reader, i);
                    rows.Add(row);
                }
            }
        }
        return rows;
    }

    public async ValueTask DisposeAsync()
    {
        if (disposed)
            return;
        disposed = true;
        foreach (DatabaseSource source in createdSources)
            await source.DisposeAsync().ConfigureAwait(false);
        await DisposeScopeAsync().ConfigureAwait(false);
        GC.SuppressFinalize(this);
    }

    private protected abstract DbContextOptionsBuilder<TContext> UseProvider<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TContext
    >(DbContextOptionsBuilder<TContext> builder, bool chained, QuerySplittingBehavior? splitting)
        where TContext : DbContext;

    private protected abstract DatabaseSource CreateSource(SourceSettings settings);

    // Disposes the scope's source, then drops its schema or database on a connection of its own.
    private protected abstract ValueTask DisposeScopeAsync();

    private static readonly Func<RowReader, int, object>[] Readers =
    [
        (r, i) => r.GetInt64(i),
        (r, i) => r.GetDecimal(i),
        (r, i) => r.GetDouble(i),
        (r, i) => r.GetBoolean(i),
        (r, i) => r.GetString(i),
        (r, i) => r.GetGuid(i),
        (r, i) => r.GetBytes(i),
        (r, i) => r.GetDateTime(i),
        (r, i) => r.GetDateTimeOffset(i),
        (r, i) => r.GetDateOnly(i),
        (r, i) => r.GetTimeOnly(i),
        (r, i) => r.GetTimeSpan(i),
    ];

    private static object Value(RowReader reader, int ordinal)
    {
        foreach (Func<RowReader, int, object> read in Readers)
        {
            try
            {
                return read(reader, ordinal);
            }
            catch (InvalidCastException) { }
        }
        throw new InvalidCastException($"Column {reader.GetFieldName(ordinal)} reads as none of ReadAsync's types.");
    }
}

/// <summary>The settings of a second source of a <see cref="ServerScope"/>; each starts at the driver's default.</summary>
public sealed class SourceSettings
{
    /// <summary>The pool's size.</summary>
    public int MaximumPoolSize { get; set; } = 100;

    /// <summary>Whether a returned connection is reset before its next rent (PostgreSQL: not <c>NoResetOnClose</c>); SQL Server always is.</summary>
    public bool ConnectionReset { get; set; } = true;

    /// <summary>Whether server error details reach the exception.</summary>
    public bool IncludeErrorDetail { get; set; }

    /// <summary>The sessions' language, on SQL Server alone; the login's when null.</summary>
    public string? Language { get; set; }
}
#endif
