using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Darkraise.Logging;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Remote.Ssh.Transport;

// What a transport logs. A line is built only when its level is on. Text of the server is escaped, and of a payload no line says
// more than its message number: the length of one could be that of a password.
[Experimental("DRREMOTE001")]
internal static class TransportLog
{
    // The most characters of one list of a KEXINIT. The lists of a server in use fit; a hostile one may send more.
    private const int MaxListLength = 1024;

    public static void Connected(ISimpleLogger? logger, RemoteEndpoint endpoint, SshTransportInfo info)
    {
        if (!RemoteDiagnostics.IsEnabled(logger, LogLevel.Information))
        {
            return;
        }

        KexAgreement agreement = info.Agreement;
        string toServer = NameOf(agreement.CipherToServer, agreement.MacToServer);
        string toClient = NameOf(agreement.CipherToClient, agreement.MacToClient);
        RemoteDiagnostics.Log(
            logger,
            LogLevel.Information,
            $"Connected to {endpoint}, which is \"{RemoteText.EscapeShort(info.ServerIdentification)}\":"
                + $" {SshAlgorithms.NameOf(agreement.KeyExchange)}{(info.StrictKeyExchange ? " (strict)" : "")},"
                + $" {HostKeyNameOf(agreement)}, {toServer} to the server, {toClient} to the client."
        );
    }

    // Nothing for a connection without anything that only the profile for old servers allows. What the policy allows beyond that
    // and this connection does not use is not said.
    public static void UsesOldAlgorithms(ISimpleLogger? logger, RemoteEndpoint endpoint, SshTransportInfo info)
    {
        if (!RemoteDiagnostics.IsEnabled(logger, LogLevel.Warning))
        {
            return;
        }

        List<string> inUse = [.. info.Agreement.LegacyAlgorithms];
        SshPublicKey key = info.HostKey;
        if (SshAlgorithms.IsLegacy(key))
        {
            inUse.Add(string.Create(CultureInfo.InvariantCulture, $"an RSA host key of {key.KeySize} bits"));
        }

        // Only a certificate that the host was accepted by stands there.
        if (info.HostCertificate?.Authority is { } authority && SshAlgorithms.IsLegacy(authority))
        {
            string size = authority.KeySize.ToString(CultureInfo.InvariantCulture);
            inUse.Add($"a certificate authority's RSA key of {size} bits");
        }

        InUse(logger, endpoint, inUse);
    }

    // What a later exchange agreed on of that kind and none before it.
    public static void UsesMoreOldAlgorithms(ISimpleLogger? logger, RemoteEndpoint endpoint, IReadOnlyList<string> added)
    {
        if (RemoteDiagnostics.IsEnabled(logger, LogLevel.Warning))
        {
            InUse(logger, endpoint, added);
        }
    }

    private static void InUse(ISimpleLogger? logger, RemoteEndpoint endpoint, IReadOnlyList<string> inUse)
    {
        if (inUse.Count > 0)
        {
            RemoteDiagnostics.Log(logger, LogLevel.Warning, $"{endpoint}: in use for an old server: {string.Join(", ", inUse)}");
        }
    }

    // A null cause: this side closed the connection.
    public static void Closed(ISimpleLogger? logger, RemoteEndpoint endpoint, RemoteException? cause)
    {
        if (cause is RemoteProtocolException { Limit: not null })
        {
            RemoteDiagnostics.Log(logger, LogLevel.Warning, $"{cause.Message} It ends the connection to {endpoint}.");
        }

        if (RemoteDiagnostics.IsEnabled(logger, LogLevel.Information))
        {
            string reason = cause is null ? "by this side." : $"because of a failure: {cause.Message}";
            RemoteDiagnostics.Log(logger, LogLevel.Information, $"The connection to {endpoint} was closed {reason}");
        }
    }

