using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Cryptography;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Remote.Ssh.Transport;

/// <summary>
/// The algorithms an SSH connection may use, each kind in the order of preference. Of each list the first one that the server
/// has too is used; a server that has none of them is refused with an <see cref="SshAlgorithmException"/> that names both lists.
/// </summary>
/// <remarks>
/// <para>
/// A new object holds what <see cref="Modern"/> holds, so an initializer that sets one list leaves the others whole:
/// </para>
/// <code>
/// var algorithms = new SshAlgorithms { Ciphers = [SshCipherAlgorithm.Aes256Gcm] };
/// </code>
/// <para>
/// A list is copied and checked when it is set: it has no algorithm twice, and at least one unless its own documentation says
/// that it may be empty.
/// </para>
/// <para>
/// <see cref="HostCertificates"/>, <see cref="AuthoritySignatures"/> and <see cref="UserCertificates"/> are null unless they are
/// set, and follow the lists of keys then: whoever narrows <see cref="HostKeys"/> narrows what is taken in a certificate too.
/// <see cref="SshSignatureAlgorithm.RsaSha1"/> goes with no certificate, whichever list names it.
/// </para>
/// <para>
/// The enumerations also have the algorithms that <see cref="Legacy"/> alone holds, and a later version may add some. So name
/// the members of a list one by one, or start from those of <see cref="Modern"/>, and never fill it with all values of an
/// enumeration.
/// </para>
/// <para>
/// Two are equal only when they share the same list objects: lists that hold the same are not equal. Compare the lists
/// themselves.
/// </para>
/// </remarks>
[Experimental("DRREMOTE001")]
public sealed record SshAlgorithms
{
    // The type of an RSA key, whatever it signs with.
    internal const string RsaKeyType = "ssh-rsa";

    private const int SmallestRsaKeySize = 1024;
    private const int LargestRsaKeySize = 16_384;

    // What Modern holds, written out: an algorithm that the enums gain later does not enter it by itself. The lists stand above
    // Modern, because static members are set in the order of the text.
    private static readonly IReadOnlyList<SshKeyExchangeAlgorithm> ModernKeyExchanges =
    [
        SshKeyExchangeAlgorithm.MLKem768X25519Sha256,
        SshKeyExchangeAlgorithm.Curve25519Sha256,
        SshKeyExchangeAlgorithm.Curve25519Sha256LibSsh,
        SshKeyExchangeAlgorithm.EcdhNistP256,
        SshKeyExchangeAlgorithm.EcdhNistP384,
        SshKeyExchangeAlgorithm.EcdhNistP521,
    ];

    private static readonly IReadOnlyList<SshSignatureAlgorithm> ModernHostKeys =
    [
        SshSignatureAlgorithm.Ed25519,
        SshSignatureAlgorithm.EcdsaNistP256,
        SshSignatureAlgorithm.EcdsaNistP384,
        SshSignatureAlgorithm.EcdsaNistP521,
        SshSignatureAlgorithm.RsaSha512,
        SshSignatureAlgorithm.RsaSha256,
        SshSignatureAlgorithm.SecurityKeyEd25519,
        SshSignatureAlgorithm.SecurityKeyEcdsaNistP256,
    ];

    private static readonly IReadOnlyList<SshSignatureAlgorithm> ModernUserKeys =
    [
        SshSignatureAlgorithm.Ed25519,
        SshSignatureAlgorithm.EcdsaNistP256,
        SshSignatureAlgorithm.EcdsaNistP384,
        SshSignatureAlgorithm.EcdsaNistP521,
        SshSignatureAlgorithm.RsaSha512,
        SshSignatureAlgorithm.RsaSha256,
        SshSignatureAlgorithm.SecurityKeyEd25519,
        SshSignatureAlgorithm.SecurityKeyEcdsaNistP256,
    ];

    private static readonly IReadOnlyList<SshCipherAlgorithm> ModernCiphers = CiphersFor(KernelAcceleration.Aes);

