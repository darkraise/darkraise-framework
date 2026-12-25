using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Remote.Ssh.Authentication;

// What the files of a host hold at the start of a login. They are read again for each one, because a connection may come back
// after a certificate was renewed or a key replaced.
[Experimental("DRREMOTE001")]
internal sealed record SshLoginFiles(IReadOnlyList<SshPublicKey> PublicHalves, IReadOnlyList<SshCertificate> Certificates);
