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
/// <see cref="Decrypt"/> reads only that authenticated format. Values written in the older unauthenticated
/// AES-CBC format ([salt (16 bytes)][IV (16 bytes)][ciphertext]) are read with the obsolete
/// <see cref="DecryptUnauthenticated"/> and upgraded with the obsolete <see cref="MigrateUnauthenticated"/>.
/// Modified CBC ciphertext either decrypts to attacker-influenced garbage or surfaces padding errors that leak
/// plaintext (a padding oracle), so the values to read or migrate that way are chosen by where they came from,
/// never by a failure of <see cref="Decrypt"/>.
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
    private const int AuthenticatedHeaderBytes = 1 + SaltSizeBytes + NonceSizeBytes + TagSizeBytes;

    private const string NotAuthenticatedMessage = "The value is not in the authenticated format.";
    private const string AuthenticatedMessage = "The value is in the authenticated format; read it with Decrypt.";
    private const string CouldNotDecryptMessage = "The value could not be decrypted.";

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>
    /// Encrypts <paramref name="toEncrypt"/> with AES-256-GCM under a key derived from <paramref name="key"/>, and
    /// returns the authenticated format as Base64.
    /// </summary>
    /// <param name="toEncrypt">The text to encrypt; it is encoded as UTF-8.</param>
    /// <param name="key">The password the key is derived from.</param>
    /// <returns>The Base64 of [version 2][salt][nonce][tag][ciphertext].</returns>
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

            byte[] result = new byte[AuthenticatedHeaderBytes + ciphertext.Length];
            result[0] = AuthenticatedVersion;
            salt.CopyTo(result, 1);
            nonce.CopyTo(result, 1 + SaltSizeBytes);
            tag.CopyTo(result, 1 + SaltSizeBytes + NonceSizeBytes);
            ciphertext.CopyTo(result, AuthenticatedHeaderBytes);

            return Convert.ToBase64String(result);
        }
        finally
        {
            // Zero the derived key material so it does not linger in managed memory.
            CryptographicOperations.ZeroMemory(keyBytes);
        }
    }

    /// <summary>
    /// Decrypts a value written by <see cref="Encrypt"/>. Only the authenticated format is read; a value in the old
    /// unauthenticated format is refused, never decrypted.
    /// </summary>
    /// <param name="toDecrypt">The Base64 value.</param>
    /// <param name="key">The password the key is derived from.</param>
    /// <returns>The decrypted text.</returns>
    /// <exception cref="FormatException"><paramref name="toDecrypt"/> is not Base64.</exception>
    /// <exception cref="CryptographicException">
    /// The value is shorter than the authenticated format or does not start with its version byte (message
    /// <c>The value is not in the authenticated format.</c>), or it does not authenticate under
    /// <paramref name="key"/>: a wrong key or modified data (the platform's exception, which can be a subclass).
    /// </exception>
    public static string Decrypt(string toDecrypt, string key)
    {
        byte[] combined = Convert.FromBase64String(toDecrypt);

        if (!IsAuthenticatedFormat(combined))
            throw new CryptographicException(NotAuthenticatedMessage);

        return DecryptAuthenticated(combined, key);
    }

    /// <summary>
    /// Decrypts a value written in the old unauthenticated AES-256-CBC format. A value that authenticates in the
    /// current format is refused: read it with <see cref="Decrypt"/>.
    /// </summary>
    /// <param name="toDecrypt">The Base64 value, [salt (16 bytes)][IV (16 bytes)][ciphertext].</param>
    /// <param name="key">The password the key is derived from.</param>
    /// <returns>The decrypted text.</returns>
    /// <exception cref="FormatException"><paramref name="toDecrypt"/> is not Base64.</exception>
    /// <exception cref="CryptographicException">
    /// The value authenticates in the current format (message
    /// <c>The value is in the authenticated format; read it with Decrypt.</c>); it is shorter than 32 bytes
    /// (message <c>Invalid ciphertext: too short.</c>); or it cannot be decrypted: a ciphertext that is not a whole
    /// number of blocks, invalid padding, or bytes that are not UTF-8 (message
    /// <c>The value could not be decrypted.</c>, with no inner exception).
    /// </exception>
    /// <remarks>
    /// A value that starts with the authenticated format's version byte but does not authenticate under
    /// <paramref name="key"/> (a value written under another key included) is read as AES-CBC. That usually fails,
    /// but rarely the padding and UTF-8 checks pass and the method returns meaningless text. The fallback stays
    /// because one legacy value in 256 starts with that byte and must remain readable.
    /// </remarks>
    [Obsolete(
        "Reads the old unauthenticated AES-CBC format. Call it only on values from a store the application controls, never on input an outside party can submit: its failures can reveal plaintext. Choose the values to read this way by where they came from, never by a failure of Decrypt."
    )]
    public static string DecryptUnauthenticated(string toDecrypt, string key)
    {
        byte[] combined = Convert.FromBase64String(toDecrypt);

        if (IsAuthenticatedFormat(combined) && TryDecryptAuthenticated(combined, key, out _))
            throw new CryptographicException(AuthenticatedMessage);

        return DecryptCbc(combined, key);
    }

    /// <summary>
    /// Returns <paramref name="value"/> unchanged when <see cref="Decrypt"/> reads it, and otherwise reads it with
    /// <see cref="DecryptUnauthenticated"/> and returns it re-encrypted with <see cref="Encrypt"/>.
    /// </summary>
    /// <param name="value">The Base64 value, in either format.</param>
    /// <param name="key">The password the key is derived from.</param>
    /// <returns>A value in the authenticated format.</returns>
    /// <exception cref="FormatException"><paramref name="value"/> is not Base64.</exception>
    /// <exception cref="CryptographicException">
    /// The value is in neither format under <paramref name="key"/>: the exceptions of
    /// <see cref="DecryptUnauthenticated"/>.
    /// </exception>
    /// <remarks>
    /// A value that starts with the authenticated format's version byte but does not authenticate under
    /// <paramref name="key"/> is read as AES-CBC, as <see cref="DecryptUnauthenticated"/> reads it, so a value written
    /// under another key can rarely decode to meaningless text, which is then returned re-encrypted.
    /// </remarks>
    [Obsolete(
        "Use this once to re-encrypt values written in the old unauthenticated AES-CBC format, chosen by where they came from and never by a failure of Decrypt, then remove the call."
    )]
    public static string MigrateUnauthenticated(string value, string key)
    {
        byte[] combined = Convert.FromBase64String(value);

        if (IsAuthenticatedFormat(combined) && TryDecryptAuthenticated(combined, key, out _))
            return value;

        return Encrypt(DecryptCbc(combined, key), key);
    }

    private static bool IsAuthenticatedFormat(byte[] combined) =>
        combined.Length >= AuthenticatedHeaderBytes && combined[0] == AuthenticatedVersion;

    private static string DecryptAuthenticated(byte[] combined, string key)
    {
        byte[] salt = combined[1..(1 + SaltSizeBytes)];
        byte[] nonce = combined[(1 + SaltSizeBytes)..(1 + SaltSizeBytes + NonceSizeBytes)];
        byte[] tag = combined[(1 + SaltSizeBytes + NonceSizeBytes)..AuthenticatedHeaderBytes];
        byte[] ciphertext = combined[AuthenticatedHeaderBytes..];

        byte[] keyBytes = DeriveKey(key, salt);
        try
        {
            byte[] buffer = new byte[ciphertext.Length];

            using (var aes = new AesGcm(keyBytes, TagSizeBytes))
            {
                aes.Decrypt(nonce, ciphertext, tag, buffer);
            }

            return Encoding.UTF8.GetString(buffer);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(keyBytes);
        }
    }

    private static bool TryDecryptAuthenticated(byte[] combined, string key, out string plaintext)
    {
        try
        {
            plaintext = DecryptAuthenticated(combined, key);
            return true;
        }
        catch (CryptographicException)
        {
            plaintext = string.Empty;
            return false;
        }
    }

    private static string DecryptCbc(byte[] combined, string key)
    {
        if (combined.Length < SaltSizeBytes + IvSizeBytes)
            throw new CryptographicException("Invalid ciphertext: too short.");

        byte[] salt = combined[..SaltSizeBytes];
        byte[] iv = combined[SaltSizeBytes..(SaltSizeBytes + IvSizeBytes)];
        byte[] ciphertext = combined[(SaltSizeBytes + IvSizeBytes)..];

        // PKCS7 padding is at least one byte, so an empty ciphertext is never a valid value.
        if (ciphertext.Length == 0 || ciphertext.Length % IvSizeBytes != 0)
            throw new CryptographicException(CouldNotDecryptMessage);

        byte[] keyBytes = DeriveKey(key, salt);
        try
        {
            using var aes = Aes.Create();
            aes.Key = keyBytes;

            byte[] plaintext;
            try
            {
                plaintext = aes.DecryptCbc(ciphertext, iv, PaddingMode.PKCS7);
            }
            catch (CryptographicException)
            {
                // One message for every failure, with no inner exception: telling padding failures apart from
                // other failures is what a padding oracle needs.
                throw new CryptographicException(CouldNotDecryptMessage);
            }

            try
            {
                return StrictUtf8.GetString(plaintext);
            }
            catch (ArgumentException)
            {
                throw new CryptographicException(CouldNotDecryptMessage);
            }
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
