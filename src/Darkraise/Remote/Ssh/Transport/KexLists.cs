using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Remote.Ssh.Transport;

// The name-lists of a KEXINIT, each in its order (RFC 4253 section 7.1). The languages are sent empty and not kept.
[Experimental("DRREMOTE001")]
internal sealed record KexLists
{
    // The markers: names among the key exchanges that are none. They say of the whole connection that a side takes an EXT_INFO
    // (RFC 8308 section 2.1) and that it has strict key exchange (draft-ietf-sshm-strict-kex section 3.1), which OpenSSH had
    // under a name of its own before there was a standard one.
    public const string ExtInfoClient = "ext-info-c";
    public const string ExtInfoServer = "ext-info-s";
    public const string StrictClient = "kex-strict-c";
    public const string StrictServer = "kex-strict-s";
    public const string OpenSshStrictClient = "kex-strict-c-v00@openssh.com";
    public const string OpenSshStrictServer = "kex-strict-s-v00@openssh.com";

    // The only compression this module has.
    public const string NoCompression = "none";

    public required IReadOnlyList<string> KeyExchanges { get; init; }

    public required IReadOnlyList<string> HostKeys { get; init; }

    public required IReadOnlyList<string> CiphersToServer { get; init; }

    public required IReadOnlyList<string> CiphersToClient { get; init; }

    public required IReadOnlyList<string> MacsToServer { get; init; }

    public required IReadOnlyList<string> MacsToClient { get; init; }

    public IReadOnlyList<string> CompressionToServer { get; init; } = [NoCompression];

    public IReadOnlyList<string> CompressionToClient { get; init; } = [NoCompression];

    // What this side offers in the first exchange. The known key types are those of the keys that are known for the host, by
    // the name inside the key blob, and those of the certificates that an authority vouches for it with.
    public static KexLists Offer(SshAlgorithms policy, IReadOnlyList<string> knownKeyTypes, ChaChaPlace chaCha)
    {
        string[] ciphers = [.. Place(policy.Ciphers, chaCha).Select(SshAlgorithms.NameOf)];
        string[] macs = [.. policy.Macs.Select(SshAlgorithms.NameOf)];
        return new KexLists
        {
            KeyExchanges =
            [
                .. policy.KeyExchanges.Select(SshAlgorithms.NameOf),
                ExtInfoClient,
                StrictClient,
                OpenSshStrictClient,
            ],
            HostKeys = HostKeyNames(policy, knownKeyTypes),
            CiphersToServer = ciphers,
            CiphersToClient = ciphers,
            MacsToServer = macs,
            MacsToClient = macs,
        };
    }

    // Whether this side holds its offer back until it has the server's, or has waited long enough for it. Only the server's says
    // whether ChaCha20 may be used with it, and a server takes ChaCha20 where it leads. Under a policy with a MAC for old servers
    // that matters behind GCM too: a server without GCM would take ChaCha20 and be refused, although both sides have a cipher in
    // counter mode and a MAC for it.
    public static bool WaitsForServer(SshAlgorithms policy) =>
        (policy.Ciphers[0] == SshCipherAlgorithm.ChaCha20Poly1305 && policy.Ciphers.Count > 1)
        || HasOldCounterModeBehindChaCha(policy);

    // Where ChaCha20 stands in the offer of the first exchange. `server` is null when nothing came from the server in time.
    public static ChaChaPlace PlaceFor(SshAlgorithms policy, KexLists? server)
    {
        if (!WaitsForServer(policy))
        {
            return ChaChaPlace.AsListed;
        }

        if (server is null)
        {
            return HasOldCounterModeBehindChaCha(policy) ? ChaChaPlace.BehindCtr : ChaChaPlace.BehindGcm;
        }

        KexLists offer = Offer(policy, [], ChaChaPlace.AsListed);
        return KexNegotiation.IsStrict(offer, server) ? ChaChaPlace.AsListed : ChaChaPlace.Absent;
    }

    // Whether a name among the key exchanges is none.
    public static bool IsMarker(string name) =>
        name is ExtInfoClient or ExtInfoServer or StrictClient or StrictServer or OpenSshStrictClient or OpenSshStrictServer;

    // The offer of a later exchange: the same without the markers, which count in the first one alone.
    public KexLists ForRekey() => this with { KeyExchanges = [.. KeyExchanges.Where(static name => !IsMarker(name))] };

    private static bool HasOldCounterModeBehindChaCha(SshAlgorithms policy) =>
        policy.Macs.Any(SshAlgorithms.IsLegacy)
        && policy.Ciphers.SkipWhile(static cipher => cipher != SshCipherAlgorithm.ChaCha20Poly1305).Any(IsCounterMode);

    private static bool IsGcm(SshCipherAlgorithm cipher) =>
        cipher is SshCipherAlgorithm.Aes256Gcm or SshCipherAlgorithm.Aes128Gcm;

    private static bool IsCounterMode(SshCipherAlgorithm cipher) =>
        cipher is SshCipherAlgorithm.Aes256Ctr or SshCipherAlgorithm.Aes128Ctr;

    // The other ciphers keep their order.
    private static IReadOnlyList<SshCipherAlgorithm> Place(IReadOnlyList<SshCipherAlgorithm> ciphers, ChaChaPlace place)
    {
        if (place == ChaChaPlace.AsListed || !ciphers.Contains(SshCipherAlgorithm.ChaCha20Poly1305))
        {
            return ciphers;
        }

        List<SshCipherAlgorithm> placed = [.. ciphers.Where(static cipher => cipher != SshCipherAlgorithm.ChaCha20Poly1305)];
        if (place != ChaChaPlace.Absent)
        {
            int behind =
                1 + placed.FindLastIndex(cipher => place == ChaChaPlace.BehindGcm ? IsGcm(cipher) : IsCounterMode(cipher));
            placed.Insert(behind, SshCipherAlgorithm.ChaCha20Poly1305);
        }

        return placed;
    }

    // A host that is known by an authority is asked for its certificate first, and every other one for its key. The certificates
    // that nobody has named stand last: they are for a server that has nothing else, and one that has a key shows the key, which
    // can be checked.
    private static string[] HostKeyNames(SshAlgorithms policy, IReadOnlyList<string> knownKeyTypes)
    {
        ILookup<bool, string> certificates = policy.HostCertificatesInEffect.ToLookup(
            algorithm =>
                knownKeyTypes.Contains(SshSignatureAlgorithms.CertificateTypeOf(SshSignatureAlgorithms.KeyTypeOf(algorithm))),
            static algorithm => SshSignatureAlgorithms.CertificateNameOf(algorithm)
        );
        return
        [
            .. certificates[true],
            .. Order(policy.HostKeys, knownKeyTypes).Select(SshAlgorithms.NameOf),
            .. certificates[false],
        ];
    }

    // As OpenSSH orders them, so that a server with several keys shows one that is known: the algorithms of the known types
    // come first, each group in the policy's order. When the type of the policy's first algorithm is known, or none is, the
    // order is the policy's own, and an observer learns nothing about what this side knows of the host (CVE-2020-14145).
    private static IEnumerable<SshSignatureAlgorithm> Order(
        IReadOnlyList<SshSignatureAlgorithm> algorithms,
        IReadOnlyList<string> knownKeyTypes
    )
    {
        bool IsKnown(SshSignatureAlgorithm algorithm) => knownKeyTypes.Contains(SshSignatureAlgorithms.KeyTypeOf(algorithm));
        return algorithms.Count == 0 || IsKnown(algorithms[0]) ? algorithms : algorithms.OrderByDescending(IsKnown);
    }
}
