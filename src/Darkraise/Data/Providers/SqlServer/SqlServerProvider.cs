using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.SqlServer;
using Darkraise.Data.Sql;

namespace Darkraise.Data.Providers.SqlServer;

/// <summary>The SQL Server provider over one source.</summary>
[Experimental("DRDATA001")]
internal sealed class SqlServerProvider(SqlServerSource source, bool managesDatabase = false, bool? splitQuery = null)
    : DatabaseProvider
{
    /// <inheritdoc/>
    public override DatabaseSource Source { get; } = source;

    /// <inheritdoc/>
    public override StoreTypeMapping Mapping => SqlServerStoreTypeMapping.Instance;

    /// <inheritdoc/>
    public override SqlDialect Dialect => SqlServerSqlDialect.Instance;

    /// <inheritdoc/>
    public override string UseCall => "UseSqlServer";

    /// <inheritdoc/>
    public override object ModelKey => typeof(SqlServerProvider);

    /// <inheritdoc/>
    public override DatabaseSchema Schema { get; } = new SqlServerSchema(source);

    /// <inheritdoc/>
    public override bool ManagesDatabase { get; } = managesDatabase;

    /// <inheritdoc/>
    public override bool ChainedSaves => false;

    /// <inheritdoc/>
    public override bool? SplitQuery { get; } = splitQuery;

    // SQL Server 2022.
    private const int MinimumMajorVersion = 16;

    /// <inheritdoc/>
    // Every rent passes here, so it is also where the rent's datetime2 reads become Utc and its decimal reads round to the
    // digits C#'s decimal arithmetic keeps. The login's answer carries the version, so the check sends nothing.
    public override ValueTask CheckServerAsync(DatabaseConnection connection, CancellationToken cancellationToken)
    {
        if (SqlServerConnection.Of(connection) is { } physical)
        {
            CheckVersion(physical.LoginAck.Major, physical.LoginAck.Minor);
            physical.DateTimeReadKind = DateTimeKind.Utc;
            physical.RoundsDecimals = true;
        }

        return default;
    }

    /// <summary>Refuses a server older than the versions the provider is tested on.</summary>
    /// <param name="major">The product's major version, as the server reported it at login.</param>
    /// <param name="minor">The product's minor version.</param>
    /// <exception cref="InvalidOperationException">The server is older than SQL Server 2022.</exception>
    internal static void CheckVersion(int major, int minor)
    {
        if (major >= MinimumMajorVersion)
            return;
        string product = major switch
        {
            15 => " (SQL Server 2019)",
            14 => " (SQL Server 2017)",
            13 => " (SQL Server 2016)",
            _ => "",
        };
        throw new InvalidOperationException(
            string.Create(
                CultureInfo.InvariantCulture,
                $"The server is version {major}.{minor}{product}; UseSqlServer needs version {MinimumMajorVersion} (SQL Server 2022) or later."
            )
        );
    }
}
