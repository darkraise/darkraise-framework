using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using Darkraise.Data.Drivers.Pooling;

namespace Darkraise.Data.Drivers.MySql;

/// <summary>
/// One configured MySQL database (MySQL 8.4 and 9.7 are tested; other 8.x and later versions are allowed). Build it
/// from <see cref="MySqlSourceOptions"/> or from a MySqlConnector-style connection string, open connections with
/// <see cref="DatabaseSource.OpenConnectionAsync(CancellationToken)"/>, and dispose it when the application no longer
/// needs the database. With <see cref="MySqlSourceOptions.Pooling"/> on (the default) the source keeps its own pool:
/// disposing a connection returns it there, and disposing the source closes the pool's connections.
/// </summary>
[Experimental("DRDATA001")]
public sealed class MySqlSource : DatabaseSource
{
    private readonly MySqlSourceOptions _options;
    private readonly ConnectionPool<MySqlConnection>? _pool;
    private volatile bool _disposed;

    /// <summary>Creates a source from options.</summary>
    /// <param name="options">The settings; they are checked and copied here, so a later change to them has no effect on the source.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is null.</exception>
    /// <exception cref="ArgumentException">The options are incomplete or contradict each other; the message names the keywords.</exception>
    public MySqlSource(MySqlSourceOptions options)
        : base(Checked(options).Limits)
    {
        // A copy: the caller's options stay settable, and a change to them must not bypass the check above.
        options = options.Snapshot();
        _options = options;
        if (options.Pooling)
        {
            string name = string.Create(CultureInfo.InvariantCulture, $"{options.Server}:{options.Port}/{options.Database}");
            var driver = new MySqlPoolDriver(this, name);
            _pool = new ConnectionPool<MySqlConnection>(
                new ConnectionPoolOptions(
                    name,
                    options.MinimumPoolSize,
                    options.MaximumPoolSize,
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
                    options.Logger
                ),
                driver
            );
            driver.UseMeter(_pool.Meter);
        }
    }

    /// <summary>Creates a source from a MySqlConnector-style keyword string.</summary>
    /// <param name="connectionString">The connection string.</param>
    /// <exception cref="ArgumentNullException"><paramref name="connectionString"/> is null.</exception>
    /// <exception cref="ArgumentException">The string does not parse or names unsupported settings; the message names the keyword only.</exception>
    public MySqlSource(string connectionString)
        : this(MySqlSourceOptions.Parse(connectionString)) { }

    // Resolves the server name to the addresses tried in order; tests replace it.
    internal Func<string, CancellationToken, Task<IPAddress[]>> Resolver { get; set; } = Dns.GetHostAddressesAsync;

    internal MySqlSourceOptions Options => _options;

    // Null with Pooling off.
    internal ConnectionPool<MySqlConnection>? Pool => _pool;

    /// <inheritdoc/>
    /// <remarks>
    /// Opens a connection: the handshake, the login and the session setup. Every failure before the session setup
    /// completes is a <see cref="DatabaseConnectionException"/>, with the server's error as its inner
    /// <see cref="DatabaseServerException"/> when the server refused the connection. With pooling on, the connection
    /// comes from the source's pool, which checks an idle connection without a round trip before handing it out and
    /// discards one the server closed or wrote to while it was idle; disposing it brings it to idle (an unread result
    /// drained, or its query killed, an open transaction rolled back) and returns it. With pooling off, each call opens
    /// a connection and disposing it closes it.
    /// </remarks>
    /// <exception cref="DatabaseTimeoutException">No pooled connection became free within the Connect Timeout; the message names the pool (server, port and database), its maximum size, the connections in use and the callers waiting.</exception>
    public override async ValueTask<DatabaseConnection> OpenConnectionAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_pool is null)
        {
            return await MySqlConnection.OpenAsync(_options, Resolver, cancellationToken).ConfigureAwait(false);
        }

        MySqlConnection connection = await _pool.RentAsync(cancellationToken).ConfigureAwait(false);
        connection.DateTimeReadKind = DateTimeKind.Unspecified;
        connection.RoundsDecimals = false;
        return new MySqlLease(connection, _pool);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Closes the pool's idle connections and fails the callers waiting for one with <see cref="ObjectDisposedException"/>;
    /// connections still rented are closed as they are disposed.
    /// </remarks>
    public override async ValueTask DisposeAsync()
    {
        _disposed = true;
        if (_pool is not null)
        {
            await _pool.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static MySqlSourceOptions Checked(MySqlSourceOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        if (options.Pooling && options.MaximumPoolSize < 1)
        {
            throw new ArgumentException("Maximum Pool Size is 0; with Pooling on it must be at least 1.", nameof(options));
        }

        return options;
    }
}
