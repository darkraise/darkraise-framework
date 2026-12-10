using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using Darkraise.Data.Drivers.MySql.Protocol;

namespace Darkraise.Data.Drivers.MySql;

// TLS after the server's handshake (spec §3.2): the short SSLRequest, then SslStream over the same socket, then the
// full handshake response under TLS. Certificate failures, a server without TLS and an unreadable SslCa are not
// transient.
[Experimental("DRDATA001")]
internal static class MySqlTls
{
    private const SslProtocols Protocols = SslProtocols.Tls12 | SslProtocols.Tls13;

    // Whether the connection switches to TLS; refuses a server without CLIENT_SSL when the mode requires TLS.
    internal static bool Uses(MySqlSourceOptions options, uint serverCapabilities)
    {
        if (options.SslMode == MySqlSslMode.None)
        {
            return false;
        }

        if ((serverCapabilities & CapabilityFlags.Ssl) != 0)
        {
            return true;
        }

        return options.SslMode == MySqlSslMode.Preferred
            ? false
            : throw new DatabaseConnectionException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The server at {options.Server}:{options.Port} does not offer TLS, which SslMode={options.SslMode.ToString()} requires. "
                )
                    + "Enable TLS on the server, or connect with SslMode=Preferred or SslMode=None to allow a connection without it.",
                isTransient: false,
                outcomeUnknown: false
            );
    }

    // The TLS stream over network, its certificate validated as the options ask; network is disposed with it.
    internal static async ValueTask<Stream> AuthenticateAsync(
        Stream network,
        MySqlSourceOptions options,
        CancellationToken cancellationToken
    )
    {
        X509Certificate2Collection? roots = options.TrustServerCertificate
            ? null
            : CertificateValidation.LoadRoots(options.SslCa, "SslCa");
        SslPolicyErrors rejected = SslPolicyErrors.None;
        bool wasRejected = false;
        var authentication = new SslClientAuthenticationOptions
        {
            TargetHost = options.Server,
            EnabledSslProtocols = Protocols,
            CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
            RemoteCertificateValidationCallback = (_, _, _, errors) =>
            {
                if (Accepts(options, errors))
                {
                    return true;
                }

                rejected = errors;
                wasRejected = true;
                return false;
            },
        };
        if (roots is not null)
        {
            authentication.CertificateChainPolicy = CertificateValidation.ChainPolicy(roots);
        }

        var tls = new SslStream(network, leaveInnerStreamOpen: false);
        try
        {
            await tls.AuthenticateAsClientAsync(authentication, cancellationToken).ConfigureAwait(false);
            return tls;
        }
        catch (Exception e)
        {
            await tls.DisposeAsync().ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (wasRejected)
            {
                throw new DatabaseConnectionException(
                    $"The server's certificate failed validation under SslMode={options.SslMode.ToString()}: {rejected.ToString()}. "
                        + "Set SslCa to the PEM file of the CA that issued it, or Trust Server Certificate=true to accept it "
                        + "without validation. MySqlConnector's SslMode=Required and SslMode=Preferred do not validate the "
                        + "certificate; this driver's do, so a server's default self-signed certificate fails here.",
                    isTransient: false,
                    outcomeUnknown: false,
                    e
                );
            }

            if (e is AuthenticationException)
            {
                throw new DatabaseConnectionException(
                    "The TLS handshake with the server failed.",
                    isTransient: false,
                    outcomeUnknown: false,
                    e
                );
            }

            if (e is IOException)
            {
                throw new DatabaseConnectionException(
                    "The connection to the server broke during the TLS handshake.",
                    isTransient: true,
                    outcomeUnknown: false,
                    e
                );
            }

            throw;
        }
        finally
        {
            // TLS 1.3 has no renegotiation and the driver never asks for one under 1.2, so the roots are done with.
            CertificateValidation.DisposeRoots(roots);
        }
    }

    // VerifyCA checks the chain alone; every other mode that uses TLS checks the chain and the host name.
    private static bool Accepts(MySqlSourceOptions options, SslPolicyErrors errors) =>
        options.TrustServerCertificate
        || CertificateValidation.Validate(errors, checkHostName: options.SslMode != MySqlSslMode.VerifyCA, out _);
}
