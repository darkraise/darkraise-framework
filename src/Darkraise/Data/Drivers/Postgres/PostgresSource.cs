using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using Darkraise.Data.Drivers.Pooling;

namespace Darkraise.Data.Drivers.Postgres;

/// <summary>
/// One configured PostgreSQL database. Build it from <see cref="PostgresSourceOptions"/> or from a connection string,
/// open connections with <see cref="DatabaseSource.OpenConnectionAsync(CancellationToken)"/>, and dispose it when the
/// application no longer needs the database. With <see cref="PostgresSourceOptions.Pooling"/> on (the default) the source
/// keeps its own pool: disposing a connection returns it there, and disposing the source closes the pool's connections.
/// </summary>
[Experimental("DRDATA001")]
public sealed class PostgresSource : DatabaseSource
{
    private readonly PostgresSourceOptions _options;
    private readonly ConnectionPool<PostgresConnection>? _pool;
    private volatile bool _disposed;

    /// <summary>Creates a source from options.</summary>
    /// <param name="options">The settings; they are checked and copied here, so a later change to them has no effect on the source.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is null.</exception>
    /// <exception cref="ArgumentException">The options are incomplete or contradict each other; the message names the keywords.</exception>
    public PostgresSource(PostgresSourceOptions options)
        : base(Checked(options).Limits)
    {
        // A copy: the caller's options stay settable, and a change to them must not bypass the check above.
        options = options.Snapshot();
        _options = options;
        if (options.Pooling)
        {
            string name = string.Create(CultureInfo.InvariantCulture, $"{options.Host}:{options.Port}/{options.Database}");
            _pool = new ConnectionPool<PostgresConnection>(
                new ConnectionPoolOptions(
                    name,
                    options.MinimumPoolSize,
                    options.MaximumPoolSize,
                    // Zero in either setting turns pruning off.
                    options.ConnectionIdleLifetime == TimeSpan.Zero
                        ? null
                        : options.ConnectionIdleLifetime,
                    options.ConnectionIdleLifetime == TimeSpan.Zero || options.ConnectionPruningInterval == TimeSpan.Zero
                        ? Timeout.InfiniteTimeSpan
                        : options.ConnectionPruningInterval,
                    // A rent waits at most the connect Timeout, as an open does; zero waits without a bound.
                    options.Timeout == TimeSpan.Zero
                        ? Timeout.InfiniteTimeSpan
                        : options.Timeout,
                    options.Logger
                ),
                new PostgresPoolDriver(this, name)
            );
        }
    }

    /// <summary>Creates a source from an Npgsql-style keyword string or a <c>postgresql://</c> URI.</summary>
    /// <param name="connectionString">The connection string or URI.</param>
    /// <exception cref="ArgumentNullException"><paramref name="connectionString"/> is null.</exception>
    /// <exception cref="ArgumentException">The string does not parse or names unsupported settings; the message names the keyword only.</exception>
    public PostgresSource(string connectionString)
        : this(PostgresSourceOptions.Parse(connectionString)) { }

    // Resolves the host to the addresses tried in order; tests replace it.
    internal Func<string, CancellationToken, Task<IPAddress[]>> Resolver { get; set; } = Dns.GetHostAddressesAsync;

    internal PostgresSourceOptions Options => _options;

    // Null with Pooling off.
    internal ConnectionPool<PostgresConnection>? Pool => _pool;

    /// <inheritdoc/>
    /// <remarks>
    /// With pooling on, the connection comes from the source's pool, which checks an idle connection before handing it
    /// out; disposing it brings it to idle (an unread result drained or cancelled, an open transaction rolled back) and
    /// returns it, and its next command resets the session's state. With pooling off, each call opens a connection and
    /// disposing it closes it.
    /// </remarks>
    /// <exception cref="DatabaseTimeoutException">No pooled connection became free within the connect Timeout; the message names the pool, its maximum size, the connections in use and the callers waiting.</exception>
    public override async ValueTask<DatabaseConnection> OpenConnectionAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_pool is null)
        {
            return await PostgresConnection.OpenAsync(_options, Resolver, cancellationToken).ConfigureAwait(false);
        }

        PostgresConnection connection = await _pool.RentAsync(cancellationToken).ConfigureAwait(false);
        return new PostgresLease(connection, _pool);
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

    private static PostgresSourceOptions Checked(PostgresSourceOptions options)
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
