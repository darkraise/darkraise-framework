using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Remote.Ssh.Transport;

// What the first key exchange of a connection settled. The later ones change the keys and nothing here.
[Experimental("DRREMOTE001")]
internal sealed record SshTransportInfo
{
    // The server's line without its line end, as it came: escape it before it is shown or logged.
    public required string ServerIdentification { get; init; }

    public required SshPublicKey HostKey { get; init; }

    public required KexAgreement Agreement { get; init; }

    public bool StrictKeyExchange { get; init; }
}
