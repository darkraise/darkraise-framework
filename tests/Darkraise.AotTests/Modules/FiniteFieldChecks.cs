using System.Security.Cryptography;
using Darkraise.Remote.Cryptography;

namespace Darkraise.AotTests.Modules;

internal static class FiniteFieldChecks
{
    internal static void Register(List<Check> checks) =>
        checks.Add(new(CryptographyChecks.Module, "Finite-field Diffie-Hellman in groups 14, 16 and 18", DiffieHellman));

    // The private key is 01 02 03 ... and the peer's public key 9. The hashes are of Python's pow(2, x, p) and pow(9, x, p).
    private static void DiffieHellman(CheckContext context)
    {
        Agrees(
            context,
            "group 14",
            DiffieHellmanGroup.Group14,
            "0b9cb9036d2a594a7e3b43169bdf47ee9c7b64a2292203f1bb137b0b648d7e3c",
            "792f248b0f7fbdce85882cc8ee83c5ab1e46becd768aba53a39d99cb303558d3"
        );
        Agrees(
            context,
            "group 16",
            DiffieHellmanGroup.Group16,
            "98c3085677538ebfdd402b16495acba6e957e790870ccdca22443050c2fe4768",
            "91e413deb048f7fc57b5041491909afffc3b3b780965c8dc6f8073d2642705f3"
        );
        Agrees(
            context,
            "group 18",
            DiffieHellmanGroup.Group18,
            "86b83427a715cae1ac4f0f7ce33a65bdce79ab5608db0fb2aad514b29f74e68a",
            "4c2c56f4b8e995bf4fb43d913474ad8d68892c308e120740b204008dde7169b5"
        );
    }

    private static void Agrees(
        CheckContext context,
        string name,
        DiffieHellmanGroup group,
        string publicKeyHash,
        string secretHash
    )
    {
        byte[] privateKey = [.. Enumerable.Range(1, group.PrivateKeySize).Select(i => (byte)i)];
        byte[] output = new byte[group.ModulusSize];
        group.PublicKey(privateKey, output);
        CryptographyChecks.Expect(context, $"{name}: the hash of the public key", publicKeyHash, SHA256.HashData(output));

        context.Require(group.TryAgree(privateKey, [9], output), $"{name}: the peer's key 9 was refused");
        CryptographyChecks.Expect(context, $"{name}: the hash of the shared secret", secretHash, SHA256.HashData(output));
        context.Require(!group.TryAgree(privateKey, [1], output), $"{name}: the peer's key 1 was accepted");
    }
}
