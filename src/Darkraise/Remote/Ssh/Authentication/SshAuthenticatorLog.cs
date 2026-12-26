using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Darkraise.Logging;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Remote.Ssh.Authentication;

// What a login logs: each attempt at Debug, with the reason when the server has not judged it, what the agent and the files
// beside a key do on the way there, its success at Information, and a signature with SHA-1 or a short RSA key at Warning.
// No line holds a word of the server or of a prompt, and none tells anything about a secret. The names in a certificate are its
// author's, and are escaped.
[Experimental("DRREMOTE001")]
internal static class SshAuthenticatorLog
{
    private const int MaxPathLength = 1024;

    public static void Attempt(ISshPacketLink link, SshAuthenticationAttempt attempt, SshCertificate? certificate)
    {
        if (!RemoteDiagnostics.IsEnabled(link.Logger, LogLevel.Debug))
        {
            return;
        }

        string what = attempt.KeyFingerprint is null ? attempt.Method : $"{attempt.Method} with the key {attempt.KeyFingerprint}";
        if (certificate is not null)
        {
            what += $" in the certificate '{attempt.CertificateId}'{Validity(certificate, link.Time.GetUtcNow())}";
        }

        string outcome = attempt.Outcome switch
        {
            SshAuthenticationOutcome.NotTried => $"has no verdict. {attempt.WhyNotTried}",
            SshAuthenticationOutcome.NotSigned => $"was not signed by the agent. {attempt.WhyNotTried}",
            SshAuthenticationOutcome.Refused => "was refused.",
            SshAuthenticationOutcome.PartiallyAccepted => "was accepted, and the server wants more.",
            _ => "was accepted.",
        };
        Write(link, $"{what} {outcome}");
    }

    // Whether the agent knows which host it signs for. A key that it holds to certain hosts signs only then.
    public static void AgentConnected(ISshPacketLink link, bool isBound) =>
        Write(
            link,
            isBound
                ? "the SSH agent answered, and its connection is bound to this session."
                : "the SSH agent answered, and its connection is not bound to this session."
        );

    public static void SecurityKeyWaitBegun(ISshPacketLink link, SshPublicKey key) =>
        Write(link, $"waiting for the security key {key.Fingerprint} to sign.");

    public static void SecurityKeyWaitEnded(ISshPacketLink link, SshPublicKey key) =>
        Write(link, $"the wait for the security key {key.Fingerprint} is over.");

    public static void CertificateFilePassedOver(ISshPacketLink link, string path, string why) =>
        Write(link, $"the certificate file {RemoteText.Escape(path, MaxPathLength)} is passed over. {why}");

    // Written as the signed request leaves, whatever the server makes of it.
    public static void SignedWithSha1(ISshPacketLink link, SshPublicKey key)
    {
        if (RemoteDiagnostics.IsEnabled(link.Logger, LogLevel.Warning))
        {
            string message =
                $"Login to {link.Endpoint}: the key {key.Fingerprint} signs with ssh-rsa, which is RSA with the broken hash SHA-1";
            message += SshAlgorithms.IsLegacy(key) ? $", and {SizeOf(key)}" : ".";
            RemoteDiagnostics.Log(link.Logger, LogLevel.Warning, message);
        }
    }

    // For a key that signs with SHA-2. The line above has the size of one that signs with SHA-1.
    public static void SignedWithShortKey(ISshPacketLink link, SshPublicKey key)
    {
        if (RemoteDiagnostics.IsEnabled(link.Logger, LogLevel.Warning))
        {
            string message = $"Login to {link.Endpoint}: the key {key.Fingerprint} signs, and {SizeOf(key)}";
            RemoteDiagnostics.Log(link.Logger, LogLevel.Warning, message);
        }
    }

    private static string SizeOf(SshPublicKey key) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"has {key.KeySize} bits, where an RSA key should have {SshAlgorithms.Modern.MinimumRsaKeySize}."
        );

    public static void Authenticated(ISimpleLogger? logger, RemoteEndpoint endpoint, string method)
    {
        if (RemoteDiagnostics.IsEnabled(logger, LogLevel.Information))
        {
            RemoteDiagnostics.Log(logger, LogLevel.Information, $"Logged in to {endpoint} with the method {method}.");
        }
    }

    // The server has a clock of its own and decides. But the user of a refused certificate wants to hear of the likeliest reason.
    private static string Validity(SshCertificate certificate, DateTimeOffset now) =>
        certificate.ValidAfter is { } start && now < start
            ? string.Create(CultureInfo.InvariantCulture, $", which is not valid before {start:u} by this side's clock,")
        : certificate.ValidBefore is { } end && now >= end
            ? string.Create(CultureInfo.InvariantCulture, $", which expired at {end:u} by this side's clock,")
        : "";

    private static void Write(ISshPacketLink link, string text)
    {
        if (RemoteDiagnostics.IsEnabled(link.Logger, LogLevel.Debug))
        {
            RemoteDiagnostics.Log(link.Logger, LogLevel.Debug, $"Login to {link.Endpoint}: {text}");
        }
    }
}
