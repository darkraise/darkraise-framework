using System.Diagnostics.CodeAnalysis;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Darkraise.Data.Drivers;

// The server-certificate checks every driver's TLS shares: the trust roots (the system store, or the certificates of a
// PEM file, which then replace it) and the policy errors each mode accepts. Each driver keeps its own TLS request, its
// SSL-mode switch and its keyword names, which it passes in for the messages. Revocation is never checked.
[Experimental("DRDATA001")]
internal static class CertificateValidation
{
    // The certificates of the PEM file, or null for the system store when pemPath is null. The caller disposes them
    // (DisposeRoots) once the handshake is over. keyword names the setting in the driver's connection string.
    internal static X509Certificate2Collection? LoadRoots(string? pemPath, string keyword)
    {
        if (pemPath is null)
        {
            return null;
        }

        var roots = new X509Certificate2Collection();
        try
        {
            roots.ImportFromPemFile(pemPath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException)
        {
            throw new DatabaseConnectionException(
                $"The {keyword} file could not be read as PEM certificates.",
                isTransient: false,
                outcomeUnknown: false,
                e
            );
        }

        return roots.Count > 0
            ? roots
            : throw new DatabaseConnectionException(
                $"The {keyword} file holds no PEM certificate.",
                isTransient: false,
                outcomeUnknown: false
            );
    }

    // The chain policy that trusts only the given roots; the TLS stream builds the server's chain under it, so the
    // errors its validation callback receives already reflect them.
    internal static X509ChainPolicy ChainPolicy(X509Certificate2Collection roots)
    {
        var policy = new X509ChainPolicy
        {
            TrustMode = X509ChainTrustMode.CustomRootTrust,
            RevocationMode = X509RevocationMode.NoCheck,
        };
        policy.CustomTrustStore.AddRange(roots);
        return policy;
    }

    // True when the certificate is accepted: every error but a host-name mismatch counts, and that one only when
    // checkHostName is set. remaining holds the errors that count.
    internal static bool Validate(SslPolicyErrors errors, bool checkHostName, out SslPolicyErrors remaining)
    {
        remaining = checkHostName ? errors : errors & ~SslPolicyErrors.RemoteCertificateNameMismatch;
        return remaining == SslPolicyErrors.None;
    }

    internal static void DisposeRoots(X509Certificate2Collection? roots)
    {
        if (roots is null)
        {
            return;
        }

        foreach (X509Certificate2 root in roots)
        {
            root.Dispose();
        }
    }
}
