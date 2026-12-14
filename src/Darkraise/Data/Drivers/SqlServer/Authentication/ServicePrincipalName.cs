using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Net.Sockets;

namespace Darkraise.Data.Drivers.SqlServer.Authentication;

// spec §3.2: Server SPN when set, else MSSQLSvc/<canonical host>:<port>, the host being the name DNS returns for the
// Data Source host, and for localhost (which ServerAddress makes of . and (local)) the machine's own DNS name.
[Experimental("DRDATA001")]
internal static class ServicePrincipalName
{
    public static async ValueTask<string> ForAsync(
        SqlServerSourceOptions options,
        ServerAddress address,
        CancellationToken cancellationToken
    )
    {
        if (!string.IsNullOrEmpty(options.ServerSpn))
        {
            return options.ServerSpn;
        }

        string host = await CanonicalHostAsync(address.Host, cancellationToken).ConfigureAwait(false);
        return string.Create(CultureInfo.InvariantCulture, $"MSSQLSvc/{host}:{address.Port}");
    }

    private static async ValueTask<string> CanonicalHostAsync(string host, CancellationToken cancellationToken)
    {
        string name = host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ? Dns.GetHostName() : host;
        try
        {
            return (await Dns.GetHostEntryAsync(name, cancellationToken).ConfigureAwait(false)).HostName;
        }
        catch (SocketException)
        {
            // As SqlClient does: a name DNS cannot resolve is asked for as given, and Kerberos reports it.
            return name;
        }
    }
}
