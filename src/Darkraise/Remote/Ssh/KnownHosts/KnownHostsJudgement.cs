using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Remote.Ssh.KnownHosts;

// What known_hosts files say, at one moment, about a host that has shown a key and maybe a certificate over it: that it is
// trusted, that it is refused, or neither, and then the application is asked. Trust is decided here and nowhere else.
//
// The order is OpenSSH's. A key that is revoked is refused, the host's own or that of the certificate's authority, whatever
// speaks for it. A certificate counts next, and it needs no key to be known. One that does not count leaves the key to be judged
// on its own, as though it had come without one. A key other than those the host is known by is refused then, unless the
// application wants to be asked about it.
[Experimental("DRREMOTE001")]
internal sealed class KnownHostsJudgement
{
    private readonly KnownHostsFileFinding _finding;
    private readonly HostKeyDecision? _decision;
    private readonly SshHostKeyException? _refusal;

    public KnownHostsJudgement(
        HostKeyContext context,
        KnownHostsFileFinding finding,
        bool asksAboutChangedKeys,
        DateTimeOffset now
    )
    {
        IReadOnlyList<SshPublicKey> authorities = finding.Authorities;
        _finding = finding;
        Status = finding.Status;
        UnreadRevocations = finding.UnreadRevocations;
        HostCertificateProblem? found = finding.CoveredAt is null ? null : context.CheckCertificate(authorities, now);
        bool isVouchedFor = found == HostCertificateProblem.None;
        Problem = isVouchedFor ? null : found;
        if (KnownHostsText.Revoked(context, finding) is { } revoked)
        {
            _refusal = new SshHostKeyException(revoked, context, HostKeyStatus.Revoked) { KnownKeys = [.. KnownKeys] };
        }
        else if (isVouchedFor)
        {
            _decision = HostKeyDecision.AcceptCertificate;
        }
        else if (!context.AllowsBareKey)
        {
            _refusal = new SshHostKeyException(KnownHostsText.CertificateNeeded(context, Problem), context);
        }
        else if (finding.IsKnown)
        {
            _decision = HostKeyDecision.Accept;
        }
        else if (Status == HostKeyStatus.Changed && !asksAboutChangedKeys)
        {
            _refusal = Refused(context, Problem);
        }

        // The authority that vouches for the key, or else one that counts, or else any that shows that the host is covered.
        AuthorityAt =
            isVouchedFor ? finding.WhereAuthority(context.Certificate!.Authority)
            : authorities.Count > 0 ? finding.WhereAuthority(authorities[0])
            : finding.CoveredAt;
    }

    // What is known of the key on its own.
    public HostKeyStatus Status { get; }

    public IReadOnlyList<SshPublicKey> KnownKeys => _finding.Keys;

    // File and line of each line that should revoke a key for the host and cannot be read.
    public IReadOnlyList<string> UnreadRevocations { get; }

    // Why the certificate does not count, null when no line names an authority for the host, or when one vouches for the key.
    // Where none of those that are named counts, a certificate has an untrusted authority.
    public HostCertificateProblem? Problem { get; }

    // File and line of the authority that vouches for the key. When none does, those of the first one that counts, or else of the
    // first line that names one for the host. Null when no line does.
    public string? AuthorityAt { get; }

    public bool IsTrustedByCertificate => _decision == HostKeyDecision.AcceptCertificate;

    // Reads each file once. A file that cannot be read makes no host unknown, and nobody is asked then.
    public static async Task<KnownHostsJudgement> ReadAsync(
        IEnumerable<KnownHostsFile> files,
        HostKeyContext context,
        bool asksAboutChangedKeys,
        TimeProvider time,
        CancellationToken cancellationToken
    )
    {
        var finding = new KnownHostsFileFinding(context.Endpoint, context.Key);
        foreach (KnownHostsFile file in files)
        {
            try
            {
                await file.ReadAsync(finding, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception error) when (KnownHostsFileStorage.IsFailure(error))
            {
                throw new SshHostKeyException(KnownHostsText.Unreadable(context, file, error), context, status: null, error);
            }
        }

        return new KnownHostsJudgement(context, finding, asksAboutChangedKeys, time.GetUtcNow());
    }

    // The decision, or null when the application has to be asked. What is refused is thrown.
    public HostKeyDecision? Settle() => _refusal is null ? _decision : throw _refusal;

    // The refusal of a key that is not trusted, for a connect that has shown it with a certificate of its own, maybe.
    public SshHostKeyException Refused(HostKeyContext context, HostCertificateProblem? problem) =>
        new(KnownHostsText.NotAccepted(context, _finding, problem), context, Status) { KnownKeys = [.. KnownKeys] };

    // Whether the application has to be asked, and is asked what it was asked with these two.
    public bool IsQuestion(HostKeyStatus status, HostCertificateProblem? problem) =>
        _refusal is null && _decision is null && Status == status && Problem == problem;
}
