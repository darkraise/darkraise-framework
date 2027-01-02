using System.Collections.Concurrent;
using System.Net;
using System.Net.Security;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Darkraise.Web.Networking;

// Whether a certificate that the system trusts was revoked. The system's own check is not used: it asks the addresses in a
// certificate without the limits of this network, and on Linux .NET follows their redirects to any server, one of the local
// network too.
public sealed partial class HttpPageNetwork
{
    // The list of an authority that has not split it has nine million bytes.
    private const int MaxListBytes = 16 << 20;

    // What asks for a list is nobody's page, so that no permission of a page reaches the local network with it.
    private static readonly NetworkInitiator ListReader = new(
        WebOrigin.Of("http://revocation.invalid"),
        WebOrigin.Of("http://revocation.invalid"),
        false
    );

    private readonly RevocationLists _revoked;
    private readonly ConcurrentDictionary<string, bool> _addedAuthorities = new();

    // The certificates that the system trusts a server by, from its callback to the connection's first request.
    private readonly ConditionalWeakTable<SslStream, byte[][]> _chains = [];

    private volatile bool _checksRevocation;

    /// <summary>
    /// Gets or sets whether the authorities of a server's certificate are asked if it was revoked, from the next connection; at
    /// first what <see cref="PageNetworkOptions.ChecksRevocation"/> says.
    /// </summary>
    public bool ChecksRevocation
    {
        get => _checksRevocation;
        set => _checksRevocation = value;
    }

    private void Keep(SslStream server, X509Chain? chain)
    {
        if (_checksRevocation && chain is not null)
            _chains.AddOrUpdate(server, [.. chain.ChainElements.Select(static one => one.Certificate.RawData)]);
    }

    /// <exception cref="PageNetworkException">The certificate was revoked.</exception>
    private async Task CheckRevocationAsync(Stream connection, CancellationToken cancellationToken)
    {
        if (
            connection is not SslStream server
            || !_chains.TryGetValue(server, out byte[][]? chain)
            || IsLocalName(server.TargetHostName)
        )
            return;
        X509Certificate2[] certificates = [.. chain.Select(X509CertificateLoader.LoadCertificate)];
        try
        {
            // The user's own authority, as one at work, is theirs to trust, and its addresses are seldom ones of the internet.
            if (
                !_addedAuthorities.GetOrAdd(
                    certificates[^1].GetCertHashString(HashAlgorithmName.SHA256),
                    _ => _seams.IsAddedAuthority(certificates[^1])
                ) && await _revoked.HasRevokedAsync(certificates, cancellationToken).ConfigureAwait(false)
            )
                throw new PageNetworkException(NetworkFailure.Certificate, CertificateFault.Revoked(server.TargetHostName));
        }
        finally
        {
            foreach (X509Certificate2 certificate in certificates)
                certificate.Dispose();
        }
    }

    // Behind a proxy the name alone says where a server is.
    private static bool IsLocalName(string host) =>
        IPAddress.TryParse(host, out IPAddress? address) ? LocalNetwork.Contains(address) : LocalNetwork.IsIntranetName(host);

    private async Task<ReadOnlyMemory<byte>?> ReadListAsync(string address, CancellationToken cancellationToken)
    {
        using NetworkResponse answer = await SendAsync(
                new NetworkRequest
                {
                    Address = address,
                    Destination = NetworkDestination.Other,
                    Initiator = ListReader,
                    Credentials = NetworkCredentials.Omit,
                    CacheMode = NetworkCacheMode.NoStore,
                    StaysOnHttp = true,
                    MayRedirectTo = static next => next.StartsWith("http://", StringComparison.Ordinal),
                },
                cancellationToken
            )
            .ConfigureAwait(false);
        if (answer.Status != 200)
            return null;
        NetworkContent content = await answer.ReadAsync(MaxListBytes, cancellationToken: cancellationToken).ConfigureAwait(false);
        return content.IsRead ? content.Bytes : null;
    }
}
