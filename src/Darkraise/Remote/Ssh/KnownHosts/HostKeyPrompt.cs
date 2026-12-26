using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Remote.Ssh.KnownHosts;

/// <summary>
/// The question of a <see cref="KnownHostsVerifier"/> whether to accept a key that is not known to be the host's.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="HostKeyStatus.Unknown"/> is a first contact, at which a person compares the fingerprint with one they have from
/// somewhere else. The other case comes only with <see cref="KnownHostsVerifier.AsksAboutChangedKeys"/>:
/// <see cref="HostKeyStatus.Changed"/> means that the host is known and shows another key now. This is what an
/// attack looks like: whoever sits between this side and the host can only show a key of their own. Say so, show the known keys
/// beside the new one, and never present it as a first contact or make accepting it the easy answer.
/// </para>
/// <para>
/// A third thing deserves a second look: <see cref="CertificateProblem"/>. When it is not null, an authority of the application
/// covers the host, so the host should have shown a certificate that settles the question, and it has not. A callback that
/// accepts new hosts by itself looks at it first and does not accept such a host: whoever has no certificate of the authority
/// shows just this.
/// </para>
/// <para>
/// An application can make a prompt itself, to test its own callback. Two are equal only when they share the same list objects:
/// lists that hold the same are not equal. Compare the lists themselves.
/// </para>
/// </remarks>
/// <param name="Context">The host and the key it has shown.</param>
/// <param name="Status"><see cref="HostKeyStatus.Unknown"/> or <see cref="HostKeyStatus.Changed"/>.</param>
/// <param name="KnownKeys">
/// Every key the host is known by, whatever its type, from all files of the verifier. Empty for a host that is not known.
/// </param>
/// <exception cref="ArgumentNullException">
/// <paramref name="Context"/> or <paramref name="KnownKeys"/> is null.
/// </exception>
/// <exception cref="ArgumentOutOfRangeException"><paramref name="Status"/> is another one than the two.</exception>
[Experimental("DRREMOTE001")]
public sealed record HostKeyPrompt(HostKeyContext Context, HostKeyStatus Status, IReadOnlyList<SshPublicKey> KnownKeys)
{
    /// <summary>The host and the key it has shown.</summary>
    /// <exception cref="ArgumentNullException">The value is null.</exception>
    public HostKeyContext Context
    {
        get;
        init => field = Require(value, nameof(Context));
    } = Require(Context, nameof(Context));

    /// <summary>
    /// <see cref="HostKeyStatus.Unknown"/> for a first contact, <see cref="HostKeyStatus.Changed"/> for what looks like an
    /// attack.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is another one than the two.</exception>
    public HostKeyStatus Status
    {
        get;
        init => field = RequireOpen(value, nameof(Status));
    } = RequireOpen(Status, nameof(Status));

    /// <summary>
    /// Every key the host is known by, whatever its type, from all files of the verifier. Empty for a host that is not known.
    /// </summary>
    /// <exception cref="ArgumentNullException">The value is null.</exception>
    public IReadOnlyList<SshPublicKey> KnownKeys
    {
        get;
        init => field = [.. Require(value, nameof(KnownKeys))];
    } = [.. Require(KnownKeys, nameof(KnownKeys))];

    /// <summary>
    /// What is wrong with the certificate of a host that an authority of the files covers, the
    /// <see cref="HostKeyContext.Certificate"/> of <see cref="Context"/>: <see cref="HostCertificateProblem.Missing"/> when it
    /// showed none. Null, the default, when no authority covers the host: then nobody vouches for the key, and a certificate
    /// would say nothing. An authority that is revoked, or whose signatures cannot be checked, vouches for no host but still
    /// covers it.
    /// </summary>
    /// <remarks>
    /// What a certificate says is worth no more than its signature. With
    /// <see cref="HostCertificateProblem.UntrustedAuthority"/> and <see cref="HostCertificateProblem.AlgorithmNotAllowed"/>
    /// nobody the application trusts vouches for any of it, <see cref="SshCertificate.Authority"/> included: do not show it as
    /// issued by that authority.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The value is <see cref="HostCertificateProblem.None"/>, or none of the enumeration.
    /// </exception>
    public HostCertificateProblem? CertificateProblem
    {
        get;
        init => field = RequireProblem(value, nameof(CertificateProblem));
    }

    private static T Require<T>(T value, string name)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(value, name);
        return value;
    }

    // Nobody is asked about a key that is trusted or revoked.
    private static HostKeyStatus RequireOpen(HostKeyStatus value, string name) =>
        value is HostKeyStatus.Unknown or HostKeyStatus.Changed
            ? value
            : throw new ArgumentOutOfRangeException(name, value, "A prompt is about an unknown or a changed key.");

    // Nobody is asked about a host whose certificate has no problem.
    private static HostCertificateProblem? RequireProblem(HostCertificateProblem? value, string name) =>
        value is { } problem && (problem == HostCertificateProblem.None || !Enum.IsDefined(problem))
            ? throw new ArgumentOutOfRangeException(name, value, "The value is no problem that a certificate can have.")
            : value;
}
