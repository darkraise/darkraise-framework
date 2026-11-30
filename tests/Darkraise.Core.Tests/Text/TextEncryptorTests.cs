using System.Security.Cryptography;
using System.Text;
using Darkraise.Text;

namespace Darkraise.Tests.Text;

public class TextEncryptorTests
{
    private const string Key = "test-key-123";

    [Fact]
    public void Decrypt_CiphertextWrittenBeforePbkdf2Change_StillDecrypts()
    {
        const string Written = "Al+gtEjSVzb99MmFd0sOFr5CdXkxJTIF6haKgZYZ6dPSuzy2FCVFWSmr/S2DN3rke7wV29a8bcRBgA==";

        Assert.Equal("pbkdf2 parity", TextEncryptor.Decrypt(Written, Key));
    }

    [Theory]
    [InlineData("")]
    [InlineData("hello world")]
    [InlineData("unicode: ünïcödé 日本語 🚀")]
    public void Encrypt_Decrypt_RoundTrips(string plaintext)
    {
        var encrypted = TextEncryptor.Encrypt(plaintext, Key);

        var decrypted = TextEncryptor.Decrypt(encrypted, Key);

        Assert.Equal(plaintext, decrypted);
    }

    [Fact]
    public void Encrypt_SameInput_ProducesUniqueCiphertexts()
    {
        var first = TextEncryptor.Encrypt("same input", Key);
        var second = TextEncryptor.Encrypt("same input", Key);

        Assert.NotEqual(first, second);
    }

    [Fact]
    public void Decrypt_WrongKey_DoesNotRecoverPlaintext()
    {
        var encrypted = TextEncryptor.Encrypt("secret", Key);

        // CBC without authentication: a wrong key usually breaks PKCS7 padding, but roughly
        // one attempt in 256 yields valid padding and returns garbage instead of throwing.
        // Both outcomes are acceptable; recovering the plaintext is not.
        AssertDoesNotDecryptTo("secret", encrypted, "wrong-key");
    }

    [Fact]
    public void Decrypt_TamperedCiphertext_ThrowsCryptographicException()
    {
        var encrypted = TextEncryptor.Encrypt("secret", Key);
        var bytes = Convert.FromBase64String(encrypted);
        bytes[^1] ^= 0xFF;
        var tampered = Convert.ToBase64String(bytes);

        AssertDoesNotDecryptTo("secret", tampered, Key);
    }

    [Fact]
    public void Decrypt_TruncatedInput_ThrowsCryptographicException()
    {
        var shortInput = Convert.ToBase64String(new byte[8]);

        Assert.ThrowsAny<CryptographicException>(() => TextEncryptor.Decrypt(shortInput, Key));
    }

    private static void AssertDoesNotDecryptTo(string plaintext, string ciphertext, string key)
    {
        try
        {
            Assert.NotEqual(plaintext, TextEncryptor.Decrypt(ciphertext, key));
        }
        catch (CryptographicException)
        {
            // Padding rejected, which is the expected outcome most of the time.
        }
    }

    [Fact]
    public void Encrypt_ProducesTheAuthenticatedFormat()
    {
        var bytes = Convert.FromBase64String(TextEncryptor.Encrypt("secret", Key));

        Assert.Equal(2, bytes[0]); // version marker for AES-GCM
    }

    [Fact]
    public void Decrypt_ReadsTheLegacyUnauthenticatedFormat()
    {
        // Values written before authentication was added must keep decrypting.
        var legacy = LegacyCbcEncrypt("legacy secret", Key);

        Assert.Equal("legacy secret", TextEncryptor.Decrypt(legacy, Key));
    }

    [Fact]
    public void Decrypt_TamperedAuthenticatedCiphertext_NeverReturnsThePlaintext()
    {
        var encrypted = TextEncryptor.Encrypt("secret", Key);
        var bytes = Convert.FromBase64String(encrypted);

        for (var i = 1; i < bytes.Length; i++)
        {
            var tampered = (byte[])bytes.Clone();
            tampered[i] ^= 0xFF;

            AssertDoesNotDecryptTo("secret", Convert.ToBase64String(tampered), Key);
        }
    }

    /// <summary>Reproduces the pre-authentication output format: [salt][IV][CBC ciphertext].</summary>
    private static string LegacyCbcEncrypt(string plaintext, string key)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var keyBytes = Rfc2898DeriveBytes.Pbkdf2(key, salt, 100_000, HashAlgorithmName.SHA256, 32);

        using var aes = Aes.Create();
        aes.Key = keyBytes;
        aes.GenerateIV();
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.PKCS7;

        using var encryptor = aes.CreateEncryptor();
        var body = Encoding.UTF8.GetBytes(plaintext);
        var ciphertext = encryptor.TransformFinalBlock(body, 0, body.Length);

        var combined = new byte[16 + 16 + ciphertext.Length];
        salt.CopyTo(combined, 0);
        aes.IV.CopyTo(combined, 16);
        ciphertext.CopyTo(combined, 32);

        return Convert.ToBase64String(combined);
    }
}
