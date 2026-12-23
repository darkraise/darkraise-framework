using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Cryptography;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Remote.Ssh.Transport;

/// <summary>
/// The algorithms an SSH connection may use, each kind in the order of preference. Of each list the first one that the server
/// has too is used; a server that has none of them is refused with a <see cref="RemoteProtocolException"/> that names both
/// lists.
/// </summary>
/// <remarks>
/// <para>
/// A new object holds what <see cref="Modern"/> holds, so an initializer that sets one list leaves the others whole:
/// </para>
/// <code>
/// var algorithms = new SshAlgorithms { Ciphers = [SshCipherAlgorithm.Aes256Gcm] };
/// </code>
/// <para>A list is copied and checked when it is set: it has at least one algorithm, and none twice.</para>
/// </remarks>
[Experimental("DRREMOTE001")]
public sealed record SshAlgorithms
{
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

    private static readonly IReadOnlyList<SshSignatureAlgorithm> ModernSignatures =
    [
        SshSignatureAlgorithm.Ed25519,
        SshSignatureAlgorithm.EcdsaNistP256,
        SshSignatureAlgorithm.EcdsaNistP384,
        SshSignatureAlgorithm.EcdsaNistP521,
        SshSignatureAlgorithm.RsaSha512,
        SshSignatureAlgorithm.RsaSha256,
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
    /// same three curves, and RSA with SHA-512, then with SHA-256; AES-GCM with 256 and 128 bits, ChaCha20-Poly1305, and AES
    /// in counter mode with 256 and 128 bits; HMAC with SHA-512 and SHA-256, over the encrypted packet. On a processor
    /// without AES instructions ChaCha20-Poly1305 is the first cipher.
    /// </summary>
    public static SshAlgorithms Modern { get; } = new();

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
    /// <exception cref="ArgumentNullException">The list is null.</exception>
    /// <exception cref="ArgumentException">The list is empty, or holds an algorithm twice or one that is not defined.</exception>
    public IReadOnlyList<SshSignatureAlgorithm> HostKeys
    {
        get;
        init => field = CopyOf(value, nameof(HostKeys));
    } = ModernSignatures;

    /// <summary>
    /// The signature algorithms a key of the user may log in with. This list stands by itself: a narrower
    /// <see cref="HostKeys"/> does not change it.
    /// </summary>
    /// <exception cref="ArgumentNullException">The list is null.</exception>
    /// <exception cref="ArgumentException">The list is empty, or holds an algorithm twice or one that is not defined.</exception>
    public IReadOnlyList<SshSignatureAlgorithm> UserKeys
    {
        get;
        init => field = CopyOf(value, nameof(UserKeys));
    } = ModernSignatures;

    /// <summary>
    /// The least size of an RSA key in bits, from 1,024 to 16,384. The default is 2,048. A host with a smaller key is
    /// refused, and a smaller key of the user is not offered.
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

    private static ReadOnlyCollection<T> CopyOf<T>(IReadOnlyList<T> value, string name)
        where T : struct, Enum
    {
        ArgumentNullException.ThrowIfNull(value, name);
        T[] copy = [.. value];
        if (copy.Length == 0)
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
