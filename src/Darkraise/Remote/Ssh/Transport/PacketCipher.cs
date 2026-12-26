using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;

namespace Darkraise.Remote.Ssh.Transport;

// What one set of keys does to the packets of one direction, in place: it reads their length, encrypts or decrypts the rest and
// writes or checks the tag. PacketSealer and PacketOpener do the framing around it and count the packets.
// An instance takes the packets of its direction one at a time and in their order, because AES-GCM has a counter of its own and
// AES-CTR one keystream for all of them. No call allocates. Dispose counts as a call: it clears the keys.
[Experimental("DRREMOTE001")]
internal abstract class PacketCipher : IDisposable
{
    // The size of packet_length, the field every packet starts with (RFC 4253 section 6).
    internal const int LengthFieldSize = sizeof(uint);

    // The bytes that ReadLength needs: the length field, or more where a cipher encrypts the field with what stands behind it.
    internal abstract int HeaderSize { get; }

    // A packet is padded to a multiple of this: the block of the cipher, and 8 where that is smaller or there is no cipher yet.
    internal abstract int BlockSize { get; }

    // Whether that multiple includes the length field. RFC 4253 section 6 says so; the AEAD ciphers and encrypt-then-MAC, which
    // do not encrypt the field with the rest, leave it out.
    internal abstract bool CountsLengthField { get; }

    // The size of the tag or MAC behind the padding.
    internal abstract int TagSize { get; }

    // The framing before the first NEWKEYS: no encryption and no tag.
    internal static PacketCipher Clear() => new ClearPacketCipher();

    // The sizes of what a key exchange derives for one direction. A cipher in counter mode needs a MAC; for one that has a tag of
    // its own the MAC is null, because none was agreed on.
    internal static (int Key, int Iv, int MacKey) SizesOf(SshCipherAlgorithm cipher, SshMacAlgorithm? mac) =>
        (cipher, mac) switch
        {
            (SshCipherAlgorithm.Aes256Gcm, null) => (32, GcmPacketCipher.NonceSize, 0),
            (SshCipherAlgorithm.Aes128Gcm, null) => (16, GcmPacketCipher.NonceSize, 0),
            (SshCipherAlgorithm.ChaCha20Poly1305, null) => (64, 0, 0),
            (SshCipherAlgorithm.Aes256Ctr, { } hmac) => (32, 16, HmacOf(hmac).KeySize),
            (SshCipherAlgorithm.Aes128Ctr, { } hmac) => (16, 16, HmacOf(hmac).KeySize),
            _ => throw new ArgumentException($"The cipher {cipher} does not go with {mac?.ToString() ?? "no MAC"}.", nameof(mac)),
        };

    internal static PacketCipher Create(
        SshCipherAlgorithm cipher,
        SshMacAlgorithm? mac,
        ReadOnlySpan<byte> key,
        ReadOnlySpan<byte> iv,
        ReadOnlySpan<byte> macKey
    )
    {
        (int keySize, int ivSize, int macKeySize) = SizesOf(cipher, mac);
        RequireSize(key, keySize, nameof(key));
        RequireSize(iv, ivSize, nameof(iv));
        RequireSize(macKey, macKeySize, nameof(macKey));

        if (mac is not { } hmac)
        {
            return cipher == SshCipherAlgorithm.ChaCha20Poly1305 ? new ChaChaPacketCipher(key) : new GcmPacketCipher(key, iv);
        }

        // SizesOf has refused every other pair, so a MAC means counter mode.
        (HashAlgorithmName hash, _, bool isEncryptThenMac) = HmacOf(hmac);
        return isEncryptThenMac
            ? new CtrEtmPacketCipher(key, iv, hash, macKey)
            : new CtrEncryptAndMacPacketCipher(key, iv, hash, macKey);
    }

    // The packet_length in the header, once a packet and before anything vouches for it. A cipher that encrypts more than the
    // length field with it decrypts the header in place, and does not touch it again.
    internal abstract uint ReadLength(uint sequenceNumber, Span<byte> header);

    // Checks the tag and decrypts. The packet is whole, from packet_length to the end of the tag, and its header is as ReadLength
    // left it. False: the tag does not hold, and nothing in the packet may be used.
    internal abstract bool TryOpen(uint sequenceNumber, Span<byte> packet);

    // Encrypts a packet whose last TagSize bytes are free, and writes the tag there.
    internal abstract void Seal(uint sequenceNumber, Span<byte> packet);

    public abstract void Dispose();

    // An HMAC of SSH has a key as long as its hash (RFC 4253 section 6.4, RFC 6668 section 2).
    private static (HashAlgorithmName Hash, int KeySize, bool IsEncryptThenMac) HmacOf(SshMacAlgorithm mac) =>
        mac switch
        {
            SshMacAlgorithm.HmacSha512Etm => (HashAlgorithmName.SHA512, HMACSHA512.HashSizeInBytes, true),
            SshMacAlgorithm.HmacSha256Etm => (HashAlgorithmName.SHA256, HMACSHA256.HashSizeInBytes, true),
            SshMacAlgorithm.HmacSha1Etm => (HashAlgorithmName.SHA1, HMACSHA1.HashSizeInBytes, true),
            SshMacAlgorithm.HmacSha512 => (HashAlgorithmName.SHA512, HMACSHA512.HashSizeInBytes, false),
            SshMacAlgorithm.HmacSha256 => (HashAlgorithmName.SHA256, HMACSHA256.HashSizeInBytes, false),
            SshMacAlgorithm.HmacSha1 => (HashAlgorithmName.SHA1, HMACSHA1.HashSizeInBytes, false),
            _ => throw new ArgumentOutOfRangeException(nameof(mac), mac, "The module has no such MAC."),
        };

    // AesGcm would take a key of another size and be another cipher.
    private static void RequireSize(ReadOnlySpan<byte> value, int size, string name)
    {
        if (value.Length != size)
        {
            throw new ArgumentException(
                string.Create(CultureInfo.InvariantCulture, $"It has {value.Length} bytes; this cipher takes {size}."),
                name
            );
        }
    }
}