    private static readonly IReadOnlyList<SshMacAlgorithm> ModernMacs =
    [
        SshMacAlgorithm.HmacSha512Etm,
        SshMacAlgorithm.HmacSha256Etm,
    ];

    /// <summary>
    /// The default. Its lists hold, in this order: <c>mlkem768x25519-sha256</c>, <c>curve25519-sha256</c> under its two
    /// names, and <c>ecdh-sha2-nistp256</c>, <c>384</c> and <c>521</c>; for host keys and login keys Ed25519, ECDSA over the
    /// same three curves, RSA with SHA-512, then with SHA-256, and the two kinds of security key, Ed25519 and ECDSA over P-256;
    /// AES-GCM with 256 and 128 bits, ChaCha20-Poly1305, and AES in counter mode with 256 and 128 bits; HMAC with SHA-512 and
    /// SHA-256, over the encrypted packet. On a processor without AES instructions ChaCha20-Poly1305 is the first cipher. The
    /// same signature algorithms hold for certificates, those of hosts, of users and of the authorities behind them.
    /// </summary>
    public static SshAlgorithms Modern { get; } = new();

    /// <summary>
    /// For one old server, a network device say, that <see cref="Modern"/> does not reach. It holds what <see cref="Modern"/>
    /// holds, in the same order, and behind that, for servers that have nothing better:
    /// <c>diffie-hellman-group16-sha512</c>, <c>diffie-hellman-group18-sha512</c>, <c>diffie-hellman-group14-sha256</c>,
    /// <c>diffie-hellman-group-exchange-sha256</c> and <c>diffie-hellman-group14-sha1</c>;
    /// <c>hmac-sha1-etm@openssh.com</c>, <c>hmac-sha2-512</c>, <c>hmac-sha2-256</c> and <c>hmac-sha1</c>; and
    /// <c>ssh-rsa</c>, which is RSA with SHA-1, for host keys and login keys. RSA keys may have 1,024 bits. The ciphers are
    /// those of <see cref="Modern"/>, and so are the signature algorithms for certificates.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The module never turns to this profile by itself. A connect that needs it ends in an <see cref="SshAlgorithmException"/>
    /// whose <see cref="SshAlgorithmException.LegacyWouldHelp"/> is true. At that moment the server has proved nothing: whoever
    /// sits on the path can send the lists of an old server, and hope that the user gives in to weaker algorithms.
    /// </para>
    /// <para>
    /// So an application asks a person, connects again with this profile only after a yes, and keeps the answer with the host. A
    /// host that has connected with <see cref="Modern"/> before and seems to need this profile now is to be treated like one that
    /// shows another key than before.
    /// </para>
    /// <para>
    /// A server that <see cref="Modern"/> reaches too gets, as a rule, the same connection with either. But a host that is known
    /// by its RSA key alone shows that key with this profile, also when it can sign with it by SHA-1 only. And a server that has
    /// ChaCha20-Poly1305 but not AES-GCM, and takes longer than half a second for its first message of the key exchange, gets a
    /// cipher in counter mode, with <c>hmac-sha2-256</c> when it has no better code. Such a connection is sound, and
    /// <see cref="SshConnectionInfo.LegacyAlgorithms"/> names that code.
    /// </para>
    /// </remarks>
    public static SshAlgorithms Legacy { get; } =
        new()
        {
            KeyExchanges =
            [
                .. ModernKeyExchanges,
                SshKeyExchangeAlgorithm.DiffieHellmanGroup16Sha512,
                SshKeyExchangeAlgorithm.DiffieHellmanGroup18Sha512,
                SshKeyExchangeAlgorithm.DiffieHellmanGroup14Sha256,
                SshKeyExchangeAlgorithm.DiffieHellmanGroupExchangeSha256,
                SshKeyExchangeAlgorithm.DiffieHellmanGroup14Sha1,
            ],
            Macs =
            [
                .. ModernMacs,
                SshMacAlgorithm.HmacSha1Etm,
                SshMacAlgorithm.HmacSha512,
                SshMacAlgorithm.HmacSha256,
                SshMacAlgorithm.HmacSha1,
            ],
            HostKeys = [.. ModernHostKeys, SshSignatureAlgorithm.RsaSha1],
            UserKeys = [.. ModernUserKeys, SshSignatureAlgorithm.RsaSha1],
            MinimumRsaKeySize = SmallestRsaKeySize,
        };

