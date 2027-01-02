using System.Globalization;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;

namespace Darkraise.Web.Networking;

/// <summary>Says in one sentence why a server's certificate is refused.</summary>
internal static class CertificateFault
{
    private const X509ChainStatusFlags Untrusted =
        X509ChainStatusFlags.UntrustedRoot | X509ChainStatusFlags.PartialChain | X509ChainStatusFlags.ExplicitDistrust;

    public static string Of(string server, X509Certificate2? certificate, SslPolicyErrors errors, X509Chain? chain, DateTime now)
    {
        var faults = X509ChainStatusFlags.NoError;
        foreach (X509ChainStatus status in chain?.ChainStatus ?? [])
            faults |= status.Status;
        return Of(server, certificate, errors, faults, now);
    }

    public static string Of(
        string server,
        X509Certificate2? certificate,
        SslPolicyErrors errors,
        X509ChainStatusFlags faults,
        DateTime now
    )
    {
        server = PageFault.Named(server);
        if (certificate is null || errors.HasFlag(SslPolicyErrors.RemoteCertificateNotAvailable))
            return $"{server} sent no certificate.";
        if (certificate.NotAfter < now)
            return $"The certificate of {server} expired on {Day(certificate.NotAfter)}.";
        if (certificate.NotBefore > now)
            return $"The certificate of {server} is not valid before {Day(certificate.NotBefore)}.";
        if (faults.HasFlag(X509ChainStatusFlags.Revoked))
            return Revoked(server);
        if (errors.HasFlag(SslPolicyErrors.RemoteCertificateNameMismatch))
            return $"The certificate that {server} sent is for another name.";
        if ((faults & Untrusted) != 0)
            return $"The certificate of {server} was not issued by an authority that this computer trusts.";
        if (faults.HasFlag(X509ChainStatusFlags.NotTimeValid))
            return $"A certificate of the authority behind {server} has expired.";
        return $"The certificate of {server} is not valid.";
    }

    public static string Revoked(string server) => $"The certificate of {PageFault.Named(server)} was revoked.";

    private static string Day(DateTime time) => time.ToUniversalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
