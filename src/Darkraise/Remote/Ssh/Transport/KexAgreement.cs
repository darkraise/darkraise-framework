using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Remote.Ssh.Transport;

// What two KEXINITs agree on. A MAC is null under a cipher that authenticates the packets itself.
[Experimental("DRREMOTE001")]
internal sealed record KexAgreement
{
    public required SshKeyExchangeAlgorithm KeyExchange { get; init; }

    // What the host signs with, whether it shows a key or a certificate: the plain algorithm in both cases.
    public required SshSignatureAlgorithm HostKey { get; init; }

    // The name that was agreed on is that of a certificate, so the host shows one, over a key that makes such signatures.
    public bool IsHostCertificate { get; init; }

    public required SshCipherAlgorithm CipherToServer { get; init; }

    public required SshCipherAlgorithm CipherToClient { get; init; }

    public SshMacAlgorithm? MacToServer { get; init; }

    public SshMacAlgorithm? MacToClient { get; init; }

    // The names of those that only SshAlgorithms.Legacy holds, each once: the key exchange, what the host signs with, and the
    // MACs. No cipher is among them, for that profile has none of its own.
    public IReadOnlyList<string> LegacyAlgorithms
    {
        get
        {
            List<string> names = [];
            if (SshAlgorithms.IsLegacy(KeyExchange))
            {
                names.Add(SshAlgorithms.NameOf(KeyExchange));
            }

            if (SshAlgorithms.IsLegacy(HostKey))
            {
                names.Add(SshAlgorithms.NameOf(HostKey));
            }

            if (MacToServer is { } toServer && SshAlgorithms.IsLegacy(toServer))
            {
                names.Add(SshAlgorithms.NameOf(toServer));
            }

            if (MacToClient is { } toClient && toClient != MacToServer && SshAlgorithms.IsLegacy(toClient))
            {
                names.Add(SshAlgorithms.NameOf(toClient));
            }

            return names.AsReadOnly();
        }
    }

    // Whether a side that sent a first packet along with its KEXINIT guessed wrong: the first names of the two key exchange
    // lists differ, or those of the two host key lists. That packet is then dropped, although the method may be the guessed
    // one (RFC 4253 section 7).
    public bool GuessIsWrong { get; init; }
}
