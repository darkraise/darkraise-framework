#if DATA_DRIVER_POSTGRES || DATA_DRIVER_MYSQL
using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers;

namespace Darkraise.Data.Testing.Behaviour.Orm;

/// <summary>
/// The server-side home of one provider-neutral row, taken with <c>await using</c>: a PostgreSQL schema (<c>drt_</c> and
/// 16 hexadecimal digits, first on the search path) or a MySQL database of the same name, dropped when disposed.
/// </summary>
public abstract class ServerScope : IAsyncDisposable
{
    private readonly List<DatabaseSource> createdSources = [];
    private bool disposed;

    private protected ServerScope() { }

    /// <summary>The provider of the server: <c>postgres</c> or <c>mysql</c>.</summary>
    public abstract string Provider { get; }

    /// <summary>The database the scope's sources connect to: the server's on PostgreSQL, the scope's own on MySQL.</summary>
    public abstract string DatabaseName { get; }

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
            _ => throw new ArgumentException($"No server scope for the provider {server.Provider}.", nameof(server)),
        };
    }

    /// <summary>Context options over <see cref="Source"/>, after <paramref name="configure"/> has run on the builder.</summary>
    public DbContextOptions<TContext> Options<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TContext
    >(Action<DbContextOptionsBuilder<TContext>>? configure = null)
        where TContext : DbContext
    {
        DbContextOptionsBuilder<TContext> builder = UseProvider(new DbContextOptionsBuilder<TContext>());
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
    public string Ddl(string postgres, string mysql) => Provider == "mysql" ? mysql : postgres;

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
    >(DbContextOptionsBuilder<TContext> builder)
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

    /// <summary>Whether a returned connection is reset before its next rent (PostgreSQL: not <c>NoResetOnClose</c>).</summary>
    public bool ConnectionReset { get; set; } = true;

    /// <summary>Whether server error details reach the exception.</summary>
    public bool IncludeErrorDetail { get; set; }
}
#endif
