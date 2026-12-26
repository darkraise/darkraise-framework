using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Transport;

// The one table of the names that key exchanges, ciphers and MACs have on the wire. SshSignatureAlgorithms has those of the
// signature algorithms.
[Experimental("DRREMOTE001")]
internal static class SshAlgorithmNames
{
    private static readonly (SshKeyExchangeAlgorithm Algorithm, string Name)[] KeyExchanges =
    [
        (SshKeyExchangeAlgorithm.MLKem768X25519Sha256, "mlkem768x25519-sha256"),
        (SshKeyExchangeAlgorithm.Curve25519Sha256, "curve25519-sha256"),
        (SshKeyExchangeAlgorithm.Curve25519Sha256LibSsh, "curve25519-sha256@libssh.org"),
        (SshKeyExchangeAlgorithm.EcdhNistP256, "ecdh-sha2-nistp256"),
        (SshKeyExchangeAlgorithm.EcdhNistP384, "ecdh-sha2-nistp384"),
        (SshKeyExchangeAlgorithm.EcdhNistP521, "ecdh-sha2-nistp521"),
        (SshKeyExchangeAlgorithm.DiffieHellmanGroup16Sha512, "diffie-hellman-group16-sha512"),
        (SshKeyExchangeAlgorithm.DiffieHellmanGroup18Sha512, "diffie-hellman-group18-sha512"),
        (SshKeyExchangeAlgorithm.DiffieHellmanGroup14Sha256, "diffie-hellman-group14-sha256"),
        (SshKeyExchangeAlgorithm.DiffieHellmanGroupExchangeSha256, "diffie-hellman-group-exchange-sha256"),
        (SshKeyExchangeAlgorithm.DiffieHellmanGroup14Sha1, "diffie-hellman-group14-sha1"),
    ];

    private static readonly (SshCipherAlgorithm Algorithm, string Name)[] Ciphers =
    [
        (SshCipherAlgorithm.Aes256Gcm, "aes256-gcm@openssh.com"),
        (SshCipherAlgorithm.Aes128Gcm, "aes128-gcm@openssh.com"),
        (SshCipherAlgorithm.ChaCha20Poly1305, "chacha20-poly1305@openssh.com"),
        (SshCipherAlgorithm.Aes256Ctr, "aes256-ctr"),
        (SshCipherAlgorithm.Aes128Ctr, "aes128-ctr"),
    ];

    private static readonly (SshMacAlgorithm Algorithm, string Name)[] Macs =
    [
        (SshMacAlgorithm.HmacSha512Etm, "hmac-sha2-512-etm@openssh.com"),
        (SshMacAlgorithm.HmacSha256Etm, "hmac-sha2-256-etm@openssh.com"),
        (SshMacAlgorithm.HmacSha1Etm, "hmac-sha1-etm@openssh.com"),
        (SshMacAlgorithm.HmacSha512, "hmac-sha2-512"),
        (SshMacAlgorithm.HmacSha256, "hmac-sha2-256"),
        (SshMacAlgorithm.HmacSha1, "hmac-sha1"),
    ];

    public static string NameOf(SshKeyExchangeAlgorithm algorithm) => NameIn(KeyExchanges, algorithm);

    public static string NameOf(SshCipherAlgorithm algorithm) => NameIn(Ciphers, algorithm);

    public static string NameOf(SshMacAlgorithm algorithm) => NameIn(Macs, algorithm);

    public static bool TryParse(string name, out SshKeyExchangeAlgorithm algorithm) => TryFind(KeyExchanges, name, out algorithm);

    public static bool TryParse(string name, out SshCipherAlgorithm algorithm) => TryFind(Ciphers, name, out algorithm);

    public static bool TryParse(string name, out SshMacAlgorithm algorithm) => TryFind(Macs, name, out algorithm);

    private static string NameIn<T>((T Algorithm, string Name)[] table, T algorithm)
        where T : struct, Enum
    {
        foreach ((T listed, string name) in table)
        {
            if (EqualityComparer<T>.Default.Equals(listed, algorithm))
            {
                return name;
            }
        }

        throw new ArgumentOutOfRangeException(nameof(algorithm), algorithm, "It is no algorithm of this module.");
    }

    private static bool TryFind<T>((T Algorithm, string Name)[] table, string name, out T algorithm)
        where T : struct, Enum
    {
        foreach ((T listed, string listedName) in table)
        {
            if (listedName == name)
            {
                algorithm = listed;
                return true;
            }
        }

        algorithm = default;
        return false;
    }
}
