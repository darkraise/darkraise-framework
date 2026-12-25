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
        SshKeyExchangeAlgorithm keyExchange = Choose<SshKeyExchangeAlgorithm>(
            "key exchange method",
            client.KeyExchanges,
            server.KeyExchanges,
            SshAlgorithmNames.TryParse,
            endpoint
        );
        bool isHostCertificate = false;
        SshSignatureAlgorithm hostKey = Choose<SshSignatureAlgorithm>(
            "host key algorithm",
            client.HostKeys,
            server.HostKeys,
            (string name, out SshSignatureAlgorithm algorithm) =>
                SshSignatureAlgorithms.TryParse(name, out algorithm, out isHostCertificate),
            endpoint
        );
        SshCipherAlgorithm cipherToServer = Choose<SshCipherAlgorithm>(
            "cipher to the server",
            client.CiphersToServer,
            server.CiphersToServer,
            SshAlgorithmNames.TryParse,
            endpoint
        );
        SshCipherAlgorithm cipherToClient = Choose<SshCipherAlgorithm>(
            "cipher to the client",
            client.CiphersToClient,
            server.CiphersToClient,
            SshAlgorithmNames.TryParse,
            endpoint
        );
        SshMacAlgorithm? macToServer = ChooseMac(
            cipherToServer,
            "MAC to the server",
            client.MacsToServer,
            server.MacsToServer,
            endpoint
        );
        SshMacAlgorithm? macToClient = ChooseMac(
            cipherToClient,
            "MAC to the client",
            client.MacsToClient,
            server.MacsToClient,
            endpoint
        );
        RequireNone("compression to the server", client.CompressionToServer, server.CompressionToServer, endpoint);
        RequireNone("compression to the client", client.CompressionToClient, server.CompressionToClient, endpoint);
        return new KexAgreement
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
    }

    // Both sides have to show the marker under the same name: a side that knows only one of the two would not follow the
    // other's.
    public static bool IsStrict(KexLists client, KexLists server) =>
        (client.KeyExchanges.Contains(KexLists.StrictClient) && server.KeyExchanges.Contains(KexLists.StrictServer))
        || (
            client.KeyExchanges.Contains(KexLists.OpenSshStrictClient)
            && server.KeyExchanges.Contains(KexLists.OpenSshStrictServer)
        );

    // A cipher that authenticates the packets itself takes no MAC, and the lists are then not looked at, so having none in
    // common is no failure (draft-miller-sshm-aes-gcm section 2; OpenSSH does the same for ChaCha20-Poly1305).
    private static SshMacAlgorithm? ChooseMac(
        SshCipherAlgorithm cipher,
        string kind,
        IReadOnlyList<string> client,
        IReadOnlyList<string> server,
        RemoteEndpoint? endpoint
    ) =>
        cipher is SshCipherAlgorithm.Aes256Gcm or SshCipherAlgorithm.Aes128Gcm or SshCipherAlgorithm.ChaCha20Poly1305
            ? null
            : Choose<SshMacAlgorithm>(kind, client, server, SshAlgorithmNames.TryParse, endpoint);

    // A name in common that is no algorithm of this module ends the exchange too, because the other side goes by it: a marker
    // that a peer sent back, say (RFC 8308 section 2.2).
    private static T Choose<T>(
        string kind,
        IReadOnlyList<string> client,
        IReadOnlyList<string> server,
        Parser<T> parser,
        RemoteEndpoint? endpoint
    )
        where T : struct, Enum =>
        FirstInCommon(client, server) is { } name && parser(name, out T algorithm)
            ? algorithm
            : throw NoAgreement(kind, client, server, endpoint);

    private static void RequireNone(
        string kind,
        IReadOnlyList<string> client,
        IReadOnlyList<string> server,
        RemoteEndpoint? endpoint
    )
    {
        if (FirstInCommon(client, server) != KexLists.NoCompression)
        {
            throw NoAgreement(kind, client, server, endpoint);
        }
    }

    private static string? FirstInCommon(IReadOnlyList<string> client, IReadOnlyList<string> server) =>
        client.FirstOrDefault(name => server.Contains(name));

    private static RemoteProtocolException NoAgreement(
        string kind,
        IReadOnlyList<string> client,
        IReadOnlyList<string> server,
        RemoteEndpoint? endpoint
    ) =>
        KeyExchangeMethod.Failure(
            $"No {kind} could be agreed on. The client offers {Quote(client)}; the server offers {Quote(server)}.",
            endpoint
        );

    private static string Quote(IReadOnlyList<string> names) =>
        names.Count == 0 ? "nothing" : RemoteText.Escape(string.Join(", ", names), MaxQuotedLength);
}
