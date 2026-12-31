using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Tests.Remote.Ssh.Transport;

// The exchange hash and the keys that come from it. The expected values are worked out here with one hash over one array each.
public sealed class KeyDerivationTests
{
    // K as an mpint of 32 bytes. H and the session id differ, as they do from the second exchange on.
    private static readonly byte[] Secret = [0, 0, 0, 33, 0, .. Enumerable.Range(0x80, 32).Select(value => (byte)value)];
    private static readonly byte[] SessionId = [.. Enumerable.Range(1, 48).Select(value => (byte)value)];

    // RFC 4253 section 8, with the fields of RFC 5656 section 4. The fields of the method and K come encoded and gain no
    // length.
    [Theory]
    [InlineData("SHA256")]
    [InlineData("SHA384")]
    [InlineData("SHA512")]
    public void The_exchange_hash_covers_every_part_in_its_place(string name)
    {
        var hash = new HashAlgorithmName(name);
        byte[] clientLine = Encoding.ASCII.GetBytes("SSH-2.0-client");
        byte[] serverLine = Encoding.ASCII.GetBytes("SSH-2.0-server with a comment");
        byte[] clientKexInit = [.. Enumerable.Repeat((byte)20, 1500)];
        byte[] serverKexInit = [.. Enumerable.Repeat((byte)21, 700)];
        byte[] hostKey = Encoding.ASCII.GetBytes("K_S");
        byte[] hashFields = [.. Prefixed(Encoding.ASCII.GetBytes("Q_C")), .. Prefixed(Encoding.ASCII.GetBytes("Q_S"))];
        byte[] everything =
        [
            .. Prefixed(clientLine),
            .. Prefixed(serverLine),
            .. Prefixed(clientKexInit),
            .. Prefixed(serverKexInit),
            .. Prefixed(hostKey),
            .. hashFields,
            .. Secret,
        ];

        byte[] computed = ExchangeHash.Compute(
            hash,
            clientLine,
            serverLine,
            clientKexInit,
            serverKexInit,
            hostKey,
            hashFields,
            Secret
        );

        Assert.Equal(CryptographicOperations.HashData(hash, everything), computed);
    }

    // Lengths around one, two and three hashes, and those that the ciphers and MACs take.
    [Theory]
    [InlineData("SHA256")]
    [InlineData("SHA384")]
    [InlineData("SHA512")]
    public void A_key_is_as_long_as_it_is_asked_for(string name)
    {
        var hash = new HashAlgorithmName(name);
        byte[] exchangeHash = CryptographicOperations.HashData(hash, SessionId);
        foreach (char letter in "ABCDEF")
        {
            byte[] expected = Derived(hash, exchangeHash, letter, 200);
            foreach (
                int length in new[] { 0, 1, 12, 16, 20, 31, 32, 33, 47, 48, 49, 63, 64, 65, 96, 97, 128, 129, 192, 193, 200 }
            )
            {
                byte[] key = new byte[length];
                KeyDerivation.Derive(hash, Secret, exchangeHash, SessionId, letter, key);
                Assert.True(expected.AsSpan(0, length).SequenceEqual(key), $"{length} bytes for {letter}");
            }
        }
    }

    // A and B are the IVs to the server and to the client, C and D the cipher keys, E and F the MAC keys. The other direction
    // of the agreement has another cipher, so that taking the wrong one shows.
    [Theory]
    [InlineData(SshCipherAlgorithm.Aes256Gcm, 32, 12, 0)]
    [InlineData(SshCipherAlgorithm.Aes128Gcm, 16, 12, 0)]
    [InlineData(SshCipherAlgorithm.ChaCha20Poly1305, 64, 0, 0)]
    [InlineData(SshCipherAlgorithm.Aes256Ctr, 32, 16, 64)]
    [InlineData(SshCipherAlgorithm.Aes128Ctr, 16, 16, 32)]
    public void Each_direction_has_the_cipher_and_the_keys_of_its_own(
        SshCipherAlgorithm cipher,
        int keySize,
        int ivSize,
        int macKeySize
    )
    {
        HashAlgorithmName hash = HashAlgorithmName.SHA256;
        byte[] exchangeHash = SHA256.HashData(SessionId);
        SshMacAlgorithm? mac = MacOf(cipher);
        SshCipherAlgorithm otherCipher =
            cipher == SshCipherAlgorithm.Aes256Ctr ? SshCipherAlgorithm.Aes128Ctr : SshCipherAlgorithm.Aes256Ctr;
        foreach (bool toServer in new[] { true, false })
        {
            var agreement = new KexAgreement
            {
                KeyExchange = SshKeyExchangeAlgorithm.Curve25519Sha256,
                HostKey = SshSignatureAlgorithm.Ed25519,
                CipherToServer = toServer ? cipher : otherCipher,
                CipherToClient = toServer ? otherCipher : cipher,
                MacToServer = toServer ? mac : MacOf(otherCipher),
                MacToClient = toServer ? MacOf(otherCipher) : mac,
            };
            using PacketCipher expected = PacketCipher.Create(
                cipher,
                mac,
                Derived(hash, exchangeHash, toServer ? 'C' : 'D', keySize),
                Derived(hash, exchangeHash, toServer ? 'A' : 'B', ivSize),
                Derived(hash, exchangeHash, toServer ? 'E' : 'F', macKeySize)
            );

            using PacketCipher created = KeyDerivation.CreateCipher(agreement, toServer, hash, Secret, exchangeHash, SessionId);

            Assert.Equal(Sealed(expected), Sealed(created));
        }
    }

    // packet_length 32, that many bytes, and room for the tag.
    private static byte[] Sealed(PacketCipher cipher)
    {
        byte[] packet = [0, 0, 0, 32, .. Enumerable.Range(0, 32).Select(value => (byte)value), .. new byte[cipher.TagSize]];
        cipher.Seal(7, packet);
        return packet;
    }

    private static SshMacAlgorithm? MacOf(SshCipherAlgorithm cipher) =>
        cipher switch
        {
            SshCipherAlgorithm.Aes256Ctr => SshMacAlgorithm.HmacSha512Etm,
            SshCipherAlgorithm.Aes128Ctr => SshMacAlgorithm.HmacSha256Etm,
            _ => null,
        };

    // RFC 4253 section 7.2: K1 = HASH(K || H || letter || session id), K2 = HASH(K || H || K1), K3 = HASH(K || H || K1 || K2).
    private static byte[] Derived(HashAlgorithmName hash, byte[] exchangeHash, char letter, int length)
    {
        byte[] input = [.. Secret, .. exchangeHash, (byte)letter, .. SessionId];
        byte[] key = CryptographicOperations.HashData(hash, input);
        while (key.Length < length)
        {
            input = [.. Secret, .. exchangeHash, .. key];
            key = [.. key, .. CryptographicOperations.HashData(hash, input)];
        }

        return key[..length];
    }

    private static byte[] Prefixed(byte[] value)
    {
        byte[] bytes = new byte[4 + value.Length];
        BinaryPrimitives.WriteInt32BigEndian(bytes, value.Length);
        value.CopyTo(bytes, 4);
        return bytes;
    }
}
