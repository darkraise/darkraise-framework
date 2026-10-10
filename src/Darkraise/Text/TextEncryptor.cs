using System;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;

namespace Darkraise.Text;

/// <summary>
/// Provides authenticated AES-256-GCM encryption and decryption for text.
/// The key is derived using PBKDF2 (SHA-256, 100,000 iterations) with a random per-encryption salt.
/// Output format: [version (1 byte)][salt (16 bytes)][nonce (12 bytes)][tag (16 bytes)][ciphertext].
/// <para>
/// Authentication matters: the previous AES-CBC format was unauthenticated, so modified ciphertext
/// either decrypted to attacker-influenced garbage or surfaced padding errors that leak plaintext
/// information (a padding oracle). Data written in that format still decrypts, so existing values
/// keep working; re-encrypting them upgrades them.
/// </para>
/// </summary>
public static class TextEncryptor
{
    private const int KeySizeBytes = 32; // AES-256
    private const int IvSizeBytes = 16; // AES block size (legacy CBC format)
    private const int SaltSizeBytes = 16;
    private const int Pbkdf2Iterations = 100_000;
    private const int NonceSizeBytes = 12; // AES-GCM standard nonce
    private const int TagSizeBytes = 16; // AES-GCM full-strength tag
    private const byte AuthenticatedVersion = 2;

    public static string Encrypt(string toEncrypt, string key)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(SaltSizeBytes);
        byte[] nonce = RandomNumberGenerator.GetBytes(NonceSizeBytes);
        byte[] keyBytes = DeriveKey(key, salt);
        try
        {
            byte[] plaintext = Encoding.UTF8.GetBytes(toEncrypt);
            byte[] ciphertext = new byte[plaintext.Length];
            byte[] tag = new byte[TagSizeBytes];

            using (var aes = new AesGcm(keyBytes, TagSizeBytes))
            {
                aes.Encrypt(nonce, plaintext, ciphertext, tag);
            }

            byte[] result = new byte[1 + SaltSizeBytes + NonceSizeBytes + TagSizeBytes + ciphertext.Length];
            result[0] = AuthenticatedVersion;
            salt.CopyTo(result, 1);
            nonce.CopyTo(result, 1 + SaltSizeBytes);
            tag.CopyTo(result, 1 + SaltSizeBytes + NonceSizeBytes);
            ciphertext.CopyTo(result, 1 + SaltSizeBytes + NonceSizeBytes + TagSizeBytes);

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

        // The authenticated format is tried first. A value written in the older unauthenticated
        // format cannot forge a valid tag, so falling through on failure is safe.
        if (combined.Length >= 1 + SaltSizeBytes + NonceSizeBytes + TagSizeBytes && combined[0] == AuthenticatedVersion)
        {
            if (TryDecryptAuthenticated(combined, key, out var authenticated))
                return authenticated;
        }

        if (combined.Length < SaltSizeBytes + IvSizeBytes)
            throw new CryptographicException("Invalid ciphertext: too short.");

        return DecryptUnauthenticated(combined, key);
    }

    private static bool TryDecryptAuthenticated(byte[] combined, string key, out string plaintext)
    {
        plaintext = string.Empty;

        byte[] salt = combined[1..(1 + SaltSizeBytes)];
        byte[] nonce = combined[(1 + SaltSizeBytes)..(1 + SaltSizeBytes + NonceSizeBytes)];
        byte[] tag = combined[(1 + SaltSizeBytes + NonceSizeBytes)..(1 + SaltSizeBytes + NonceSizeBytes + TagSizeBytes)];
        byte[] ciphertext = combined[(1 + SaltSizeBytes + NonceSizeBytes + TagSizeBytes)..];

        byte[] keyBytes = DeriveKey(key, salt);
        try
        {
            byte[] buffer = new byte[ciphertext.Length];

            using (var aes = new AesGcm(keyBytes, TagSizeBytes))
            {
                aes.Decrypt(nonce, ciphertext, tag, buffer);
            }

            plaintext = Encoding.UTF8.GetString(buffer);
            return true;
        }
        catch (CryptographicException)
        {
            // Wrong key, tampered data, or a legacy blob that merely starts with the version byte.
            return false;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(keyBytes);
        }
    }

    private static string DecryptUnauthenticated(byte[] combined, string key)
    {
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
    [SuppressMessage(
        "Security",
        "CA5350:Do Not Use Weak Cryptographic Algorithms",
        Justification = "Reads data already written with TripleDES; new data uses AES-GCM."
    )]
    [SuppressMessage(
        "Security",
        "CA5351:Do Not Use Broken Cryptographic Algorithms",
        Justification = "Reads data already written with an MD5 key hash; new data uses PBKDF2."
    )]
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
    /// Decrypts legacy data and re-encrypts it with the current authenticated implementation.
    /// </summary>
    [Obsolete("Use this once to migrate legacy encrypted data, then remove the call.")]
    public static string MigrateLegacy(string legacyEncrypted, string key, bool legacyHashKey = true)
    {
        string plaintext = DecryptLegacy(legacyEncrypted, key, legacyHashKey);
        return Encrypt(plaintext, key);
    }

    private static byte[] DeriveKey(string password, byte[] salt)
    {
        return Rfc2898DeriveBytes.Pbkdf2(password, salt, Pbkdf2Iterations, HashAlgorithmName.SHA256, KeySizeBytes);
    }
}
