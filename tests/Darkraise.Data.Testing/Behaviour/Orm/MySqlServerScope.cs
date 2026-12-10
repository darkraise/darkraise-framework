#if DATA_DRIVER_MYSQL
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.MySql;
using Darkraise.Data.Testing.Behaviour.MySql;

namespace Darkraise.Data.Testing.Behaviour.Orm;

/// <summary>
/// A MySQL scope: its own database, <c>drt_</c> and 16 lower-case hexadecimal digits, created with the binary default
/// collation <c>utf8mb4_0900_bin</c> so that string comparisons compare as C# does (or, through
/// <see cref="OpenWithServerDefaultCollationAsync"/>, with the server's default), and dropped when disposed.
/// </summary>
public sealed class MySqlServerScope : ServerScope
{
    private readonly DatabaseServer server;
    private readonly string database;
    private readonly MySqlSource source;

    private MySqlServerScope(DatabaseServer server, string database)
    {
        this.server = server;
        this.database = database;
        source = new MySqlSource(SourceOptions(new SourceSettings()));
    }

    public override string Provider => "mysql";

    public override string DatabaseName => database;

    public override DatabaseSource Source => source;

    /// <summary>Opens a scope whose database takes the server's default collation for utf8mb4, not the binary one.</summary>
    public static async Task<ServerScope> OpenWithServerDefaultCollationAsync(
        DatabaseServer server,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(server);
        return await CreateAsync(server, cancellationToken, serverDefaultCollation: true).ConfigureAwait(false);
    }

    internal static async Task<MySqlServerScope> CreateAsync(
        DatabaseServer server,
        CancellationToken cancellationToken,
        bool serverDefaultCollation = false
    )
    {
        // BehaviourIsolationTests recognises a test database by the literal "drt_" prefix.
        string database = "drt_" + RandomNumberGenerator.GetHexString(16, lowercase: true);
        string collation = serverDefaultCollation ? "" : " COLLATE utf8mb4_0900_bin";
        await HomeExecuteAsync(
                server,
                $"CREATE DATABASE `{database}` DEFAULT CHARACTER SET utf8mb4{collation}",
                cancellationToken
            )
            .ConfigureAwait(false);
        return new MySqlServerScope(server, database);
    }

    private protected override DbContextOptionsBuilder<TContext> UseProvider<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TContext
    >(DbContextOptionsBuilder<TContext> builder) => builder.UseMySql(source);

    private protected override DatabaseSource CreateSource(SourceSettings settings) => new MySqlSource(SourceOptions(settings));

    private protected override async ValueTask DisposeScopeAsync()
    {
        await source.DisposeAsync().ConfigureAwait(false);
        await HomeExecuteAsync(server, $"DROP DATABASE IF EXISTS `{database}`", CancellationToken.None).ConfigureAwait(false);
    }

    private MySqlSourceOptions SourceOptions(SourceSettings settings)
    {
        MySqlSourceOptions options = MySqlServers.Options(server);
        options.Database = database;
        options.MaximumPoolSize = settings.MaximumPoolSize;
        options.ConnectionReset = settings.ConnectionReset;
        options.IncludeErrorDetail = settings.IncludeErrorDetail;
        return options;
    }

    // Runs a statement on an unpooled connection to the server's own database, which outlives the scope's.
    private static async Task HomeExecuteAsync(DatabaseServer server, string sql, CancellationToken cancellationToken)
    {
        MySqlSourceOptions options = MySqlServers.Options(server);
        options.Pooling = false;
        await using var home = new MySqlSource(options);
        DatabaseConnection connection = await home.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
            await connection.CreateCommand(sql).ExecuteAsync(cancellationToken).ConfigureAwait(false);
    }
}
#endif
