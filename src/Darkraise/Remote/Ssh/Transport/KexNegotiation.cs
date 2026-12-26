using System.Diagnostics.CodeAnalysis;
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

    public static KexAgreement Negotiate(KexLists client, KexLists server, RemoteEndpoint? endpoint = null)
    {
        if (TryAgree(client, server, out KexAgreement? agreement, out Mismatch? mismatch))
        {
            return agreement;
        }

        throw new SshAlgorithmException(
            $"No {mismatch.What} could be agreed on. The client offers {Quote(mismatch.Client)}; the server offers"
                + $" {Quote(mismatch.Server)}.",
            mismatch.Kind,
            mismatch.Client,
            mismatch.Server,
            NeedsLegacy(server),
            endpoint
        );
    }

    // Whether the server needs what Legacy alone has.
    public static bool NeedsLegacy(KexLists server) =>
        Reaches(SshAlgorithms.Legacy, server) && !Reaches(SshAlgorithms.Modern, server);

    // Whether a connect with this policy would have something of every kind in common with the server. ChaCha20-Poly1305 without
    // strict key exchange does not count, because the transport refuses it. The host key, its size and the login are not looked
    // at.
    public static bool Reaches(SshAlgorithms policy, KexLists server)
    {
        KexLists offer = KexLists.Offer(policy, [], KexLists.PlaceFor(policy, server));
        return TryAgree(offer, server, out KexAgreement? agreement, out _)
            && (
                IsStrict(offer, server)
                || (
                    agreement.CipherToServer != SshCipherAlgorithm.ChaCha20Poly1305
                    && agreement.CipherToClient != SshCipherAlgorithm.ChaCha20Poly1305
                )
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