    public static void Unanswered(ISimpleLogger? logger, RemoteEndpoint endpoint, int count)
    {
        if (RemoteDiagnostics.IsEnabled(logger, LogLevel.Warning))
        {
            string message = string.Create(
                CultureInfo.InvariantCulture,
                $"{endpoint} has left {count} keep-alive intervals in a row without an answer."
            );
            RemoteDiagnostics.Log(logger, LogLevel.Warning, message);
        }
    }

    public static void Identifying(ISimpleLogger? logger, RemoteEndpoint endpoint)
    {
        if (RemoteDiagnostics.IsEnabled(logger, LogLevel.Debug))
        {
            RemoteDiagnostics.Log(logger, LogLevel.Debug, $"Exchanging identifications with {endpoint}.");
        }
    }

    public static void Identified(ISimpleLogger? logger, RemoteEndpoint endpoint, ReadOnlySpan<byte> line)
    {
        if (RemoteDiagnostics.IsEnabled(logger, LogLevel.Debug))
        {
            RemoteDiagnostics.Log(logger, LogLevel.Debug, $"{endpoint} identifies itself as \"{RemoteText.EscapeShort(line)}\".");
        }
    }

    public static void Negotiating(ISimpleLogger? logger, RemoteEndpoint endpoint, KexLists client, KexLists server)
    {
        if (RemoteDiagnostics.IsEnabled(logger, LogLevel.Debug))
        {
            RemoteDiagnostics.Log(
                logger,
                LogLevel.Debug,
                $"Exchanging keys with {endpoint}. This side offers {Describe(client)}. The server offers {Describe(server)}."
            );
        }
    }

    public static void KeysChanged(ISimpleLogger? logger, RemoteEndpoint endpoint)
    {
        if (RemoteDiagnostics.IsEnabled(logger, LogLevel.Debug))
        {
            RemoteDiagnostics.Log(logger, LogLevel.Debug, $"The connection to {endpoint} has new keys.");
        }
    }

    public static void Rekeying(ISimpleLogger? logger, RemoteEndpoint endpoint)
    {
        if (RemoteDiagnostics.IsEnabled(logger, LogLevel.Debug))
        {
            RemoteDiagnostics.Log(logger, LogLevel.Debug, $"The keys of the connection to {endpoint} are to be replaced.");
        }
    }

    // Nothing for a host that showed its key alone. The authority of a certificate that was not verified is only what somebody
    // has written into it, so the line does not say that it signed.
    public static void Certified(ISimpleLogger? logger, HostKeyContext context)
    {
        if (context.Certificate is not { } certificate || !RemoteDiagnostics.IsEnabled(logger, LogLevel.Debug))
        {
            return;
        }

        string origin = certificate.IsSignatureVerified
            ? "signed by"
            : "with a signature that could not be verified, which names";
        string serial = certificate.Serial.ToString(CultureInfo.InvariantCulture);
        string validAfter = certificate.ValidAfter?.ToString("u", CultureInfo.InvariantCulture) ?? "always";
        string validBefore = certificate.ValidBefore?.ToString("u", CultureInfo.InvariantCulture) ?? "forever";
        RemoteDiagnostics.Log(
            logger,
            LogLevel.Debug,
            $"The host key of {context.Endpoint} came in a certificate {origin} {certificate.Authority.KeyType}"
                + $" {certificate.Authority.Fingerprint}: key id \"{RemoteText.EscapeShort(certificate.KeyId)}\", serial {serial},"
                + $" valid from {validAfter} to {validBefore}."
        );
    }

    // Neither the type nor the fingerprint needs escaping: a key type is printable US-ASCII, or there is no SshPublicKey.
    public static void Verifying(ISimpleLogger? logger, HostKeyContext context)
    {
        if (RemoteDiagnostics.IsEnabled(logger, LogLevel.Debug))
        {
            RemoteDiagnostics.Log(
                logger,
                LogLevel.Debug,
                $"Waiting for the verifier of the host key of {context.Endpoint}: {context.Key.KeyType} {context.Fingerprint}."
            );
        }
    }

