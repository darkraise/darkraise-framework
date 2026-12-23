using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Keys.Parsers;

// The object identifiers in ASN.1 key files: those the readers know, and the names of others for a refusal to say.
[Experimental("DRREMOTE001")]
internal static class KeyFileOids
{
    public const string Ed25519 = "1.3.101.112";
    public const string Rsa = "1.2.840.113549.1.1.1";
    public const string EcPublicKey = "1.2.840.10045.2.1";

    public const string NistP256 = "1.2.840.10045.3.1.7";
    public const string NistP384 = "1.3.132.0.34";
    public const string NistP521 = "1.3.132.0.35";

    public const string Pbes2 = "1.2.840.113549.1.5.13";
    public const string Pbkdf2 = "1.2.840.113549.1.5.12";
    public const string HmacSha1 = "1.2.840.113549.2.7";
    public const string HmacSha256 = "1.2.840.113549.2.9";
    public const string HmacSha384 = "1.2.840.113549.2.10";
    public const string HmacSha512 = "1.2.840.113549.2.11";
    public const string Aes128Cbc = "2.16.840.1.101.3.4.1.2";
    public const string Aes192Cbc = "2.16.840.1.101.3.4.1.22";
    public const string Aes256Cbc = "2.16.840.1.101.3.4.1.42";

    // The name of an algorithm this module does not read, for those that key files are known to use, else the identifier itself.
    public static string NameOf(string oid) =>
        oid switch
        {
            "1.2.840.10040.4.1" => "DSA",
            "1.2.840.113549.1.1.10" => "RSA-PSS",
            "1.3.101.110" => "X25519",
            "1.3.101.111" => "X448",
            "1.3.101.113" => "Ed448",
            "1.3.132.0.10" => "secp256k1",
            "1.3.132.0.33" => "NIST P-224",
            "1.3.36.3.3.2.8.1.1.7" => "brainpoolP256r1",
            "1.3.36.3.3.2.8.1.1.11" => "brainpoolP384r1",
            "1.3.36.3.3.2.8.1.1.13" => "brainpoolP512r1",
            "1.2.840.113549.1.5.1" => "PBES1 (MD2 with DES)",
            "1.2.840.113549.1.5.3" => "PBES1 (MD5 with DES)",
            "1.2.840.113549.1.5.4" => "PBES1 (MD2 with RC2)",
            "1.2.840.113549.1.5.6" => "PBES1 (MD5 with RC2)",
            "1.2.840.113549.1.5.10" => "PBES1 (SHA-1 with DES)",
            "1.2.840.113549.1.5.11" => "PBES1 (SHA-1 with RC2)",
            "1.2.840.113549.1.12.1.1" => "PBES1 (SHA-1 with 128-bit RC4)",
            "1.2.840.113549.1.12.1.2" => "PBES1 (SHA-1 with 40-bit RC4)",
            "1.2.840.113549.1.12.1.3" => "PBES1 (SHA-1 with 3DES)",
            "1.2.840.113549.1.12.1.4" => "PBES1 (SHA-1 with two-key 3DES)",
            "1.2.840.113549.1.12.1.5" => "PBES1 (SHA-1 with 128-bit RC2)",
            "1.2.840.113549.1.12.1.6" => "PBES1 (SHA-1 with 40-bit RC2)",
            "1.3.6.1.4.1.11591.4.11" => "scrypt",
            "1.2.840.113549.2.8" => "HMAC with SHA-224",
            "1.3.14.3.2.7" => "DES",
            "1.2.840.113549.3.7" => "3DES",
            "1.2.840.113549.3.2" => "RC2",
            "2.16.840.1.101.3.4.1.6" or "2.16.840.1.101.3.4.1.26" or "2.16.840.1.101.3.4.1.46" => "AES-GCM",
            _ => oid,
        };
}
