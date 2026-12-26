// Origin: https://github.com/mysql-net/MySqlConnector/blob/3.0.0/src/MySqlConnector/Core/ServerSession.cs
// Version: MySqlConnector 3.0.0, adapted for Darkraise.Data.
// Licence: MIT (THIRD-PARTY-NOTICES.md).

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Darkraise.Data.Drivers.MySql.Authentication;

// The RSA exchange of caching_sha2_password's full authentication without TLS: the NUL-terminated UTF-8 password,
// XORed with the repeated nonce, encrypted with the server's public key under OAEP with SHA-1. The key is an SPKI PEM
// ("-----BEGIN PUBLIC KEY-----"), from the server or a file; its size is bounded before it is parsed and its modulus
// before it is used. A refusal never names the password.
[Experimental("DRDATA001")]
internal static class RsaPublicKey
{
    internal const int MaxModulusBits = 16_384;

    // The whole PEM text, explanatory lines included; a 16,384-bit key's PEM is under 3 KiB.
    internal const int MaxPemBytes = 64 * 1024;

    // An SPKI holding a 16,384-bit modulus and a public exponent of any sensible size.
    private const int MaxKeyInfoBytes = MaxModulusBits / 8 + 64;

    public static byte[] EncryptPassword(ReadOnlySpan<byte> pem, string? password, ReadOnlySpan<byte> nonce)
    {
        AuthenticationFlow.CheckNonce(nonce);
        using RSA key = Load(pem);
        byte[] plain = AuthenticationFlow.PasswordBytes(password ?? "", nulTerminated: true);
        try
        {
            for (int i = 0; i < plain.Length; i++)
            {
                plain[i] ^= nonce[i % nonce.Length];
            }

            return key.Encrypt(plain, RSAEncryptionPadding.OaepSHA1);
        }
        catch (CryptographicException)
        {
            throw new DatabaseConnectionException(
                "The password could not be encrypted with the server's RSA public key; it may be too long for the key.",
                isTransient: false,
                outcomeUnknown: false
            );
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    // The key file of Server RSA Public Key File, read only up to MaxPemBytes.
    public static byte[] ReadFile(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (file.Length > MaxPemBytes)
            {
                throw Refused(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"The Server RSA Public Key File '{path}' is larger than {MaxPemBytes} bytes."
                    )
                );
            }

            byte[] bytes = new byte[(int)file.Length];
            file.ReadExactly(bytes);
            return bytes.AsSpan().StartsWith("\uFEFF"u8) ? bytes[3..] : bytes;
        }
        // FileStream throws the last two for a path the system cannot name and for a file without a length (a pipe).
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new DatabaseConnectionException(
                $"The Server RSA Public Key File '{path}' could not be read.",
                isTransient: false,
                outcomeUnknown: false,
                e
            );
        }
    }

    private static RSA Load(ReadOnlySpan<byte> pem)
    {
        if (pem.Length > MaxPemBytes)
        {
            throw Refused(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The server's RSA public key PEM is {pem.Length} bytes; at most {MaxPemBytes} are read."
                )
            );
        }

        char[] text = new char[pem.Length];
        if (Ascii.ToUtf16(pem, text, out int written) != System.Buffers.OperationStatus.Done)
        {
            throw Refused("The server's RSA public key is not ASCII PEM text.");
        }

        ReadOnlySpan<char> chars = text.AsSpan(0, written);
        if (!PemEncoding.TryFind(chars, out PemFields fields) || !chars[fields.Label].SequenceEqual("PUBLIC KEY"))
        {
            throw Refused("The server's RSA public key is not a PEM \"PUBLIC KEY\" (SubjectPublicKeyInfo).");
        }

        if (fields.DecodedDataLength > MaxKeyInfoBytes)
        {
            throw Refused(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The server's RSA public key holds {fields.DecodedDataLength} bytes, more than a {MaxModulusBits}-bit key needs."
                )
            );
        }

        byte[] keyInfo = new byte[fields.DecodedDataLength];
        if (!Convert.TryFromBase64Chars(chars[fields.Base64Data], keyInfo, out int decoded) || decoded != keyInfo.Length)
        {
            throw Refused("The server's RSA public key is not valid base64.");
        }

        RSA key = RSA.Create();
        try
        {
            key.ImportSubjectPublicKeyInfo(keyInfo, out int read);
            if (read != keyInfo.Length)
            {
                throw Refused("Bytes follow the server's RSA public key.");
            }

            if (key.KeySize > MaxModulusBits)
            {
                throw Refused(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"The server's RSA public key has a {key.KeySize}-bit modulus; at most {MaxModulusBits} bits are accepted."
                    )
                );
            }

            return key;
        }
        catch (CryptographicException e)
        {
            key.Dispose();
            throw new DatabaseConnectionException(
                "The server's RSA public key is not a valid RSA SubjectPublicKeyInfo.",
                isTransient: false,
                outcomeUnknown: false,
                e
            );
        }
        catch
        {
            key.Dispose();
            throw;
        }
    }

    private static DatabaseConnectionException Refused(string message) => new(message, isTransient: false, outcomeUnknown: false);
}
