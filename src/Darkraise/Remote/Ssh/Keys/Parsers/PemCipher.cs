using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;

namespace Darkraise.Remote.Ssh.Keys.Parsers;

// AES in CBC mode with the padding of PKCS#7, as both encrypted PEM forms use it. Nothing vouches for the data: a wrong key
// shows in the padding or, about once in 256 times, only when what came out does not parse.
[Experimental("DRREMOTE001")]
internal static class PemCipher
{
    public const int BlockSize = 16;

    // Asked before a passphrase is, so that nobody types one for a file that cannot be opened.
    public static void CheckLength(ReadOnlySpan<byte> ciphertext)
    {
        if (ciphertext.IsEmpty || ciphertext.Length % BlockSize != 0)
        {
            throw KeyFileErrors.Malformed("The key file's encrypted data is not a whole number of AES blocks.");
        }
    }

    public static SecretBuffer Decrypt(ReadOnlySpan<byte> key, ReadOnlySpan<byte> iv, ReadOnlySpan<byte> ciphertext)
    {
        var plaintext = new SecretBuffer(ciphertext.Length);
        bool opened = false;
        try
        {
            using Aes aes = Aes.Create();
            aes.SetKey(key);
            plaintext.Shorten(aes.DecryptCbc(ciphertext, iv, plaintext.Span));
            opened = true;
            return plaintext;
        }
        catch (CryptographicException e)
        {
            throw KeyFileErrors.WrongPassphrase(e);
        }
        finally
        {
            if (!opened)
            {
                plaintext.Dispose();
            }
        }
    }
}
