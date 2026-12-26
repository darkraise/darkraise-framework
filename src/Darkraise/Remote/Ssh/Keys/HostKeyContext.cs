using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;

namespace Darkraise.Remote.Ssh.Keys;

/// <summary>A key that a host has shown, for an <see cref="IHostKeyVerifier"/> to judge.</summary>
/// <remarks>
/// A verifier that asks another one, about an alias of the host say, passes on <c>context with { Endpoint = alias }</c>, which
/// keeps everything else the context holds.
/// </remarks>
/// <param name="Endpoint">
/// The host the key belongs to and the port it was reached on, as the application named them. Where an <c>ssh_config</c> file
/// gives the host a <c>HostKeyAlias</c> and an <c>SshHostResolver</c> has read it, it is the alias with port 22, under which the
/// key is looked up and stored.
/// </param>
/// <param name="Key">The key. The host has proved that it holds the private half.</param>
/// <exception cref="ArgumentNullException"><paramref name="Endpoint"/> or <paramref name="Key"/> is null.</exception>
[Experimental("DRREMOTE001")]
public sealed record HostKeyContext(RemoteEndpoint Endpoint, SshPublicKey Key)
{
    /// <summary>
    /// The host the key belongs to and the port it was reached on, as the application named them. Where an <c>ssh_config</c> file
    /// gives the host a <c>HostKeyAlias</c> and an <c>SshHostResolver</c> has read it, it is the alias with port 22, under which
    /// the key is looked up and stored.
    /// </summary>
    /// <exception cref="ArgumentNullException">The value is null.</exception>
    public RemoteEndpoint Endpoint
    {
        get;
        init => field = Require(value, nameof(Endpoint));
    } = Require(Endpoint, nameof(Endpoint));

    /// <summary>
    /// The key, also for a host that showed a certificate: then it is the certified one. The host has proved that it holds the
    /// private half.
    /// </summary>
    /// <exception cref="ArgumentNullException">The value is null.</exception>
    public SshPublicKey Key
    {
        get;
        init => field = Require(value, nameof(Key));
    } = Require(Key, nameof(Key));

    /// <summary>The fingerprint of <see cref="Key"/>, to show to a person.</summary>
    public string Fingerprint => Key.Fingerprint;

    /// <summary>
    /// What the host showed for <see cref="Key"/>, or null when it showed the key alone. It says nothing about the host until
    /// <see cref="CheckCertificate"/> has found no problem with it: anybody can write a certificate.
    /// </summary>
    public SshCertificate? Certificate { get; init; }

    /// <summary>
    /// How the host signed, to prove that it holds the private half of <see cref="Key"/>. A connection always says it. Null when
    /// whoever made the context did not.
    /// </summary>
    /// <remarks>
    /// <see cref="SshSignatureAlgorithm.RsaSha1"/> is broken, and a person who is asked about the key should learn that the host
    /// has nothing better, or that somebody in between wants it so.
    /// </remarks>
    public SshSignatureAlgorithm? HostKeyAlgorithm { get; init; }

    // What the connection asks of an authority, and whether it takes a key of this type without a certificate. The transport
    // fills them in, and a copy of the context keeps them.
    internal IReadOnlyList<SshSignatureAlgorithm> AuthoritySignatures { get; init; } = SshSignatureAlgorithms.ForCertificates;

    internal int MinimumRsaKeySize { get; init; } = 2048;

    internal bool AllowsBareKey { get; init; } = true;