    /// <summary>The key exchange methods.</summary>
    /// <exception cref="ArgumentNullException">The list is null.</exception>
    /// <exception cref="ArgumentException">The list is empty, or holds an algorithm twice or one that is not defined.</exception>
    public IReadOnlyList<SshKeyExchangeAlgorithm> KeyExchanges
    {
        get;
        init => field = CopyOf(value, nameof(KeyExchanges));
    } = ModernKeyExchanges;

    /// <summary>
    /// The ciphers, for both directions. <see cref="SshCipherAlgorithm.ChaCha20Poly1305"/> is used only with a server that has
    /// strict key exchange, because a connection under it could otherwise lose packets unnoticed (CVE-2023-48795).
    /// </summary>
    /// <exception cref="ArgumentNullException">The list is null.</exception>
    /// <exception cref="ArgumentException">The list is empty, or holds an algorithm twice or one that is not defined.</exception>
    public IReadOnlyList<SshCipherAlgorithm> Ciphers
    {
        get;
        init => field = CopyOf(value, nameof(Ciphers));
    } = ModernCiphers;

    /// <summary>
    /// The message authentication codes, for both directions. They matter only where a cipher in counter mode is agreed on; the
    /// other ciphers authenticate the packets themselves.
    /// </summary>
    /// <exception cref="ArgumentNullException">The list is null.</exception>
    /// <exception cref="ArgumentException">The list is empty, or holds an algorithm twice or one that is not defined.</exception>
    public IReadOnlyList<SshMacAlgorithm> Macs
    {
        get;
        init => field = CopyOf(value, nameof(Macs));
    } = ModernMacs;

    /// <summary>
    /// The signature algorithms a server may prove itself with, and by them the types of host key that are accepted. The types
    /// that <see cref="IHostKeyVerifier.GetKnownKeyTypesAsync"/> names for the host are asked for first, so that a server with
    /// several keys shows the one that is known.
    /// </summary>
    /// <remarks>
    /// A key of a type that this list does not name is not taken by itself. It may still come in a certificate, and only
    /// <see cref="HostKeyDecision.AcceptCertificate"/> lets the connect go on then. The list may be empty, for hosts that are
    /// trusted by their certificates alone; <see cref="HostCertificates"/> has to be set in that case, for it is as empty as this
    /// list without a value of its own.
    /// </remarks>
    /// <exception cref="ArgumentNullException">The list is null.</exception>
    /// <exception cref="ArgumentException">The list holds an algorithm twice or one that is not defined.</exception>
    public IReadOnlyList<SshSignatureAlgorithm> HostKeys
    {
        get;
        init => field = CopyOf(value, nameof(HostKeys), mayBeEmpty: true);
    } = ModernHostKeys;

    /// <summary>
    /// The signature algorithms a server may prove itself with by a certificate: those of the key in it. Null, the default, are
    /// those of <see cref="HostKeys"/>, and an empty list takes no certificate.
    /// </summary>
    /// <remarks>
    /// A host that has a key and a certificate shows the key, unless <see cref="IHostKeyVerifier.GetKnownKeyTypesAsync"/> names
    /// the type of the certificate.
    /// </remarks>
    /// <exception cref="ArgumentException">The list holds an algorithm twice or one that is not defined.</exception>
    public IReadOnlyList<SshSignatureAlgorithm>? HostCertificates
    {
        get;
        init => field = value is null ? null : CopyOf(value, nameof(HostCertificates), mayBeEmpty: true);
    }

