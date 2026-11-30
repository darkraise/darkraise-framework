using System.Diagnostics.CodeAnalysis;
using System.Net;

namespace Darkraise.Data.Drivers.Postgres;

/// <summary>
/// One configured PostgreSQL database. Build it from <see cref="PostgresSourceOptions"/> or from a connection string,
/// open connections with <see cref="DatabaseSource.OpenConnectionAsync(CancellationToken)"/>, and dispose it when the
/// application no longer needs the database.
/// </summary>
[Experimental("DRDATA001")]
public sealed class PostgresSource : DatabaseSource
{
    private readonly PostgresSourceOptions _options;
    private volatile bool _disposed;

    /// <summary>Creates a source from options.</summary>
    /// <param name="options">The settings; they are checked here and must not change afterwards.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is null.</exception>
    /// <exception cref="ArgumentException">The options are incomplete or contradict each other; the message names the keywords.</exception>
    public PostgresSource(PostgresSourceOptions options)
        : base(Checked(options).Limits)
    {
        _options = options;
    }

    /// <summary>Creates a source from an Npgsql-style keyword string or a <c>postgresql://</c> URI.</summary>
    /// <param name="connectionString">The connection string or URI.</param>
    /// <exception cref="ArgumentNullException"><paramref name="connectionString"/> is null.</exception>
    /// <exception cref="ArgumentException">The string does not parse or names unsupported settings; the message names the keyword only.</exception>
    public PostgresSource(string connectionString)
        : this(PostgresSourceOptions.Parse(connectionString)) { }

    // Resolves the host to the addresses tried in order; tests replace it.
    internal Func<string, CancellationToken, Task<IPAddress[]>> Resolver { get; set; } = Dns.GetHostAddressesAsync;

    /// <inheritdoc/>
    public override async ValueTask<DatabaseConnection> OpenConnectionAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return await PostgresConnection.OpenAsync(_options, Resolver, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public override ValueTask DisposeAsync()
    {
        _disposed = true;
        return ValueTask.CompletedTask;
    }

    private static PostgresSourceOptions Checked(PostgresSourceOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        return options;
    }
}
