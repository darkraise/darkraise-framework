using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Remote.Ssh.Transport;

// What two KEXINITs agree on. A MAC is null under a cipher that authenticates the packets itself.
[Experimental("DRREMOTE001")]
internal sealed record KexAgreement
{
    public required SshKeyExchangeAlgorithm KeyExchange { get; init; }

    public required SshSignatureAlgorithm HostKey { get; init; }

    public required SshCipherAlgorithm CipherToServer { get; init; }

    public required SshCipherAlgorithm CipherToClient { get; init; }

    public SshMacAlgorithm? MacToServer { get; init; }

    public SshMacAlgorithm? MacToClient { get; init; }

    // Whether a side that sent a first packet along with its KEXINIT guessed wrong: the first names of the two key exchange
    // lists differ, or those of the two host key lists. That packet is then dropped, although the method may be the guessed
    // one (RFC 4253 section 7).
    public bool GuessIsWrong { get; init; }
}
