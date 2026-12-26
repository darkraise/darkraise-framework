using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Keys;

// The one place for the names that signature algorithms, key types and certificates have on the wire. A key type has the name
// of its one algorithm. RSA is the exception (RFC 8332 section 3): its key type stays ssh-rsa, which is the name of the oldest of
// its algorithms too, and only the signature says which hash it was made with.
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
        (SshSignatureAlgorithm.SecurityKeyEd25519, "sk-ssh-ed25519@openssh.com", "sk-ssh-ed25519@openssh.com"),
        (
            SshSignatureAlgorithm.SecurityKeyEcdsaNistP256,
            "sk-ecdsa-sha2-nistp256@openssh.com",
            "sk-ecdsa-sha2-nistp256@openssh.com"
        ),
        (SshSignatureAlgorithm.RsaSha1, "ssh-rsa", "ssh-rsa"),
    ];

    // The names of certificates (PROTOCOL.certkeys of OpenSSH): the one that is negotiated and requested, and the one inside the
    // blob, in which the two differ for RSA alone. No signature carries either: it has the plain name also when a certificate
    // stands in the key's place.
    //
    // A table of its own, because it says which algorithms may touch a certificate. RsaSha1 has no row, and so no certificate is
    // shown, asked for or trusted by it, whichever list names it.
    private static readonly (SshSignatureAlgorithm Algorithm, string Name, string Type)[] Certificates =
    [
        (SshSignatureAlgorithm.Ed25519, "ssh-ed25519-cert-v01@openssh.com", "ssh-ed25519-cert-v01@openssh.com"),
        (
            SshSignatureAlgorithm.EcdsaNistP256,
            "ecdsa-sha2-nistp256-cert-v01@openssh.com",
            "ecdsa-sha2-nistp256-cert-v01@openssh.com"
        ),
        (
            SshSignatureAlgorithm.EcdsaNistP384,
            "ecdsa-sha2-nistp384-cert-v01@openssh.com",
            "ecdsa-sha2-nistp384-cert-v01@openssh.com"
        ),
        (
            SshSignatureAlgorithm.EcdsaNistP521,
            "ecdsa-sha2-nistp521-cert-v01@openssh.com",
            "ecdsa-sha2-nistp521-cert-v01@openssh.com"
        ),
        (SshSignatureAlgorithm.RsaSha512, "rsa-sha2-512-cert-v01@openssh.com", "ssh-rsa-cert-v01@openssh.com"),
        (SshSignatureAlgorithm.RsaSha256, "rsa-sha2-256-cert-v01@openssh.com", "ssh-rsa-cert-v01@openssh.com"),
        (SshSignatureAlgorithm.SecurityKeyEd25519, "sk-ssh-ed25519-cert-v01@openssh.com", "sk-ssh-ed25519-cert-v01@openssh.com"),
        (
            SshSignatureAlgorithm.SecurityKeyEcdsaNistP256,
            "sk-ecdsa-sha2-nistp256-cert-v01@openssh.com",
            "sk-ecdsa-sha2-nistp256-cert-v01@openssh.com"
        ),
    ];

    // Those that sign with the key in a certificate, and those that an authority signs a certificate with.
    public static IReadOnlyList<SshSignatureAlgorithm> ForCertificates { get; } = [.. Certificates.Select(row => row.Algorithm)];

    // The name in a signature and in the lists of a key exchange.
    public static string NameOf(SshSignatureAlgorithm algorithm) => RowOf(algorithm).Name;

    // The name under which a certificate over a key that signs this way is negotiated and requested. `algorithm` is one of
    // ForCertificates.
    public static string CertificateNameOf(SshSignatureAlgorithm algorithm)
    {
        foreach ((SshSignatureAlgorithm listed, string name, _) in Certificates)
        {
            if (listed == algorithm)
            {
                return name;
            }
        }

        throw new ArgumentOutOfRangeException(nameof(algorithm), algorithm, "No certificate goes by this signature algorithm.");
    }

    // Takes the name of an algorithm that signs with the key itself, and no certificate's.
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

    // Takes a certificate's name too, as the lists of a key exchange and of a login hold both kinds, and says which it was.
    public static bool TryParse(string wireName, out SshSignatureAlgorithm algorithm, out bool isCertificate)
    {
        isCertificate = false;
        if (TryParse(wireName, out algorithm))
        {
            return true;
        }

        foreach ((SshSignatureAlgorithm listed, string listedName, _) in Certificates)
        {
            if (listedName == wireName)
            {
                algorithm = listed;
                isCertificate = true;
                return true;
            }
        }

        return false;
    }

    // The type inside the blob of a key that signs this way.
    public static string KeyTypeOf(SshSignatureAlgorithm algorithm) => RowOf(algorithm).KeyType;

    // The type inside the blob of a certificate over a key of this type, which is one that a member of ForCertificates has.
    public static string CertificateTypeOf(string keyType)
    {
        foreach ((SshSignatureAlgorithm algorithm, _, string type) in Certificates)
        {
            if (KeyTypeOf(algorithm) == keyType)
            {
                return type;
            }
        }

        throw new ArgumentOutOfRangeException(nameof(keyType), keyType, "No certificate holds a key of this type.");
    }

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
