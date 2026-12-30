using System.Buffers.Binary;
using System.Security.Cryptography;
using Darkraise.Remote.Cryptography;

namespace Darkraise.AotTests.Modules;

// The Remote module's curves and ciphers against the answers of their specifications. OpenSSH publishes none for its packet
// cipher, so those were worked out with OpenSSL from its PROTOCOL.chacha20poly1305. The other kernels are in MlKemChecks,
// KeyDerivationChecks and FiniteFieldChecks, and the vector paths in SimdChecks.
internal static class CryptographyChecks
{
    internal const string Module = "Remote/Cryptography";

    internal static void Register(List<Check> checks)
    {
        checks.Add(new(Module, "X25519 agrees on a secret", X25519Exchange));
        checks.Add(new(Module, "Ed25519 signs and verifies", Ed25519Signature));
        checks.Add(new(Module, "OpenSSH ChaCha20-Poly1305 seals and opens packets", ChaChaPolyPackets));
        checks.Add(new(Module, "AES-CTR encrypts and decrypts in parts", AesCounterMode));
    }

    internal static void Expect(CheckContext context, string what, string expected, ReadOnlySpan<byte> actual)
    {
        string hex = Convert.ToHexStringLower(actual);
        context.Require(hex == expected, $"{what} is {hex}, expected {expected}");
    }

    // RFC 7748 section 6.1, and the point zero, which gives zero for every private key and is refused.
    private static void X25519Exchange(CheckContext context)
    {
        byte[] alice = Convert.FromHexString("77076d0a7318a57d3c16c17251b26645df4c2f87ebc0992ab177fba51db92c2a");
        byte[] bob = Convert.FromHexString("5dab087e624a8a4b79e17f8b83800ee66f3bb1292618b6fd1c2f8b27ff88e0eb");
        byte[] bobPublic = new byte[X25519.KeySize];
        X25519.PublicKey(bob, bobPublic);
        Expect(context, "Bob's public key", "de9edb7d7b7dc1b4d35b61c2ece435373f8343c85b78674dadfc7e146f882b4f", bobPublic);

        byte[] secret = new byte[X25519.KeySize];
        context.Require(X25519.TryAgree(alice, bobPublic, secret), "Bob's public key was refused");
        Expect(context, "the secret", "4a5d9d5ba4ce2de1728e3bf480350f25e07e21c947d19e3376f09b3c1e161742", secret);

        context.Require(!X25519.TryAgree(alice, new byte[X25519.KeySize], secret), "the point zero was accepted");
        Expect(context, "the refused secret", new string('0', 2 * X25519.KeySize), secret);
    }

    // RFC 8032 section 7.1, TEST 3. The equation holds for S + L as it does for S, so only the check of the range refuses the
    // last signature.
    private static void Ed25519Signature(CheckContext context)
    {
        byte[] seed = Convert.FromHexString("c5aa8df43f9f837bedb7442f31dcb7b166d38535076f094b85ce3a2e0b4458f7");
        byte[] message = [0xaf, 0x82];
        byte[] publicKey = new byte[Ed25519.PublicKeySize];
        Ed25519.PublicKey(seed, publicKey);
        Expect(context, "the public key", "fc51cd8e6218a1a38da47ed00230f0580816ed13ba3303ac5deb911548908025", publicKey);

        byte[] signature = new byte[Ed25519.SignatureSize];
        Ed25519.Sign(seed, publicKey, message, signature);
        Expect(
            context,
            "the signature",
            "6291d657deec24024827e69c3abe01a30ce548a284743a445e3680d7db5ac3ac18ff9b538d16f290ae67f760984dc6594a7c15e9716ed28d"
                + "c027beceea1ec40a",
            signature
        );
        context.Require(Ed25519.Verify(publicKey, message, signature), "the signature was refused");
        context.Require(!Ed25519.Verify(publicKey, [0xaf, 0x83], signature), "the signature was accepted for another message");

        Convert.FromHexString("05d391b0a77904e98404ef037747a56e4a7c15e9716ed28dc027beceea1ec41a").CopyTo(signature, 32);
        context.Require(!Ed25519.Verify(publicKey, message, signature), "the signature was accepted with S + L");
    }

