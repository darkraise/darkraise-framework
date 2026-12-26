using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Transport;

// Where ChaCha20-Poly1305 stands among the ciphers of an offer. Without strict key exchange a packet could be cut out of a
// connection under it unnoticed (CVE-2023-48795), so its place depends on what is known of the server.
[Experimental("DRREMOTE001")]
internal enum ChaChaPlace
{
    // Where the policy has it.
    AsListed,

    // Behind the GCM ciphers and in front of the others, for a server that has not said yet what it has. One that is too old for
    // strict key exchange takes GCM; a Dropbear, which has neither GCM nor a MAC this side offers for counter mode, takes this.
    BehindGcm,

    // Left out, for a server without strict key exchange.
    Absent,

    // Behind the last cipher in counter mode, for a server that has not said yet what it has and a policy with a MAC for old
    // servers. One that is too old for strict key exchange takes counter mode then, and not this, with which it would be refused.
    BehindCtr,
}
