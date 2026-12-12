using System.Diagnostics.CodeAnalysis;
using System.Net.Security;

namespace Darkraise.Data.Drivers.SqlServer.Authentication;

// The process's own credentials through the Negotiate package (Kerberos, else NTLM), aimed at the server's SPN.
[Experimental("DRDATA001")]
internal sealed class NegotiateAuthenticator(string spn) : IIntegratedAuthenticator
{
    private readonly NegotiateAuthentication _negotiate = new(
        new NegotiateAuthenticationClientOptions { Package = "Negotiate", TargetName = spn }
    );

    public static IIntegratedAuthenticator Create(string spn) => new NegotiateAuthenticator(spn);

    public ReadOnlyMemory<byte> Next(ReadOnlySpan<byte> serverToken, out NegotiateAuthenticationStatusCode status) =>
        _negotiate.GetOutgoingBlob(serverToken, out status);

    public void Dispose() => _negotiate.Dispose();
}
