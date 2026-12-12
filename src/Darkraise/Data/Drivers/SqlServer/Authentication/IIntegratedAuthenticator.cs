using System.Diagnostics.CodeAnalysis;
using System.Net.Security;

namespace Darkraise.Data.Drivers.SqlServer.Authentication;

// One integrated login's token exchange: an empty server token asks for the first token. Tests replace the production
// NegotiateAuthenticator through SqlServerSourceOptions.AuthenticatorFactory.
[Experimental("DRDATA001")]
internal interface IIntegratedAuthenticator : IDisposable
{
    ReadOnlyMemory<byte> Next(ReadOnlySpan<byte> serverToken, out NegotiateAuthenticationStatusCode status);
}
