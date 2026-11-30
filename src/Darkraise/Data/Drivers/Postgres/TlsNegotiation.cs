using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Darkraise.Data.Drivers.Postgres.Protocol;

namespace Darkraise.Data.Drivers.Postgres;

// Sends SSLRequest unless the mode is Disable and, when the server accepts, puts TLS over the socket's stream. The
// one-byte answer is read with a one-byte buffer: the byte after it is the server's first TLS record, which only
// SslStream may read. Certificate failures, a refused TLS and an unreadable Root Certificate are not transient.
[Experimental("DRDATA001")]
internal static class TlsNegotiation
{
    // The stream the connection speaks the protocol over, and whether it is TLS.
    internal static async ValueTask<(Stream Stream, bool OverTls)> NegotiateAsync(
        Stream network,
        PostgresSourceOptions options,
        CancellationToken cancellationToken
    )
    {
        if (options.SslMode == PostgresSslMode.Disable)
        {
            return (network, false);
        }

        byte answer = await RequestAsync(network, options, cancellationToken).ConfigureAwait(false);
        switch (answer)
        {
            case (byte)'S':
                return (await AuthenticateAsync(network, options, cancellationToken).ConfigureAwait(false), true);
            case (byte)'N' when options.SslMode == PostgresSslMode.Prefer:
                return (network, false);
            case (byte)'N':
                throw new DatabaseConnectionException(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"The server at {options.Host}:{options.Port} does not accept TLS, which SSL Mode={options.SslMode.ToString()} requires. "
                    )
                        + "Enable TLS on the server, or connect with SSL Mode=Prefer or SSL Mode=Disable to allow a connection without it.",
                    isTransient: false,
                    outcomeUnknown: false
                );
            default:
                throw new DatabaseProtocolException(
                    "The server answered SSLRequest with a byte other than S or N; it may not be a PostgreSQL server."
                );
        }
    }

    // True when the validation the options ask for accepts the certificate with these errors.
    private static bool Accepts(PostgresSourceOptions options, SslPolicyErrors errors) =>
        options.TrustServerCertificate
        || (
            options.SslMode == PostgresSslMode.VerifyCA
                ? (errors & ~SslPolicyErrors.RemoteCertificateNameMismatch) == SslPolicyErrors.None
                : errors == SslPolicyErrors.None
        );

    private static async ValueTask<byte> RequestAsync(
        Stream network,
        PostgresSourceOptions options,
        CancellationToken cancellationToken
    )
    {
        using var writer = new MessageWriter();
        writer.WriteSslRequest();
        byte[] answer = new byte[1];
        int read;
        try
        {
            options.WriteObserver?.Invoke(writer.Written);
            await network.WriteAsync(writer.Written, cancellationToken).ConfigureAwait(false);
            await network.FlushAsync(cancellationToken).ConfigureAwait(false);
            read = await network.ReadAsync(answer, cancellationToken).ConfigureAwait(false);
        }
        catch (IOException e)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw new DatabaseConnectionException(
                "The connection to the server broke while asking it for TLS.",
                isTransient: true,
                outcomeUnknown: false,
                e
            );
        }

        return read == 1
            ? answer[0]
            : throw new DatabaseConnectionException(
                "The server closed the connection instead of answering SSLRequest.",
                isTransient: false,
                outcomeUnknown: false
            );
    }

    private static async ValueTask<Stream> AuthenticateAsync(
        Stream network,
        PostgresSourceOptions options,
        CancellationToken cancellationToken
    )
    {
        X509Certificate2Collection? roots =
            options.TrustServerCertificate || options.RootCertificate is null ? null : LoadRoots(options.RootCertificate);
        SslPolicyErrors rejected = SslPolicyErrors.None;
        bool wasRejected = false;
        var authentication = new SslClientAuthenticationOptions
        {
            TargetHost = options.Host,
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
            var policy = new X509ChainPolicy
            {
                TrustMode = X509ChainTrustMode.CustomRootTrust,
                RevocationMode = X509RevocationMode.NoCheck,
            };
            policy.CustomTrustStore.AddRange(roots);
            authentication.CertificateChainPolicy = policy;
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
                    $"The server's certificate failed validation under SSL Mode={options.SslMode.ToString()}: {rejected.ToString()}. "
                        + "Set Root Certificate to the PEM file of the CA that issued it, or Trust Server Certificate=true to "
                        + "accept it without validation.",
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
            // PostgreSQL 9.5 and later never renegotiate, so the roots are not needed after the handshake.
            if (roots is not null)
            {
                foreach (X509Certificate2 root in roots)
                {
                    root.Dispose();
                }
            }
        }
    }

    private static X509Certificate2Collection LoadRoots(string path)
    {
        var roots = new X509Certificate2Collection();
        try
        {
            roots.ImportFromPemFile(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException)
        {
            throw new DatabaseConnectionException(
                "The Root Certificate file could not be read as PEM certificates.",
                isTransient: false,
                outcomeUnknown: false,
                e
            );
        }

        return roots.Count > 0
            ? roots
            : throw new DatabaseConnectionException(
                "The Root Certificate file holds no PEM certificate.",
                isTransient: false,
                outcomeUnknown: false
            );
    }
}
