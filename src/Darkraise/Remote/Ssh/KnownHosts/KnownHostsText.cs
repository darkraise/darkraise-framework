using System.Diagnostics.CodeAnalysis;
using Darkraise.Logging;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Remote.Ssh.KnownHosts;

// What a verifier writes into its exceptions and into the log.
//
// Everything in a certificate is a claim of whoever sent it until its authority is known and its signature is verified. So the
// sentences say what a certificate names, never who issued it, and quote none of its texts. A key type and a fingerprint need no
// escaping: a type is printable US-ASCII, or there is no SshPublicKey.
[Experimental("DRREMOTE001")]
internal static class KnownHostsText
{
    public static string Unreadable(HostKeyContext context, KnownHostsFile file, Exception error) =>
        $"The host key of {context.Endpoint}, {Describe(context)}, was refused: "
        + $"{RemoteText.EscapePath(file.Path)} could not be read ({error.GetType().Name}).";

    // Null when nothing is revoked, neither the host's key nor that of the authority its certificate names.
    public static string? Revoked(HostKeyContext context, KnownHostsFileFinding finding)
    {
        if (finding.RevokedAt is { } keyAt)
        {
            return $"The host key of {context.Endpoint}, {Describe(context)}, is revoked by {keyAt}.{KnownBy(finding)}";
        }

        return context.Certificate is { } certificate && finding.WhereRevoked(certificate.Authority) is { } authorityAt
            ? $"The host key of {context.Endpoint}, {Describe(context)}, was refused: its certificate names the authority "
                + $"{Describe(certificate.Authority)}, which is revoked by {authorityAt}.{KnownBy(finding)}"
            : null;
    }

    // For a connection that is to go by certificates alone.
    public static string CertificateNeeded(HostKeyContext context, HostCertificateProblem? problem)
    {
        string reason = problem switch
        {
            null => "no authority in the known_hosts files covers the host",
            HostCertificateProblem.Missing => "it has shown none",
            { } other => $"the one it has shown does not count: {context.Explain(other)}",
        };
        return $"The host key of {context.Endpoint}, {Describe(context)}, was refused: "
            + $"this connection takes only a certificate from the host, and {reason}.";
    }

    public static string NotAccepted(HostKeyContext context, KnownHostsFileFinding finding, HostCertificateProblem? problem)
    {
        string known = finding.Status == HostKeyStatus.Changed ? "known by other keys" : "not known";
        string certificate = problem switch
        {
            null => "",
            HostCertificateProblem.Missing => " An authority covers the host, which has shown no certificate.",
            { } other =>
                $" An authority covers the host, but the certificate it has shown does not count: {context.Explain(other)}.",
        };
        return $"The host {context.Endpoint} is {known} and has shown {Describe(context)}, which was not accepted."
            + $"{KnownBy(finding)}{certificate}";
    }

    public static void LogNotStored(ISimpleLogger? logger, HostKeyContext context, KnownHostsFile file, Exception error) =>
        RemoteDiagnostics.Log(
            logger,
            LogLevel.Warning,
            $"The host key of {context.Endpoint}, {Describe(context)}, is accepted once: "
                + $"{RemoteText.EscapePath(file.Path)} could not be written.",
            error
        );

    // For a connect that takes the answer of another one, so that it asks nobody itself.
    public static void LogWaiting(ISimpleLogger? logger, HostKeyContext context) =>
        RemoteDiagnostics.Log(
            logger,
            LogLevel.Debug,
            $"A connect to {context.Endpoint} waits for the answer to the question that another one has asked about "
                + $"{Describe(context)}."
        );

    // The lines that should have revoked something, and what came of the certificate that the host has shown. What the
    // certificate says is logged by the transport.
    public static void LogJudged(ISimpleLogger? logger, HostKeyContext context, KnownHostsJudgement judgement)
    {
        foreach (string place in judgement.UnreadRevocations)
        {
            RemoteDiagnostics.Log(
                logger,
                LogLevel.Warning,
                $"{place} should revoke a key for {context.Endpoint} and revokes none, because what it holds cannot be read."
            );
        }

        if (judgement.IsTrustedByCertificate)
        {
            RemoteDiagnostics.Log(
                logger,
                LogLevel.Debug,
                $"The certificate of {context.Endpoint} is trusted by {judgement.AuthorityAt}."
            );
        }
        else if (judgement.Problem == HostCertificateProblem.Missing)
        {
            RemoteDiagnostics.Log(
                logger,
                LogLevel.Debug,
                $"{context.Endpoint} has shown no certificate, although {judgement.AuthorityAt} names an authority for it."
            );
        }
        else if (judgement.Problem is { } problem)
        {
            RemoteDiagnostics.Log(
                logger,
                LogLevel.Warning,
                $"The certificate that {context.Endpoint} has shown does not count, although {judgement.AuthorityAt} names an "
                    + $"authority for it: {context.Explain(problem)}."
            );
        }
    }

    // Every key the host is known by, with every place that holds it. Empty when there is none.
    private static string KnownBy(KnownHostsFileFinding finding) =>
        finding.Keys.Count == 0
            ? ""
            : " It is known by "
                + string.Join(", ", finding.Keys.Select(key => $"{Describe(key)} ({string.Join(", ", finding.WhereKnown(key))})"))
                + ".";

    private static string Describe(HostKeyContext context) => Describe(context.Key);

    private static string Describe(SshPublicKey key) => $"{key.KeyType} {key.Fingerprint}";
}
