using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Remote.Ssh.Transport;

// Works out what two KEXINITs agree on (RFC 4253 section 7.1). Both sides come to the same answer, because the client's order
// decides and nothing else counts: of each kind, the first name of the client's list that the server's has too.
[Experimental("DRREMOTE001")]
internal static class KexNegotiation
{
    // The most characters of one list that a message quotes. The lists of a server in use fit; a hostile one may send more.
    private const int MaxQuotedLength = 1024;

    private delegate bool Parser<T>(string name, out T algorithm);

    public static KexAgreement Negotiate(
        KexLists client,
        KexLists server,
        RemoteEndpoint? endpoint = null,
        Func<bool>? systemSigns = null
    )
    {
        if (TryAgree(client, server, out KexAgreement? agreement, out Mismatch? mismatch))
        {
            return agreement;
        }

        throw Refuse(
            $"No {mismatch.What} could be agreed on. The client offers {Quote(mismatch.Client)}; the server offers"
                + $" {Quote(mismatch.Server)}.",
            mismatch.Kind,
            mismatch.Client,
            mismatch.Server,
            client,
            server,
            endpoint,
            systemSigns
        );
    }

    // Whether the server needs what Legacy alone has, and Legacy is of use on this system.
    public static bool NeedsLegacy(KexLists server, Func<bool>? systemSigns = null) =>
        Judge(client: null, server, rsaKeySize: null, systemSigns).LegacyWouldHelp;

    // Whether a connect with this policy would have something of every kind in common with the server. ChaCha20-Poly1305 without
    // strict key exchange does not count, because the transport refuses it. The host key, its size and the login are not looked
    // at.
    public static bool Reaches(SshAlgorithms policy, KexLists server) => TryReach(policy, server, out _, out _);

    // The end of a connect or of a later exchange for want of an algorithm. The lists are those of the kind that failed, and
    // `client` and `server` are all that the two sides have offered. `systemSigns` is for RsaSha1Signatures.
    public static SshAlgorithmException Refuse(
        string message,
        SshAlgorithmKind kind,
        IReadOnlyList<string> clientAlgorithms,
        IReadOnlyList<string> serverAlgorithms,
        KexLists client,
        KexLists server,
        RemoteEndpoint? endpoint = null,
        Func<bool>? systemSigns = null
    )
    {
        (bool legacyWouldHelp, string advice) = Judge(client, server, rsaKeySize: null, systemSigns);
        return new(message + advice, kind, clientAlgorithms, serverAlgorithms, legacyWouldHelp, endpoint);
    }

    // The same for an RSA host key that is shorter than the policy or every profile wants it.
    public static SshAlgorithmException RefuseKey(
        int keySize,
        int minimumKeySize,
        KexLists client,
        KexLists server,
        RemoteEndpoint? endpoint = null,
        Func<bool>? systemSigns = null
    )
    {
        (bool legacyWouldHelp, string advice) = Judge(client, server, keySize, systemSigns);
        string wanted =
            keySize < SshAlgorithms.Legacy.MinimumRsaKeySize
                ? ""
                : string.Create(CultureInfo.InvariantCulture, $"; at least {minimumKeySize} are asked for");
        return new(
            string.Create(CultureInfo.InvariantCulture, $"The server's RSA host key has {keySize} bits{wanted}.{advice}"),
            SshAlgorithmKind.HostKey,
            client.HostKeys,
            server.HostKeys,
            legacyWouldHelp,
            endpoint
        );
    }

    // Both sides have to show the marker under the same name: a side that knows only one of the two would not follow the
    // other's.
    public static bool IsStrict(KexLists client, KexLists server) =>
        (client.KeyExchanges.Contains(KexLists.StrictClient) && server.KeyExchanges.Contains(KexLists.StrictServer))
        || (
            client.KeyExchanges.Contains(KexLists.OpenSshStrictClient)
            && server.KeyExchanges.Contains(KexLists.OpenSshStrictServer)
        );

