using System.Diagnostics.CodeAnalysis;
using System.Net;

namespace Darkraise.Data.Drivers.MySql;

/// <summary>
/// One configured MySQL database (MySQL 8.4 and 9.7 are tested; other 8.x and later versions are allowed). Build it
/// from <see cref="MySqlSourceOptions"/> or from a MySqlConnector-style connection string, open connections with
/// <see cref="DatabaseSource.OpenConnectionAsync(CancellationToken)"/>, and dispose it when the application no longer
/// needs the database.
/// </summary>
[Experimental("DRDATA001")]
public sealed class MySqlSource : DatabaseSource
{
    private readonly MySqlSourceOptions _options;
    private volatile bool _disposed;

    /// <summary>Creates a source from options.</summary>
    /// <param name="options">The settings; they are checked and copied here, so a later change to them has no effect on the source.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is null.</exception>
    /// <exception cref="ArgumentException">The options are incomplete or contradict each other; the message names the keywords.</exception>
    public MySqlSource(MySqlSourceOptions options)
        : base(Checked(options).Limits)
    {
        // A copy: the caller's options stay settable, and a change to them must not bypass the check above.
        _options = options.Snapshot();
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

    /// <inheritdoc/>
    /// <remarks>
    /// Opens a connection: the handshake, the login and the session setup. Every failure before the session setup
    /// completes is a <see cref="DatabaseConnectionException"/>, with the server's error as its inner
    /// <see cref="DatabaseServerException"/> when the server refused the connection.
    /// </remarks>
    public override async ValueTask<DatabaseConnection> OpenConnectionAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return await MySqlConnection.OpenAsync(_options, Resolver, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public override ValueTask DisposeAsync()
    {
        _disposed = true;
        return ValueTask.CompletedTask;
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
