using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Keys;

// The one table of the names that signature algorithms and key types have on the wire. A key type has the name of its one
// algorithm. RSA is the exception (RFC 8332 section 3): its key type stays ssh-rsa, and only the signature says which hash it
// was made with.
[Experimental("DRREMOTE001")]
internal static class SshSignatureAlgorithms
{
    // The algorithms of one key type stand in the order of their strength.
    private static readonly (SshSignatureAlgorithm Algorithm, string Name, string KeyType)[] Table =
    [
        (SshSignatureAlgorithm.Ed25519, "ssh-ed25519", "ssh-ed25519"),
        (SshSignatureAlgorithm.EcdsaNistP256, "ecdsa-sha2-nistp256", "ecdsa-sha2-nistp256"),
        (SshSignatureAlgorithm.EcdsaNistP384, "ecdsa-sha2-nistp384", "ecdsa-sha2-nistp384"),
        (SshSignatureAlgorithm.EcdsaNistP521, "ecdsa-sha2-nistp521", "ecdsa-sha2-nistp521"),
        (SshSignatureAlgorithm.RsaSha512, "rsa-sha2-512", "ssh-rsa"),
        (SshSignatureAlgorithm.RsaSha256, "rsa-sha2-256", "ssh-rsa"),
    ];

    // The name in a signature and in the lists of a key exchange.
    public static string NameOf(SshSignatureAlgorithm algorithm) => RowOf(algorithm).Name;

    public static bool TryParse(string name, out SshSignatureAlgorithm algorithm)
    {
        foreach ((SshSignatureAlgorithm listed, string listedName, _) in Table)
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

    // The type inside the blob of a key that signs this way.
    public static string KeyTypeOf(SshSignatureAlgorithm algorithm) => RowOf(algorithm).KeyType;

    // What a key of this type can make, the strongest first; none for a type the module does not know.
    public static IReadOnlyList<SshSignatureAlgorithm> OfKeyType(string keyType) =>
        [.. Table.Where(row => row.KeyType == keyType).Select(row => row.Algorithm)];

    private static (SshSignatureAlgorithm Algorithm, string Name, string KeyType) RowOf(SshSignatureAlgorithm algorithm)
    {
        foreach ((SshSignatureAlgorithm Algorithm, string Name, string KeyType) row in Table)
        {
            if (row.Algorithm == algorithm)
            {
                return row;
            }
        }

        throw new ArgumentOutOfRangeException(
            nameof(algorithm),
            algorithm,
            "The value is no signature algorithm of this module."
        );
    }
}