    // The key is the bytes 0 to 63. The first packet is one keystroke, too short for any vector path; the second reaches the
    // widest one this build has.
    private static void ChaChaPolyPackets(CheckContext context)
    {
        const uint sequenceNumber = 0x01020304;
        const string plaintext = "000000180d5e000000000000000177aaaaaaaaaaaaaaaaaaaaaaaaaa";
        const string ciphertext = "bc7980639b9c1cb2db1126a9d46c535602eaf0deab87be7d9913c774";
        byte[] key = [.. Enumerable.Range(0, OpenSshChaChaPoly.KeySize).Select(i => (byte)i)];
        using OpenSshChaChaPoly cipher = new(key);
        byte[] tag = new byte[OpenSshChaChaPoly.TagSize];

        byte[] packet = Convert.FromHexString(plaintext);
        cipher.Seal(sequenceNumber, packet, tag);
        Expect(context, "the sealed packet", ciphertext, packet);
        Expect(context, "its tag", "79ee2d3829eb0c5e09c097a9731e3a7f", tag);

        uint length = cipher.DecryptLength(sequenceNumber, packet.AsSpan(0, OpenSshChaChaPoly.LengthSize));
        context.Require(length == 24, $"the packet's length is {length}, expected 24");
        context.Require(!cipher.TryOpen(sequenceNumber + 1, packet, tag), "the packet opened under another sequence number");
        Expect(context, "the refused packet", ciphertext, packet);
        context.Require(cipher.TryOpen(sequenceNumber, packet, tag), "the packet did not open");
        Expect(context, "the opened packet", plaintext, packet);

        const int longLength = 1100;
        packet = new byte[OpenSshChaChaPoly.LengthSize + longLength];
        BinaryPrimitives.WriteInt32BigEndian(packet, longLength);
        for (int i = 0; i < longLength; i++)
            packet[OpenSshChaChaPoly.LengthSize + i] = (byte)((7 * i) + 255);
        cipher.Seal(uint.MaxValue, packet, tag);
        Expect(
            context,
            "the hash of the long packet and its tag",
            "304cd53053c49b42d062da3b4eed70605911e23c891958c2df4e9526223ffb1b",
            SHA256.HashData([.. packet, .. tag])
        );
    }

    // NIST SP 800-38A sections F.5.1 and F.5.5, the two key sizes SSH uses, in two parts that meet inside a block.
    private static void AesCounterMode(CheckContext context)
    {
        const string plaintext =
            "6bc1bee22e409f96e93d7e117393172aae2d8a571e03ac9c9eb76fac45af8e5130c81c46a35ce411e5fbc1191a0a52eff69f2445df4f9b17"
            + "ad2b417be66c3710";
        (string Name, string Key, string Ciphertext)[] vectors =
        [
            (
                "AES-128-CTR",
                "2b7e151628aed2a6abf7158809cf4f3c",
                "874d6191b620e3261bef6864990db6ce9806f66b7970fdff8617187bb9fffdff5ae4df3edbd5d35e5b4f09020db03eab1e031dda2fbe03d1"
                    + "792170a0f3009cee"
            ),
            (
                "AES-256-CTR",
                "603deb1015ca71be2b73aef0857d77811f352c073b6108d72d9810a30914dff4",
                "601ec313775789a5b7a7f504bbf3d228f443e3ca4d62b59aca84e990cacaf5c52b0930daa23de94ce87017ba2d84988ddfc9c58db67aada6"
                    + "13c2dd08457941a6"
            ),
        ];
        foreach ((string name, string key, string ciphertext) in vectors)
        {
            byte[] data = Convert.FromHexString(plaintext);
            Transform(key, data);
            Expect(context, name, ciphertext, data);
            Transform(key, data);
            Expect(context, name + " decrypted", plaintext, data);
        }
    }

    private static void Transform(string key, byte[] data)
    {
        const int firstPart = 21;
        using AesCtr cipher = new(Convert.FromHexString(key), Convert.FromHexString("f0f1f2f3f4f5f6f7f8f9fafbfcfdfeff"));
        cipher.Transform(data.AsSpan(0, firstPart));
        cipher.Transform(data.AsSpan(firstPart));
    }
}