    /// <summary>
    /// The signature algorithms with which an authority may have signed the certificate of a host. Null, the default, are those
    /// of <see cref="HostKeys"/>, or every one that certificates have when <see cref="HostKeys"/> names none of them. A
    /// certificate that was signed with another one does not count: <see cref="HostKeyContext.CheckCertificate"/> says
    /// <see cref="HostCertificateProblem.AlgorithmNotAllowed"/>.
    /// </summary>
    /// <exception cref="ArgumentException">The list is empty, or holds an algorithm twice or one that is not defined.</exception>
    public IReadOnlyList<SshSignatureAlgorithm>? AuthoritySignatures
    {
        get;
        init => field = value is null ? null : CopyOf(value, nameof(AuthoritySignatures));
    }

    /// <summary>
    /// The signature algorithms a key of the user may log in with. This list stands by itself: a narrower
    /// <see cref="HostKeys"/> does not change it. It may be empty, for a user who logs in with certificates alone:
    /// <see cref="UserCertificates"/> names the algorithms then.
    /// </summary>
    /// <exception cref="ArgumentNullException">The list is null.</exception>
    /// <exception cref="ArgumentException">The list holds an algorithm twice or one that is not defined.</exception>
    public IReadOnlyList<SshSignatureAlgorithm> UserKeys
    {
        get;
        init => field = CopyOf(value, nameof(UserKeys), mayBeEmpty: true);
    } = ModernUserKeys;

    /// <summary>
    /// The signature algorithms a key of the user may log in with when a certificate over it is presented. Null, the default, are
    /// those of <see cref="UserKeys"/>, and with an empty list no certificate is presented. What the authority of such a
    /// certificate signed with is for the server to judge.
    /// </summary>
    /// <exception cref="ArgumentException">The list holds an algorithm twice or one that is not defined.</exception>
    public IReadOnlyList<SshSignatureAlgorithm>? UserCertificates
    {
        get;
        init => field = value is null ? null : CopyOf(value, nameof(UserCertificates), mayBeEmpty: true);
    }

