using Darkraise.Remote.Cryptography;

namespace Darkraise.AotTests.Modules;

// Known answers for the seeds d = 00..1f and z = 20..3f and the message m = 40..5f. The platform's ML-KEM gives the same keys
// from the seeds and the same secrets from the ciphertexts.
internal static class MlKemChecks
{
    internal static void Register(List<Check> checks)
    {
        checks.Add(new(CryptographyChecks.Module, "Keccak reads SHAKE128 past its first block", Shake));
        checks.Add(new(CryptographyChecks.Module, "ML-KEM-768 from its seeds to both secrets", MlKem));
        checks.Add(new(CryptographyChecks.Module, "ML-KEM-768 key pairs, managed and the system's", Pairs));
    }

    private static void Shake(CheckContext context)
    {
        byte[] output = new byte[200];
        Keccak.Reader reader = Keccak.Shake128("abc"u8);
        reader.Read(output.AsSpan(0, 5));
        reader.Read(output.AsSpan(5));
        CryptographyChecks.Expect(
            context,
            "SHAKE128 of abc from byte 168 on",
            "6aa01b3f5af057805f973ff8ecb8b226ac32ada6f01c1fcd4818cb006aa5b4cd",
            output.AsSpan(Keccak.Shake128Rate)
        );
    }

    private static void MlKem(CheckContext context)
    {
        byte[] seeds = [.. Enumerable.Range(0, 96).Select(i => (byte)i)];
        byte[] ek = new byte[MlKem768.EncapsulationKeySize];
        byte[] dk = new byte[MlKem768.DecapsulationKeySize];
        byte[] c = new byte[MlKem768.CiphertextSize];
        byte[] k = new byte[MlKem768.SharedSecretSize];
        MlKem768.KeyGen(seeds.AsSpan(0, 32), seeds.AsSpan(32, 32), ek, dk);
        MlKem768.Encaps(ek, seeds.AsSpan(64, 32), c, k);
        byte[] digest = new byte[Keccak.Sha3_256Size];
        Keccak.Sha3_256([.. ek, .. dk, .. c, .. k], digest);
        CryptographyChecks.Expect(
            context,
            "the hash of the keys, the ciphertext and the secret",
            "04182bace5128633e0238b75c770fff441992a875058fec5b1c75a2bc9d0ca00",
            digest
        );

        MlKem768.Decaps(dk, c, k);
        CryptographyChecks.Expect(context, "the secret", "9cddd089ffe70e3996e76f7c8d06746df34d07e8657bc0fcf2bb0e1c3084aea1", k);
        c[0] ^= 1;
        MlKem768.Decaps(dk, c, k);
        CryptographyChecks.Expect(
            context,
            "the implicit rejection",
            "dcfc80c6db46ff7028e3a4398651c063ae7a42c107a6dc8cb07141861698ab92",
            k
        );
    }

    private static void Pairs(CheckContext context)
    {
        using MlKem768KeyPair managed = MlKem768KeyPair.Generate(managed: true);
        using MlKem768KeyPair own = MlKem768KeyPair.Generate();
        foreach (MlKem768KeyPair pair in new[] { managed, own })
        {
            byte[] c = new byte[MlKem768.CiphertextSize];
            byte[] sent = new byte[MlKem768.SharedSecretSize];
            byte[] received = new byte[MlKem768.SharedSecretSize];
            context.Require(MlKem768KeyPair.TryEncapsulate(pair.EncapsulationKey, c, sent), "the pair's own key was refused");
            context.Require(pair.TryDecapsulate(c, received), "the ciphertext was refused");
            context.Require(sent.AsSpan().SequenceEqual(received), "the two sides have different secrets");
        }
    }
}
