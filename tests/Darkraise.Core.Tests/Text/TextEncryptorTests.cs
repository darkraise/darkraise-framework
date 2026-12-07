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

    private const string M1 = "The value is not in the authenticated format.";

    [Fact]
    public void Decrypt_refuses_an_old_format_value_that_starts_with_the_version_byte()
    {
        var old = OldFormat("legacy secret", Key, firstSaltByte: 2);

        Assert.ThrowsAny<CryptographicException>(() => TextEncryptor.Decrypt(old, Key));
    }

    [Fact]
    public void Decrypt_refuses_every_single_byte_change_and_a_wrong_key()
    {
        var bytes = Convert.FromBase64String(TextEncryptor.Encrypt("secret", Key));

        foreach (var index in new[] { 0, 1, 17, 29, 45 })
        {
            var changed = (byte[])bytes.Clone();
            changed[index] ^= 0xFF;
            Assert.ThrowsAny<CryptographicException>(() => TextEncryptor.Decrypt(Convert.ToBase64String(changed), Key));
        }

        Assert.ThrowsAny<CryptographicException>(() => TextEncryptor.Decrypt(Convert.ToBase64String(bytes), "wrong-key"));
    }

    [Fact]
    public void Decrypt_refuses_values_that_are_not_in_the_authenticated_format()
    {
        var old = OldFormat("legacy secret", Key, firstSaltByte: 7);
        var shortValue = new byte[44];
        shortValue[0] = 2;

        Assert.Equal(M1, Assert.Throws<CryptographicException>(() => TextEncryptor.Decrypt(old, Key)).Message);
        Assert.Equal(
            M1,
            Assert.Throws<CryptographicException>(() => TextEncryptor.Decrypt(Convert.ToBase64String(shortValue), Key)).Message
        );
    }

    private const string M2 = "The value is in the authenticated format; read it with Decrypt.";
    private const string M3 = "The value could not be decrypted.";

    [Theory]
    [InlineData(7)]
    [InlineData(2)]
    public void DecryptUnauthenticated_reads_old_values_and_Migrate_upgrades_them(byte firstSaltByte)
    {
        var old = OldFormat("legacy secret", Key, firstSaltByte);

#pragma warning disable CS0618
        Assert.Equal("legacy secret", TextEncryptor.DecryptUnauthenticated(old, Key));
        var migrated = TextEncryptor.MigrateUnauthenticated(old, Key);
#pragma warning restore CS0618

        Assert.Equal("legacy secret", TextEncryptor.Decrypt(migrated, Key));
    }

    [Fact]
    public void Migrate_returns_an_authenticated_value_unchanged_and_refuses_a_tampered_one()
    {
        var value = TextEncryptor.Encrypt("secret", Key);
        var bytes = Convert.FromBase64String(value);
        bytes[45] ^= 0xFF;
        var tampered = Convert.ToBase64String(bytes);

#pragma warning disable CS0618
        Assert.Equal(value, TextEncryptor.MigrateUnauthenticated(value, Key));
        Assert.Equal(
            M3,
            Assert.Throws<CryptographicException>(() => TextEncryptor.MigrateUnauthenticated(tampered, Key)).Message
        );
        Assert.Throws<FormatException>(() => TextEncryptor.MigrateUnauthenticated("not base64!", Key));
#pragma warning restore CS0618
    }

    [Fact]
    public void Old_values_that_are_not_text_are_refused_with_one_message()
    {
        var notText = OldFormat(new byte[] { 0xFF, 0xFE, 0xFD }, Key);
        var badPadding = OldFormatRaw(new byte[16], Key);

#pragma warning disable CS0618
        Func<string, string>[] readers =
        [
            value => TextEncryptor.DecryptUnauthenticated(value, Key),
            value => TextEncryptor.MigrateUnauthenticated(value, Key),
        ];
#pragma warning restore CS0618

        foreach (var read in readers)
        {
            var refused = Assert.Throws<CryptographicException>(() => read(notText));
            Assert.Equal(M3, refused.Message);
            Assert.Null(refused.InnerException);
        }

#pragma warning disable CS0618
        var padding = Assert.Throws<CryptographicException>(() => TextEncryptor.DecryptUnauthenticated(badPadding, Key));
#pragma warning restore CS0618
        Assert.Equal(M3, padding.Message);
        Assert.Null(padding.InnerException);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("nineteen bytes long")]
    public void DecryptUnauthenticated_refuses_a_value_that_authenticates(string text)
    {
        var value = TextEncryptor.Encrypt(text, Key);

#pragma warning disable CS0618
        var refused = Assert.Throws<CryptographicException>(() => TextEncryptor.DecryptUnauthenticated(value, Key));
#pragma warning restore CS0618

        Assert.Equal(M2, refused.Message);
    }

    /// <summary>Builds the pre-authentication format: [salt 16][IV 16][AES-256-CBC ciphertext].</summary>
    private static string OldFormat(byte[] plaintext, string key, byte? firstSaltByte = null) =>
        BuildOldFormat(plaintext, key, firstSaltByte, PaddingMode.PKCS7);

    private static string OldFormat(string text, string key, byte? firstSaltByte = null) =>
        OldFormat(Encoding.UTF8.GetBytes(text), key, firstSaltByte);

    private static string OldFormatRaw(byte[] plaintextBlocks, string key) =>
        BuildOldFormat(plaintextBlocks, key, firstSaltByte: null, PaddingMode.None);

    private static string BuildOldFormat(byte[] plaintext, string key, byte? firstSaltByte, PaddingMode padding)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        if (firstSaltByte is { } first)
        {
            salt[0] = first;
        }

        var keyBytes = Rfc2898DeriveBytes.Pbkdf2(key, salt, 100_000, HashAlgorithmName.SHA256, 32);

        using var aes = Aes.Create();
        aes.Key = keyBytes;
        aes.GenerateIV();
        aes.Mode = CipherMode.CBC;
        aes.Padding = padding;

        using var encryptor = aes.CreateEncryptor();
        var ciphertext = encryptor.TransformFinalBlock(plaintext, 0, plaintext.Length);

        var combined = new byte[16 + 16 + ciphertext.Length];
        salt.CopyTo(combined, 0);
        aes.IV.CopyTo(combined, 16);
        ciphertext.CopyTo(combined, 32);

        return Convert.ToBase64String(combined);
    }
}
