using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Darkraise.Data.Drivers.SqlServer.Protocol;

namespace Darkraise.Data.Drivers.SqlServer;

// The Encrypt modes of spec §3.2. Mandatory and Optional negotiate in plaintext pre-login and run TLS inside PRELOGIN
// packets (7.4 framing); Strict (TDS 8.0) runs TLS first on the socket with ALPN tds/8.0. No mode lets LOGIN7 leave
// without TLS. The certificate is validated under every mode unless TrustServerCertificate is set.
[Experimental("DRDATA001")]
internal static class SqlServerTls
{
    internal const uint TdsVersion80 = 0x08000000;

    // TLS 1.3's post-handshake records would land in the plaintext stream of login-only encryption, and offering 1.3
    // inside pre-login hung TDS 7 logins against SQL Server 2022.
    private const SslProtocols FramedProtocols = SslProtocols.Tls12;
    private const SslProtocols StrictProtocols = SslProtocols.Tls12 | SslProtocols.Tls13;

    private static readonly SslApplicationProtocol Tds80 = new("tds/8.0");

    // The pre-login ENCRYPTION value each mode sends; under Strict it is SqlClient's, and the server ignores it.
    internal static EncryptionOption Offer(SqlServerEncrypt mode) =>
        mode == SqlServerEncrypt.Mandatory ? EncryptionOption.On : EncryptionOption.Off;

    internal static uint LoginVersion(SqlServerEncrypt mode) =>
        mode == SqlServerEncrypt.Strict ? TdsVersion80 : Login7.TdsVersion74;

    internal static string VersionName(uint version) => version == TdsVersion80 ? "TDS 8.0" : "TDS 7.4";

    // Under 7.4 framing: whether only LOGIN7 is encrypted. Throws when the answer would leave the login without TLS, or
    // when Mandatory meets an answer other than ENCRYPT_ON or ENCRYPT_REQ.
    internal static bool IsLoginOnly(SqlServerEncrypt mode, EncryptionOption answer, ServerAddress address)
    {
        if (answer is EncryptionOption.On or EncryptionOption.Required)
        {
            return false;
        }

        if (answer == EncryptionOption.Off && mode == SqlServerEncrypt.Optional)
        {
            return true;
        }

        string why =
            answer == EncryptionOption.NotSupported
                ? "does not support encryption, and the driver never sends a login without TLS"
                : "answered that it will not encrypt the session";
        throw new DatabaseConnectionException(
            string.Create(
                CultureInfo.InvariantCulture,
                $"The server at {address.Host}:{address.Port} {why}, which Encrypt={mode.ToString()} refuses."
            ),
            isTransient: false,
            outcomeUnknown: false
        );
    }

    // Runs the client handshake over inner: the framing stream under 7.4 framing, the socket under Strict.
    internal static async ValueTask<SslStream> AuthenticateAsync(
        Stream inner,
        SqlServerSourceOptions options,
        ServerAddress address,
        bool strict,
        CancellationToken cancellationToken
    )
    {
        bool trust = options.TrustServerCertificate;
        X509Certificate2? pinned = trust ? null : LoadPinned(options.ServerCertificate);
        X509Certificate2Collection? roots =
            trust || pinned is not null ? null : CertificateValidation.LoadRoots(options.RootCertificate, "Root Certificate");
        string? rejected = null;
        var authentication = new SslClientAuthenticationOptions
        {
            TargetHost = options.HostNameInCertificate ?? address.Host,
            EnabledSslProtocols = options.TlsProtocolsForTest ?? (strict ? StrictProtocols : FramedProtocols),
            ApplicationProtocols = strict ? [Tds80] : null,
            CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
            RemoteCertificateValidationCallback = (_, certificate, _, errors) =>
            {
                if (trust)
                {
                    return true;
                }

                if (pinned is not null)
                {
                    if (certificate is not null && certificate.GetRawCertData().AsSpan().SequenceEqual(pinned.RawData))
                    {
                        return true;
                    }

                    rejected =
                        "The server's certificate is not the certificate of the ServerCertificate file, which it must equal "
                        + "byte for byte.";
                    return false;
                }

                if (CertificateValidation.Validate(errors, checkHostName: true, out _))
                {
                    return true;
                }

                rejected =
                    $"The server's certificate failed validation: {errors.ToString()}. Set Root Certificate to the PEM file "
                    + "of the CA that issued it, or TrustServerCertificate=true to accept it without validation. "
                    + "SqlClient's Encrypt=Optional does not validate the certificate; this driver validates it under "
                    + "every mode, so the self-signed certificate of a stock server fails here.";
                return false;
            },
        };
        if (roots is not null)
        {
            authentication.CertificateChainPolicy = CertificateValidation.ChainPolicy(roots);
        }

        // The socket outlives the TLS stream under login-only encryption, so the connection disposes both.
        var tls = new SslStream(inner, leaveInnerStreamOpen: true);
        try
        {
            await tls.AuthenticateAsClientAsync(authentication, cancellationToken).ConfigureAwait(false);
            return tls;
        }
        catch (Exception e)
        {
            await tls.DisposeAsync().ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            Exception failure = Failure(e, rejected, strict);
            if (ReferenceEquals(failure, e))
            {
                throw;
            }

            throw failure;
        }
        finally
        {
            CertificateValidation.DisposeRoots(roots);
            pinned?.Dispose();
        }
    }

    private static Exception Failure(Exception e, string? rejected, bool strict)
    {
        if (rejected is not null)
        {
            return new DatabaseConnectionException(rejected, isTransient: false, outcomeUnknown: false, e);
        }

        return e switch
        {
            DatabaseProtocolException => e,
            AuthenticationException => new DatabaseConnectionException(
                "The TLS handshake with the server failed.",
                isTransient: false,
                outcomeUnknown: false,
                e
            ),
            IOException { InnerException: DatabaseProtocolException protocol } => new DatabaseConnectionException(
                protocol.Message,
                isTransient: false,
                outcomeUnknown: false,
                e
            ),
            // A server that refuses TDS 8.0 (SQL Server 2022 on Linux) closes the socket the same way a network break
            // does. Retrying never helps against the first, so under Strict the failure is permanent.
            IOException => new DatabaseConnectionException(
                strict
                    ? "The connection to the server broke during the TLS handshake; a server that does not support TDS 8.0 closes it this way under Encrypt=Strict, so the open is not retried. Use Encrypt=Mandatory with such a server."
                    : "The connection to the server broke during the TLS handshake.",
                isTransient: !strict,
                outcomeUnknown: false,
                e
            ),
            _ => e,
        };
    }

    private static X509Certificate2? LoadPinned(string? path)
    {
        if (path is null)
        {
            return null;
        }

        try
        {
            return X509CertificateLoader.LoadCertificateFromFile(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException)
        {
            throw new DatabaseConnectionException(
                "The ServerCertificate file could not be read as a certificate.",
                isTransient: false,
                outcomeUnknown: false,
                e
            );
        }
    }
}
