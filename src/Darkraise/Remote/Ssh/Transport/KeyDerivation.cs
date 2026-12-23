using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;

namespace Darkraise.Remote.Ssh.Transport;

// The keys of a connection, derived from K, H and the session id (RFC 4253 section 7.2). The secret is K as the method encodes
// it, with its length.
[Experimental("DRREMOTE001")]
internal static class KeyDerivation
{
    // Fills the key with HASH(K || H || letter || session id), and goes on with HASH(K || H || all bytes so far) where that
    // is too short.
    public static void Derive(
        HashAlgorithmName hash,
        ReadOnlySpan<byte> secret,
        ReadOnlySpan<byte> exchangeHash,
        ReadOnlySpan<byte> sessionId,
        char letter,
        Span<byte> key
    )
    {
        using IncrementalHash hasher = IncrementalHash.CreateHash(hash);
        Span<byte> block = stackalloc byte[SHA512.HashSizeInBytes];
        ReadOnlySpan<byte> letterByte = [(byte)letter];
        int filled = 0;
        while (filled < key.Length)
        {
            hasher.AppendData(secret);
            hasher.AppendData(exchangeHash);
            if (filled == 0)
            {
                hasher.AppendData(letterByte);
                hasher.AppendData(sessionId);
            }
            else
            {
                hasher.AppendData(key[..filled]);
            }

            int count = Math.Min(hasher.GetHashAndReset(block), key.Length - filled);
            block[..count].CopyTo(key[filled..]);
            filled += count;
        }

        CryptographicOperations.ZeroMemory(block);
    }

    // The cipher of one direction under the keys of an exchange. The keys themselves do not outlive the call.
    public static PacketCipher CreateCipher(
        KexAgreement agreement,
        bool toServer,
        HashAlgorithmName hash,
        ReadOnlySpan<byte> secret,
        ReadOnlySpan<byte> exchangeHash,
        ReadOnlySpan<byte> sessionId
    )
    {
        SshCipherAlgorithm cipher = toServer ? agreement.CipherToServer : agreement.CipherToClient;
        SshMacAlgorithm? mac = toServer ? agreement.MacToServer : agreement.MacToClient;
        (int keySize, int ivSize, int macKeySize) = PacketCipher.SizesOf(cipher, mac);

        Span<byte> derived = stackalloc byte[keySize + ivSize + macKeySize];
        Span<byte> key = derived[..keySize];
        Span<byte> iv = derived.Slice(keySize, ivSize);
        Span<byte> macKey = derived[(keySize + ivSize)..];
        try
        {
            Derive(hash, secret, exchangeHash, sessionId, toServer ? 'A' : 'B', iv);
            Derive(hash, secret, exchangeHash, sessionId, toServer ? 'C' : 'D', key);
            Derive(hash, secret, exchangeHash, sessionId, toServer ? 'E' : 'F', macKey);
            return PacketCipher.Create(cipher, mac, key, iv, macKey);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(derived);
        }
    }
}