    // Whether Legacy is what a refused server needs, and what a person can do about it, as the end of the message. The size is
    // that of the host's RSA key when it is too short, and null when no key was looked at. What `client` offers already is not
    // said to be missing; null when only the answer counts. Whether this system can check a
    // signature with SHA-1 is asked last, because the first answer costs the process a key of its own.
    private static (bool LegacyWouldHelp, string Advice) Judge(
        KexLists? client,
        KexLists server,
        int? rsaKeySize,
        Func<bool>? systemSigns
    )
    {
        const string NoSha1 =
            " The server can sign with ssh-rsa alone, and the cryptographic policy of this system allows no signature with SHA-1.";
        if (rsaKeySize is { } size)
        {
            int least = SshAlgorithms.Legacy.MinimumRsaKeySize;
            if (size < least)
            {
                return (
                    false,
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $" No profile of this module takes one with fewer than {least}: the device needs a new key."
                    )
                );
            }

            if (size >= SshAlgorithms.Modern.MinimumRsaKeySize)
            {
                return (false, "");
            }

            return SignsRsaWithSha2(server) || RsaSha1Signatures.IsAllowed(systemSigns)
                ? (
                    true,
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $" Only SshAlgorithms.Legacy allows so short a key; in an ssh_config that is RequiredRSASize {size}."
                    )
                )
                : (false, NoSha1);
        }

        if (Reaches(SshAlgorithms.Modern, server))
        {
            return (false, "");
        }

        if (!TryReach(SshAlgorithms.Legacy, server, out KexAgreement? agreement, out Mismatch? mismatch))
        {
            return (
                false,
                $" No profile of this module reaches it: it has no {mismatch.What} in common with SshAlgorithms.Legacy."
            );
        }

        if (agreement.HostKey == SshSignatureAlgorithm.RsaSha1 && !RsaSha1Signatures.IsAllowed(systemSigns))
        {
            return (false, NoSha1);
        }

        IReadOnlyList<string> old = agreement.LegacyAlgorithms;
        string[] needed = [.. old.Where(name => client is null || !Offers(client, name))];
        if (needed.Length > 0)
        {
            return (true, $" It needs what only SshAlgorithms.Legacy allows: {string.Join(", ", needed)}.");
        }

        // The policy has every old name that it takes. Where the two sides agree all the same, it was ChaCha20-Poly1305 without
        // strict key exchange that was refused, and otherwise something is missing that is not old, which the two lists show.
        if (old.Count > 0 && client is not null && !TryAgree(client, server, out _, out _))
        {
            return (true, "");
        }

        // To leave ChaCha20-Poly1305 out is advice only where the rest of the policy reaches the server.
        string chaCha20 = SshAlgorithms.NameOf(SshCipherAlgorithm.ChaCha20Poly1305);
        string advice =
            client is not null && TryAgree(Without(client, chaCha20), server, out _, out _)
                ? $"; a Ciphers line without {chaCha20} does the same."
                : ".";
        return (
            true,
            $" SshAlgorithms.Legacy reaches it, with a cipher in counter mode{(old.Count > 0 ? "" : " and nothing old")}{advice}"
        );
    }

    private static KexLists Without(KexLists lists, string cipher) =>
        lists with
        {
            CiphersToServer = [.. lists.CiphersToServer.Where(name => name != cipher)],
            CiphersToClient = [.. lists.CiphersToClient.Where(name => name != cipher)],
        };

    private static bool Offers(KexLists client, string name) =>
        client.KeyExchanges.Contains(name)
        || client.HostKeys.Contains(name)
        || client.MacsToServer.Contains(name)
        || client.MacsToClient.Contains(name);

    // Under a certificate's name too: what the key in it signs with is the same.
    private static bool SignsRsaWithSha2(KexLists server) =>
        server.HostKeys.Any(static name =>
            SshSignatureAlgorithms.TryParse(name, out SshSignatureAlgorithm algorithm, out _)
            && algorithm is SshSignatureAlgorithm.RsaSha512 or SshSignatureAlgorithm.RsaSha256
        );

    // What Reaches answers, with the agreement or with what is missing.
    private static bool TryReach(
        SshAlgorithms policy,
        KexLists server,
        [NotNullWhen(true)] out KexAgreement? agreement,
        [NotNullWhen(false)] out Mismatch? mismatch
    )
    {
        KexLists offer = KexLists.Offer(policy, [], KexLists.PlaceFor(policy, server));
        if (!TryAgree(offer, server, out agreement, out mismatch))
        {
            return false;
        }

        bool isToServer = agreement.CipherToServer == SshCipherAlgorithm.ChaCha20Poly1305;
        if (IsStrict(offer, server) || !(isToServer || agreement.CipherToClient == SshCipherAlgorithm.ChaCha20Poly1305))
        {
            return true;
        }

        agreement = null;
        mismatch = new Mismatch(
            SshAlgorithmKind.Cipher,
            "cipher that is safe without strict key exchange",
            isToServer ? offer.CiphersToServer : offer.CiphersToClient,
            isToServer ? server.CiphersToServer : server.CiphersToClient
        );
        return false;
    }

    // Says what failed instead of throwing it, for one caller only asks. The kinds are compared in the order of SshAlgorithmKind,
    // and the first that has nothing in common is the mismatch.
    private static bool TryAgree(
        KexLists client,
        KexLists server,
        [NotNullWhen(true)] out KexAgreement? agreement,
        [NotNullWhen(false)] out Mismatch? mismatch
    )
    {
        Mismatch? first = null;
        SshKeyExchangeAlgorithm keyExchange = Choose<SshKeyExchangeAlgorithm>(
            SshAlgorithmKind.KeyExchange,
            "key exchange method",
            client.KeyExchanges,
            server.KeyExchanges,
            SshAlgorithmNames.TryParse,
            ref first
        );
        bool isHostCertificate = false;
        SshSignatureAlgorithm hostKey = Choose<SshSignatureAlgorithm>(
            SshAlgorithmKind.HostKey,
            "host key algorithm",
            client.HostKeys,
            server.HostKeys,
            (string name, out SshSignatureAlgorithm algorithm) =>
                SshSignatureAlgorithms.TryParse(name, out algorithm, out isHostCertificate),
            ref first
        );
        SshCipherAlgorithm cipherToServer = Choose<SshCipherAlgorithm>(
            SshAlgorithmKind.Cipher,
            "cipher to the server",
            client.CiphersToServer,
            server.CiphersToServer,
            SshAlgorithmNames.TryParse,
            ref first
        );
        SshCipherAlgorithm cipherToClient = Choose<SshCipherAlgorithm>(
            SshAlgorithmKind.Cipher,
            "cipher to the client",
            client.CiphersToClient,
            server.CiphersToClient,
            SshAlgorithmNames.TryParse,
            ref first
        );
        SshMacAlgorithm? macToServer = ChooseMac(
            cipherToServer,
            "MAC to the server",
            client.MacsToServer,
            server.MacsToServer,
            ref first
        );
        SshMacAlgorithm? macToClient = ChooseMac(
            cipherToClient,
            "MAC to the client",
            client.MacsToClient,
            server.MacsToClient,
            ref first
        );
        RequireNone("compression to the server", client.CompressionToServer, server.CompressionToServer, ref first);
        RequireNone("compression to the client", client.CompressionToClient, server.CompressionToClient, ref first);
        mismatch = first;
        if (mismatch is not null)
        {
            agreement = null;
            return false;
        }

        agreement = new KexAgreement
        {
            KeyExchange = keyExchange,
            HostKey = hostKey,
            IsHostCertificate = isHostCertificate,
            CipherToServer = cipherToServer,
            CipherToClient = cipherToClient,
            MacToServer = macToServer,
            MacToClient = macToClient,
            GuessIsWrong = client.KeyExchanges[0] != server.KeyExchanges[0] || client.HostKeys[0] != server.HostKeys[0],
        };
        return true;
    }

    // A cipher that authenticates the packets itself takes no MAC, and the lists are then not looked at, so having none in
    // common is no failure (draft-miller-sshm-aes-gcm section 2; OpenSSH does the same for ChaCha20-Poly1305).
    private static SshMacAlgorithm? ChooseMac(
        SshCipherAlgorithm cipher,
        string what,
        IReadOnlyList<string> client,
        IReadOnlyList<string> server,
        ref Mismatch? first
    ) =>
        cipher is SshCipherAlgorithm.Aes256Gcm or SshCipherAlgorithm.Aes128Gcm or SshCipherAlgorithm.ChaCha20Poly1305
            ? null
            : Choose<SshMacAlgorithm>(SshAlgorithmKind.Mac, what, client, server, SshAlgorithmNames.TryParse, ref first);

    // A name in common that is no algorithm of this module ends the exchange too, because the other side goes by it: a marker
    // that a peer sent back, say (RFC 8308 section 2.2). What is returned after a mismatch means nothing.
    private static T Choose<T>(
        SshAlgorithmKind kind,
        string what,
        IReadOnlyList<string> client,
        IReadOnlyList<string> server,
        Parser<T> parser,
        ref Mismatch? first
    )
        where T : struct, Enum
    {
        if (FirstInCommon(client, server) is { } name && parser(name, out T algorithm))
        {
            return algorithm;
        }

        first ??= new Mismatch(kind, what, client, server);
        return default;
    }

    private static void RequireNone(string what, IReadOnlyList<string> client, IReadOnlyList<string> server, ref Mismatch? first)
    {
        if (FirstInCommon(client, server) != KexLists.NoCompression)
        {
            first ??= new Mismatch(SshAlgorithmKind.Compression, what, client, server);
        }
    }

    private static string? FirstInCommon(IReadOnlyList<string> client, IReadOnlyList<string> server) =>
        client.FirstOrDefault(name => server.Contains(name));

    private static string Quote(IReadOnlyList<string> names) =>
        names.Count == 0 ? "nothing" : RemoteText.Escape(string.Join(", ", names), MaxQuotedLength);

    // What the two sides have nothing of in common, in the words of a message, and the lists that show it.
    private sealed record Mismatch(
        SshAlgorithmKind Kind,
        string What,
        IReadOnlyList<string> Client,
        IReadOnlyList<string> Server
    );
}