    public static void Verified(ISimpleLogger? logger, HostKeyContext context)
    {
        if (RemoteDiagnostics.IsEnabled(logger, LogLevel.Debug))
        {
            RemoteDiagnostics.Log(logger, LogLevel.Debug, $"The host key of {context.Endpoint} was accepted.");
        }
    }

    // Only the verifier knows whether the host may have another name, an alias say. One that has forgotten to look takes any host
    // of the authority for this one. The names are the authority's text, and there may be many.
    public static void TrustedUnderAnotherName(ISimpleLogger? logger, HostKeyContext context)
    {
        if (
            context.Certificate is { } certificate
            && !context.NamesHost(certificate)
            && RemoteDiagnostics.IsEnabled(logger, LogLevel.Information)
        )
        {
            string names =
                certificate.Principals.Count == 0
                    ? "no host"
                    : $"\"{RemoteText.EscapeShort(string.Join(", ", certificate.Principals))}\"";
            RemoteDiagnostics.Log(
                logger,
                LogLevel.Information,
                $"The verifier has accepted a certificate for {context.Endpoint} that does not name it: it names {names}."
            );
        }
    }

    public static void Unimplemented(ISimpleLogger? logger, RemoteEndpoint endpoint, uint sequenceNumber)
    {
        if (RemoteDiagnostics.IsEnabled(logger, LogLevel.Debug))
        {
            string message = string.Create(
                CultureInfo.InvariantCulture,
                $"{endpoint} does not know the message in packet {sequenceNumber}."
            );
            RemoteDiagnostics.Log(logger, LogLevel.Debug, message);
        }
    }

    // The size is that of the packet, with its padding and its tag.
    public static void Received(ISimpleLogger? logger, RemoteEndpoint endpoint, byte number, int size) =>
        Trace(logger, endpoint, "Received from", number, size);

    public static void Sent(ISimpleLogger? logger, RemoteEndpoint endpoint, byte number, int size) =>
        Trace(logger, endpoint, "Sent to", number, size);

    private static void Trace(ISimpleLogger? logger, RemoteEndpoint endpoint, string direction, byte number, int size)
    {
        if (RemoteDiagnostics.IsEnabled(logger, LogLevel.Trace))
        {
            string message = string.Create(
                CultureInfo.InvariantCulture,
                $"{direction} {endpoint}: message {number} in a packet of {size} bytes."
            );
            RemoteDiagnostics.Log(logger, LogLevel.Trace, message);
        }
    }

    // The name that was agreed on.
    private static string HostKeyNameOf(KexAgreement agreement) =>
        agreement.IsHostCertificate
            ? SshSignatureAlgorithms.CertificateNameOf(agreement.HostKey)
            : SshAlgorithms.NameOf(agreement.HostKey);

    private static string NameOf(SshCipherAlgorithm cipher, SshMacAlgorithm? mac) =>
        mac is { } code ? $"{SshAlgorithms.NameOf(cipher)} with {SshAlgorithms.NameOf(code)}" : SshAlgorithms.NameOf(cipher);

    private static string Describe(KexLists lists) =>
        $"key exchange {Describe(lists.KeyExchanges)}; host keys {Describe(lists.HostKeys)};"
        + $" ciphers {Describe(lists.CiphersToServer)} to the server, {Describe(lists.CiphersToClient)} to the client;"
        + $" MACs {Describe(lists.MacsToServer)} to the server, {Describe(lists.MacsToClient)} to the client;"
        + $" compression {Describe(lists.CompressionToServer)} to the server,"
        + $" {Describe(lists.CompressionToClient)} to the client";

    private static string Describe(IReadOnlyList<string> names) =>
        names.Count == 0 ? "none at all" : RemoteText.Escape(string.Join(",", names), MaxListLength);
}
