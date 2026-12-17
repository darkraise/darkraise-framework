using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Darkraise.Data.Drivers.Pooling;

namespace Darkraise.Data.Drivers.SqlServer;

/// <summary>
/// The SQL Server driver's source: opens TDS connections to SQL Server 2022 or 2025 (2016 and 2019 are allowed and
/// untested), from a pool unless <see cref="SqlServerSourceOptions.Pooling"/> is off. Every login is sent under TLS.
/// </summary>
[Experimental("DRDATA001")]
public sealed class SqlServerSource : DatabaseSource
{
    private readonly SqlServerSourceOptions _options;
    private readonly ConnectionPool<SqlServerConnection>? _pool;
    private volatile bool _disposed;

    /// <summary>Creates a source from options, which it copies; a later change to them has no effect.</summary>
    /// <param name="options">The connection options.</param>
    /// <exception cref="ArgumentException">An option is missing or out of range.</exception>
    public SqlServerSource(SqlServerSourceOptions options)
        : base(Checked(options).Limits)
    {
        options = options.Snapshot();
        _options = options;
        if (options.Pooling)
        {
            ServerAddress address = options.Address;
            string name = string.Create(CultureInfo.InvariantCulture, $"{address.Host}:{address.Port}/{options.InitialCatalog}");
            _pool = new ConnectionPool<SqlServerConnection>(
                new ConnectionPoolOptions(
                    name,
                    options.MinPoolSize,
                    options.MaxPoolSize,
                    // Zero in either setting turns pruning off.
                    options.ConnectionIdleTimeout == TimeSpan.Zero
                        ? null
                        : options.ConnectionIdleTimeout,
                    options.ConnectionIdleTimeout == TimeSpan.Zero || options.ConnectionPruningInterval == TimeSpan.Zero
                        ? Timeout.InfiniteTimeSpan
                        : options.ConnectionPruningInterval,
                    // A rent waits at most the Connect Timeout, as an open does; zero waits without a bound.
                    options.ConnectTimeout == TimeSpan.Zero
                        ? Timeout.InfiniteTimeSpan
                        : options.ConnectTimeout,
                    options.Logger,
                    options.TimeForTest
                ),
                new SqlServerPoolDriver(options, name)
            );
        }
    }

    /// <summary>Creates a source from a SqlClient-style connection string.</summary>
    /// <param name="connectionString">The connection string; see <see cref="SqlServerSourceOptions.Parse"/>.</param>
    /// <exception cref="ArgumentException">The string does not parse, or an option is out of range.</exception>
    public SqlServerSource(string connectionString)
        : this(SqlServerSourceOptions.Parse(connectionString)) { }

    internal SqlServerSourceOptions Options => _options;

    // Null with Pooling off.
    internal ConnectionPool<SqlServerConnection>? Pool => _pool;

    /// <inheritdoc/>
    public override async ValueTask<DatabaseConnection> OpenConnectionAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_pool is null)
        {
            return await SqlServerConnection.OpenAsync(_options, cancellationToken).ConfigureAwait(false);
        }

        SqlServerConnection connection = await _pool.RentAsync(cancellationToken).ConfigureAwait(false);
        connection.DateTimeReadKind = DateTimeKind.Unspecified;
        connection.RoundsDecimals = false;
        return new SqlServerLease(connection, _pool);
    }

    /// <inheritdoc/>
    public override async ValueTask DisposeAsync()
    {
        _disposed = true;
        if (_pool is not null)
        {
            await _pool.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static SqlServerSourceOptions Checked(SqlServerSourceOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        if (options.Pooling && options.MaxPoolSize < 1)
        {
            throw new ArgumentException("Max Pool Size is 0; with Pooling on it must be at least 1.", nameof(options));
        }

        return options;
    }
}
