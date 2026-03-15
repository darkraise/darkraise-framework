using System;
using System.Security.Cryptography;
using System.Text;

namespace Darkraise.Text;

/// <summary>
/// Provides AES-256-CBC encryption and decryption for text.
/// The key is derived using PBKDF2 (SHA-256, 100,000 iterations) with a random per-encryption salt.
/// Output format: [salt (16 bytes)][IV (16 bytes)][ciphertext]
/// </summary>
public static class TextEncryptor
{
    private const int KeySizeBytes = 32; // AES-256
    private const int IvSizeBytes = 16;  // AES block size
    private const int SaltSizeBytes = 16;
    private const int Pbkdf2Iterations = 100_000;

    public static string Encrypt(string toEncrypt, string key)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(SaltSizeBytes);
        byte[] keyBytes = DeriveKey(key, salt);
        try
        {
            byte[] plaintext = Encoding.UTF8.GetBytes(toEncrypt);

            using var aes = Aes.Create();
            aes.Key = keyBytes;
            aes.GenerateIV();
            aes.Mode = CipherMode.CBC;
            aes.Padding = PaddingMode.PKCS7;

            using var encryptor = aes.CreateEncryptor();
            byte[] ciphertext = encryptor.TransformFinalBlock(plaintext, 0, plaintext.Length);

            // Output: [salt (16 bytes)][IV (16 bytes)][ciphertext]
            byte[] result = new byte[SaltSizeBytes + IvSizeBytes + ciphertext.Length];
            salt.CopyTo(result, 0);
            aes.IV.CopyTo(result, SaltSizeBytes);
            ciphertext.CopyTo(result, SaltSizeBytes + IvSizeBytes);

            return Convert.ToBase64String(result);
        }
        finally
        {
            // Zero the derived key material so it does not linger in managed memory.
            CryptographicOperations.ZeroMemory(keyBytes);
        }
    }

    public static string Decrypt(string toDecrypt, string key)
    {
        byte[] combined = Convert.FromBase64String(toDecrypt);

        if (combined.Length < SaltSizeBytes + IvSizeBytes)
            throw new CryptographicException("Invalid ciphertext: too short.");

        byte[] salt = combined[..SaltSizeBytes];
        byte[] iv = combined[SaltSizeBytes..(SaltSizeBytes + IvSizeBytes)];
        byte[] ciphertext = combined[(SaltSizeBytes + IvSizeBytes)..];

        byte[] keyBytes = DeriveKey(key, salt);
        try
        {
            using var aes = Aes.Create();
            aes.Key = keyBytes;
            aes.IV = iv;
            aes.Mode = CipherMode.CBC;
            aes.Padding = PaddingMode.PKCS7;

            using var decryptor = aes.CreateDecryptor();
            byte[] plaintext = decryptor.TransformFinalBlock(ciphertext, 0, ciphertext.Length);

            return Encoding.UTF8.GetString(plaintext);
        }
        finally
        {
            // Zero the derived key material so it does not linger in managed memory.
            CryptographicOperations.ZeroMemory(keyBytes);
        }
    }

    /// <summary>
    /// Decrypts text that was encrypted with the legacy TripleDES/MD5 implementation.
    /// Use this to migrate data encrypted with the old TextEncryptor.Encrypt method.
    /// </summary>
    [Obsolete("Use Decrypt() for new data. This method is for migrating legacy TripleDES-encrypted data only.")]
    public static string DecryptLegacy(string toDecrypt, string key, bool hashKey = true)
    {
        byte[] keyArray = hashKey ? MD5.HashData(Encoding.UTF8.GetBytes(key)) : Encoding.UTF8.GetBytes(key);
        byte[] toDecryptArray = Convert.FromBase64String(toDecrypt);

        using var tdes = TripleDES.Create();
        tdes.Key = keyArray;
        using var cTransform = tdes.CreateDecryptor();
        byte[] resultArray = cTransform.TransformFinalBlock(toDecryptArray, 0, toDecryptArray.Length);

        return Encoding.UTF8.GetString(resultArray);
    }

    /// <summary>
    /// Decrypts legacy data and re-encrypts it with the current AES-256-CBC implementation.
    /// </summary>
    [Obsolete("Use this once to migrate legacy encrypted data, then remove the call.")]
    public static string MigrateLegacy(string legacyEncrypted, string key, bool legacyHashKey = true)
    {
        string plaintext = DecryptLegacy(legacyEncrypted, key, legacyHashKey);
        return Encrypt(plaintext, key);
    }

    private static byte[] DeriveKey(string password, byte[] salt)
    {
        using var pbkdf2 = new Rfc2898DeriveBytes(
            password,
            salt,
            Pbkdf2Iterations,
            HashAlgorithmName.SHA256);

        return pbkdf2.GetBytes(KeySizeBytes);
    }
}
