using Darkraise.Remote.Cryptography;

namespace Darkraise.AotTests.Modules;

// The key derivations of the Remote module against published answers: one of OpenBSD's regress suite, RFC 7693's example
// beside a shorter digest, and RFC 9106's three test vectors.
internal static class KeyDerivationChecks
{
    internal static void Register(List<Check> checks)
    {
        checks.Add(new(CryptographyChecks.Module, "bcrypt-pbkdf derives a key", BcryptPbkdfKey));
        checks.Add(new(CryptographyChecks.Module, "BLAKE2b hashes", Blake2bDigest));
        checks.Add(new(CryptographyChecks.Module, "Argon2 derives each kind's tag", Argon2Tags));
    }

    private static void BcryptPbkdfKey(CheckContext context)
    {
        byte[] key = new byte[32];
        BcryptPbkdf.Derive("password"u8, "salt"u8, rounds: 4, key, CancellationToken.None);
        CryptographyChecks.Expect(
            context,
            "bcrypt-pbkdf",
            "5bbf0cc293587f1c3635555c27796598d47e579071bf427e9d8fbe842aba34d9",
            key
        );
    }

    private static void Blake2bDigest(CheckContext context)
    {
        byte[] digest = new byte[32];
        Blake2b.Hash([], digest);
        CryptographyChecks.Expect(
            context,
            "BLAKE2b-256 of nothing",
            "0e5751c026e543b2e8ab2eb06099daa1d1e5df47778f7787faab45cdf12fe3a8",
            digest
        );
        digest = new byte[64];
        Blake2b.Hash("abc"u8, digest);
        CryptographyChecks.Expect(
            context,
            "BLAKE2b-512 of abc",
            "ba80a53f981c4d0d6a2797b69f12f6e94c212f14685ac4b74b12bb6fdbffa2d1"
                + "7d87c5392aab792dc252d5de4533cc9518d38aa8dbf1925ab92386edd4009923",
            digest
        );
    }

    private static void Argon2Tags(CheckContext context)
    {
        Tag(context, Argon2Kind.D, "512b391b6f1162975371d30919734294f868e3be3984f3c1a13a4db9fabe4acb");
        Tag(context, Argon2Kind.I, "c814d9d1dc7f37aa13f0d77f2494bda1c8de6b016dd388d29952a4c4672b6ce8");
        Tag(context, Argon2Kind.Id, "0d640df58d78766c08c037a34a8b53c9d01ef0452d75b65eb52520e96b01e659");
    }

    private static void Tag(CheckContext context, Argon2Kind kind, string expected)
    {
        byte[] password = new byte[32];
        byte[] salt = new byte[16];
        byte[] secret = new byte[8];
        byte[] data = new byte[12];
        Array.Fill(password, (byte)1);
        Array.Fill(salt, (byte)2);
        Array.Fill(secret, (byte)3);
        Array.Fill(data, (byte)4);
        byte[] tag = new byte[32];
        Argon2.Derive(
            kind,
            password,
            salt,
            secret,
            data,
            parallelism: 4,
            memoryKiB: 32,
            passes: 3,
            output: tag,
            CancellationToken.None
        );
        CryptographyChecks.Expect(context, $"Argon2 {kind}", expected, tag);
    }
}