    /// <summary>
    /// Whether one of the authorities vouches for <see cref="Key"/> at <see cref="Endpoint"/>: by a certificate over this very
    /// key, for hosts, valid now, that names the host and holds no critical option.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A verifier that finds no problem answers <see cref="HostKeyDecision.AcceptCertificate"/>. With a problem it has the key
    /// alone to go by, and a person who is asked about the key should learn of the problem.
    /// </para>
    /// <para>
    /// A host that has a key and a certificate shows the certificate only to a verifier that names its type in
    /// <see cref="IHostKeyVerifier.GetKnownKeyTypesAsync"/>: <see cref="SshCertificate.KeyTypes"/> are all of them.
    /// </para>
    /// <para>
    /// The name of the host is compared without regard to case with each of the certificate's principals, in which <c>*</c>
    /// stands for any run of characters, dots included, and <c>?</c> for one. An address is compared in its canonical form. The
    /// port counts for nothing.
    /// </para>
    /// <para>
    /// It knows of no revocation. Whoever keeps a list of revoked keys refuses a revoked <see cref="Key"/> first, whatever its
    /// certificate says, and leaves revoked authorities out of <paramref name="authorities"/>.
    /// </para>
    /// </remarks>
    /// <param name="authorities">The keys that are trusted to certify this host.</param>
    /// <param name="now">The present time.</param>
    /// <returns>
    /// <see cref="HostCertificateProblem.None"/> when an authority vouches for the key, else the first problem that the check
    /// meets.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="authorities"/> is null.</exception>
    public HostCertificateProblem CheckCertificate(IReadOnlyList<SshPublicKey> authorities, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(authorities);
        if (Certificate is not { } certificate || certificate.Key != Key)
        {
            return HostCertificateProblem.Missing;
        }

        // A bound that the certificate does not have is null, which no time is before or after.
        return !authorities.Contains(certificate.Authority) ? HostCertificateProblem.UntrustedAuthority
            : !AllowsSignatureOf(certificate) ? HostCertificateProblem.AlgorithmNotAllowed
            : certificate.Role != SshCertificateRole.Host ? HostCertificateProblem.NotForHosts
            : now < certificate.ValidAfter ? HostCertificateProblem.NotYetValid
            : now >= certificate.ValidBefore ? HostCertificateProblem.Expired
            : !NamesHost(certificate) ? HostCertificateProblem.WrongHost
            : certificate.CriticalOptions.Count > 0 ? HostCertificateProblem.CriticalOption
            : HostCertificateProblem.None;
    }

    // What is wrong with the certificate, as a clause about it. It says what the certificate names, never who issued it, and
    // quotes none of its texts: all of that is a claim until the authority is known and its signature verified.
    internal string Explain(HostCertificateProblem problem) =>
        problem switch
        {
            HostCertificateProblem.Missing => "there is none over this key",
            HostCertificateProblem.UntrustedAuthority => "it names an authority that is not trusted for the host",
            HostCertificateProblem.AlgorithmNotAllowed =>
                "its signature could not be verified, or the authority signed in a way that is not allowed here",
            HostCertificateProblem.NotForHosts => "it is the certificate of a user",
            HostCertificateProblem.NotYetValid => $"it is not valid before {Moment(Certificate?.ValidAfter)}",
            HostCertificateProblem.Expired => $"it was valid until {Moment(Certificate?.ValidBefore)}",
            HostCertificateProblem.WrongHost => "it is not for a host of this name",
            HostCertificateProblem.CriticalOption => "it holds a critical option, and none is defined for hosts",
            _ => problem.ToString(),
        };

    // In UTC, as in 2026-12-23 14:05:00Z.
    private static string Moment(DateTimeOffset? moment) => moment?.ToString("u", CultureInfo.InvariantCulture) ?? "";

    private static T Require<T>(T value, string name)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(value, name);
        return value;
    }

    private bool AllowsSignatureOf(SshCertificate certificate) =>
        certificate.AuthorityAlgorithm is { } algorithm
        && AuthoritySignatures.Contains(algorithm)
        && (
            algorithm is not (SshSignatureAlgorithm.RsaSha512 or SshSignatureAlgorithm.RsaSha256)
            || certificate.Authority.KeySize >= MinimumRsaKeySize
        );

    // Whether one of the certificate's principals is this host.
    internal bool NamesHost(SshCertificate certificate)
    {
        string host = CanonicalHost();
        foreach (string principal in certificate.Principals)
        {
            if (RemotePattern.Matches(host, principal, ignoreCase: true))
            {
                return true;
            }
        }

        return false;
    }

    // The zone of an address stays as the application wrote it: .NET makes a number of an interface's name, which may be another
    // one when the system has started again.
    private string CanonicalHost()
    {
        if (Endpoint.Address is not { } address)
        {
            return Endpoint.Host;
        }

        int zone = Endpoint.Host.IndexOf('%');
        string text = new IPAddress(address.GetAddressBytes()).ToString();
        return zone < 0 ? text : text + Endpoint.Host[zone..].TrimEnd(']');
    }
}
