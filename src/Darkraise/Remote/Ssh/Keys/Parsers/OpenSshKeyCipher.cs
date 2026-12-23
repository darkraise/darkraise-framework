using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Darkraise.Remote.Cryptography;

namespace Darkraise.Remote.Ssh.Keys.Parsers;

// The ciphers that ssh-keygen -Z offers, but for 3DES, and "none". The sizes are in bytes: those of the key and the IV that
// bcrypt has to make, the block that the private section is filled up to, and the tag behind it. Each file has a key of its own,
// so there is one message, whose nonce or packet number may be fixed.
[Experimental("DRREMOTE001")]
internal sealed class OpenSshKeyCipher
{
    private static readonly OpenSshKeyCipher[] All =
    [
        new("none", Mode.None, keySize: 0, ivSize: 0, blockSize: 8, tagSize: 0),
        new("aes128-ctr", Mode.Counter, keySize: 16, ivSize: 16, blockSize: 16, tagSize: 0),
        new("aes192-ctr", Mode.Counter, keySize: 24, ivSize: 16, blockSize: 16, tagSize: 0),
        new("aes256-ctr", Mode.Counter, keySize: 32, ivSize: 16, blockSize: 16, tagSize: 0),
        new("aes128-cbc", Mode.Chained, keySize: 16, ivSize: 16, blockSize: 16, tagSize: 0),
        new("aes192-cbc", Mode.Chained, keySize: 24, ivSize: 16, blockSize: 16, tagSize: 0),
        new("aes256-cbc", Mode.Chained, keySize: 32, ivSize: 16, blockSize: 16, tagSize: 0),
        new("aes128-gcm@openssh.com", Mode.Galois, keySize: 16, ivSize: 12, blockSize: 16, tagSize: 16),
        new("aes256-gcm@openssh.com", Mode.Galois, keySize: 32, ivSize: 12, blockSize: 16, tagSize: 16),
        new("chacha20-poly1305@openssh.com", Mode.ChaChaPoly, keySize: 64, ivSize: 0, blockSize: 8, tagSize: 16),
    ];

    private readonly string _name;
    private readonly Mode _mode;

    private OpenSshKeyCipher(string name, Mode mode, int keySize, int ivSize, int blockSize, int tagSize)
    {
        _name = name;
        _mode = mode;
        KeySize = keySize;
        IvSize = ivSize;
        BlockSize = blockSize;
        TagSize = tagSize;
    }

    private enum Mode
    {
        None,
        Counter,
        Chained,
        Galois,
        ChaChaPoly,
    }

    public bool Encrypts => _mode != Mode.None;

    public int KeySize { get; }

    public int IvSize { get; }

    public int BlockSize { get; }

    public int TagSize { get; }

    public static bool TryGet(ReadOnlySpan<byte> name, [NotNullWhen(true)] out OpenSshKeyCipher? cipher)
    {
        foreach (OpenSshKeyCipher candidate in All)
        {
            if (Ascii.Equals(name, candidate._name))
            {
                cipher = candidate;
                return true;
            }
        }

        cipher = null;
        return false;
    }

    // False when the tag does not hold, before anything is decrypted. A cipher without a tag always succeeds, and what comes out
    // tells whether the key was right. The spans have the sizes above, and the ciphertext and the plaintext do not overlap.
    public bool TryDecrypt(
        ReadOnlySpan<byte> key,
        ReadOnlySpan<byte> iv,
        ReadOnlySpan<byte> ciphertext,
        ReadOnlySpan<byte> tag,
        Span<byte> plaintext
    )
    {
        switch (_mode)
        {
            case Mode.Counter:
                using (var counter = new AesCtr(key, iv))
                {
                    ciphertext.CopyTo(plaintext);
                    counter.Transform(plaintext);
                    return true;
                }

            case Mode.Chained:
                using (Aes aes = Aes.Create())
                {
                    aes.SetKey(key);
                    aes.DecryptCbc(ciphertext, iv, plaintext, PaddingMode.None);
                    return true;
                }

            case Mode.Galois:
                return TryOpenGalois(key, iv, ciphertext, tag, plaintext);

            case Mode.ChaChaPoly:
                return TryOpenChaChaPoly(key, ciphertext, tag, plaintext);

            default:
                ciphertext.CopyTo(plaintext);
                return true;
        }
    }

    private static bool TryOpenGalois(
        ReadOnlySpan<byte> key,
        ReadOnlySpan<byte> nonce,
        ReadOnlySpan<byte> ciphertext,
        ReadOnlySpan<byte> tag,
        Span<byte> plaintext
    )
    {
        using var gcm = new AesGcm(key, tag.Length);
        try
        {
            gcm.Decrypt(nonce, ciphertext, tag, plaintext);
            return true;
        }
        catch (AuthenticationTagMismatchException)
        {
            return false;
        }
    }

    // The packet cipher's rule for packet number 0, without the length field that a packet has in front: the second half of the
    // key, which would encrypt it, is not used, and the tag is over the ciphertext alone. The nonce is zero, block 0 makes the
    // key of the tag, and the text starts at block 1.
    private static bool TryOpenChaChaPoly(
        ReadOnlySpan<byte> key,
        ReadOnlySpan<byte> ciphertext,
        ReadOnlySpan<byte> tag,
        Span<byte> plaintext
    )
    {
        Span<uint> state = stackalloc uint[ChaCha20.StateWords];
        Span<byte> block = stackalloc byte[ChaCha20.BlockSize];
        Span<byte> expected = stackalloc byte[Poly1305.TagSize];
        try
        {
            state.Clear();
            ChaCha20.SetKey(state, key[..ChaCha20.KeySize]);
            ChaCha20.Block(state, block);
            Poly1305 mac = default;
            mac.Init(block[..Poly1305.KeySize]);
            mac.Update(ciphertext);
            mac.Finish(expected);
            if (!CryptographicOperations.FixedTimeEquals(expected, tag))
            {
                return false;
            }

            state[12] = 1;
            ChaCha20.Xor(state, ciphertext, plaintext);
            return true;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(state));
            CryptographicOperations.ZeroMemory(block);
            CryptographicOperations.ZeroMemory(expected);
        }
    }
}