    /// <summary>
    /// The least size of an RSA key in bits, from 1,024 to 16,384. The default is 2,048, and <see cref="Legacy"/> has 1,024. A
    /// host with a smaller key is refused, with a certificate too, and a smaller key of the user is not offered. The certificate
    /// of an authority with a smaller key does not count.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is below 1,024 or above 16,384.</exception>
    public int MinimumRsaKeySize
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, SmallestRsaKeySize, nameof(MinimumRsaKeySize));
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, LargestRsaKeySize, nameof(MinimumRsaKeySize));
            field = value;
        }
    } = 2048;

    // What a null stands for is worked out here and nowhere else, and when it is asked for, so that the order of an initializer
    // does not matter. An algorithm that no certificate goes by drops out, also one that a list above was set to.
    internal IReadOnlyList<SshSignatureAlgorithm> HostCertificatesInEffect => WithCertificates(HostCertificates ?? HostKeys);

    // Without a host key algorithm to go by there is no telling how narrow the application wants its authorities.
    internal IReadOnlyList<SshSignatureAlgorithm> AuthoritySignaturesInEffect =>
        AuthoritySignatures is { } named ? WithCertificates(named)
        : WithCertificates(HostKeys) is { Length: > 0 } followed ? followed
        : SshSignatureAlgorithms.ForCertificates;

    internal IReadOnlyList<SshSignatureAlgorithm> UserCertificatesInEffect => WithCertificates(UserCertificates ?? UserKeys);

    /// <summary>The name of a key exchange method on the wire, for display.</summary>
    /// <param name="algorithm">The method.</param>
    /// <returns>The name, such as <c>curve25519-sha256</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="algorithm"/> is not defined.</exception>
    public static string NameOf(SshKeyExchangeAlgorithm algorithm) => SshAlgorithmNames.NameOf(algorithm);

    /// <summary>The name of a signature algorithm on the wire, for display.</summary>
    /// <param name="algorithm">The algorithm.</param>
    /// <returns>The name, such as <c>rsa-sha2-512</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="algorithm"/> is not defined.</exception>
    public static string NameOf(SshSignatureAlgorithm algorithm) => SshSignatureAlgorithms.NameOf(algorithm);

    /// <summary>The name of a cipher on the wire, for display.</summary>
    /// <param name="algorithm">The cipher.</param>
    /// <returns>The name, such as <c>aes256-gcm@openssh.com</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="algorithm"/> is not defined.</exception>
    public static string NameOf(SshCipherAlgorithm algorithm) => SshAlgorithmNames.NameOf(algorithm);

    /// <summary>The name of a message authentication code on the wire, for display.</summary>
    /// <param name="algorithm">The code.</param>
    /// <returns>The name, such as <c>hmac-sha2-256-etm@openssh.com</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="algorithm"/> is not defined.</exception>
    public static string NameOf(SshMacAlgorithm algorithm) => SshAlgorithmNames.NameOf(algorithm);

    // Whether Legacy holds the algorithm and Modern does not. A connection that uses such a one says so.
    internal static bool IsLegacy(SshKeyExchangeAlgorithm algorithm) =>
        Legacy.KeyExchanges.Contains(algorithm) && !Modern.KeyExchanges.Contains(algorithm);

    internal static bool IsLegacy(SshMacAlgorithm algorithm) =>
        Legacy.Macs.Contains(algorithm) && !Modern.Macs.Contains(algorithm);

    // The lists for hosts and for users have the same members, in both profiles.
    internal static bool IsLegacy(SshSignatureAlgorithm algorithm) =>
        Legacy.HostKeys.Contains(algorithm) && !Modern.HostKeys.Contains(algorithm);

    // The same of a key by its size: an RSA key that Modern takes from nobody.
    internal static bool IsLegacy(SshPublicKey key) => key.KeyType == RsaKeyType && key.KeySize < Modern.MinimumRsaKeySize;

    // Modern's ciphers on a processor with or without AES instructions: with them AES-GCM outruns ChaCha20-Poly1305, without
    // them it is far slower.
    internal static IReadOnlyList<SshCipherAlgorithm> CiphersFor(bool hasAesInstructions) =>
        hasAesInstructions
            ?
            [
                SshCipherAlgorithm.Aes256Gcm,
                SshCipherAlgorithm.Aes128Gcm,
                SshCipherAlgorithm.ChaCha20Poly1305,
                SshCipherAlgorithm.Aes256Ctr,
                SshCipherAlgorithm.Aes128Ctr,
            ]
            :
            [
                SshCipherAlgorithm.ChaCha20Poly1305,
                SshCipherAlgorithm.Aes256Gcm,
                SshCipherAlgorithm.Aes128Gcm,
                SshCipherAlgorithm.Aes256Ctr,
                SshCipherAlgorithm.Aes128Ctr,
            ];

    private static SshSignatureAlgorithm[] WithCertificates(IReadOnlyList<SshSignatureAlgorithm> algorithms) =>
        [.. algorithms.Where(static algorithm => SshSignatureAlgorithms.ForCertificates.Contains(algorithm))];

    private static ReadOnlyCollection<T> CopyOf<T>(IReadOnlyList<T> value, string name, bool mayBeEmpty = false)
        where T : struct, Enum
    {
        ArgumentNullException.ThrowIfNull(value, name);
        T[] copy = [.. value];
        if (copy.Length == 0 && !mayBeEmpty)
        {
            throw new ArgumentException("A list of algorithms holds at least one.", name);
        }

        for (int i = 0; i < copy.Length; i++)
        {
            if (!Enum.IsDefined(copy[i]))
            {
                throw new ArgumentException("The list holds a value that is no algorithm of this module.", name);
            }

            if (Array.IndexOf(copy, copy[i]) < i)
            {
                throw new ArgumentException($"The list holds {copy[i]} twice.", name);
            }
        }

        return Array.AsReadOnly(copy);
    }
}
