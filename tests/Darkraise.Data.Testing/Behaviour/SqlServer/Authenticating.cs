#if DATA_DRIVER_SQLSERVER
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.SqlServer;

namespace Darkraise.Data.Testing.Behaviour.SqlServer;

public static class Authenticating
{
    // A8: on an integrated entry (the Windows dispatch's Express), Integrated Security with no User ID logs in as the
    // account this process runs under. Every other entry has no Windows login for the runner, so the row returns there.
    public static async Task Sqlserver_authenticating_integrated_login(DatabaseServer server, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(server);
        if (!server.Integrated)
            return;

        SqlServerSourceOptions options = SqlServerServers.Options(server, "integrated");
        options.Pooling = false;
        Check.True(options.IntegratedSecurity && options.UserId is null, "the integrated options carry no User ID");
        string expected = Environment.UserDomainName + "\\" + Environment.UserName;
        await using var source = new SqlServerSource(options);
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            RowReader reader = await connection
                .CreateCommand("SELECT SUSER_SNAME()")
                .ExecuteReaderAsync(cancellationToken)
                .ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                Check.True(await reader.ReadAsync(cancellationToken).ConfigureAwait(false), "SELECT SUSER_SNAME() returns a row");
                string login = reader.GetString(0);
                // Windows account names compare without case; SQL Server spells the domain as the account lookup returns it.
                Check.True(
                    string.Equals(expected, login, StringComparison.OrdinalIgnoreCase),
                    $"SUSER_SNAME() is {login}, expected the runner's account {expected}"
                );
            }
        }
    }
}
#endif
