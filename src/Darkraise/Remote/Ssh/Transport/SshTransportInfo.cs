using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Remote.Ssh.Transport;

// What the first key exchange of a connection settled. The later ones change the keys and nothing here.
[Experimental("DRREMOTE001")]
internal sealed record SshTransportInfo
{
    // The server's line without its line end, as it came: escape it before it is shown or logged.
    public required string ServerIdentification { get; init; }

    // The key that the host has proved to hold: the certified one when it showed a certificate.
    public required SshPublicKey HostKey { get; init; }

    // What the host is trusted by, null when that is its key: the verifier accepted this certificate and not the key in it.
    public SshCertificate? HostCertificate { get; init; }

    public required KexAgreement Agreement { get; init; }

    public bool StrictKeyExchange { get; init; }
}
