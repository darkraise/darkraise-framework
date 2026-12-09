// Origin: https://github.com/mysql-net/MySqlConnector/blob/3.0.0/src/MySqlConnector/Protocol/Serialization/AuthenticationUtility.cs
// Version: MySqlConnector 3.0.0, adapted for Darkraise.Data.
// Licence: MIT (THIRD-PARTY-NOTICES.md).

using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;

namespace Darkraise.Data.Drivers.MySql.Authentication;

// The caching_sha2_password scramble: SHA256(password) XOR SHA256(SHA256(SHA256(password)) ‖ nonce), the inner
// SHA256(SHA256(password)) being the double hash the server stores.
[Experimental("DRDATA001")]
internal static class CachingSha2
{
    public static byte[] Scramble(string? password, ReadOnlySpan<byte> nonce)
    {
        AuthenticationFlow.CheckNonce(nonce);
        if (string.IsNullOrEmpty(password))
        {
            return [];
        }

        byte[] passwordBytes = AuthenticationFlow.PasswordBytes(password, nulTerminated: false);
        Span<byte> hashed = stackalloc byte[SHA256.HashSizeInBytes];
        Span<byte> combined = stackalloc byte[SHA256.HashSizeInBytes + AuthenticationFlow.NonceLength];
        Span<byte> mix = stackalloc byte[SHA256.HashSizeInBytes];
        try
        {
            SHA256.HashData(passwordBytes, hashed);
            SHA256.HashData(hashed, combined);
            nonce.CopyTo(combined[SHA256.HashSizeInBytes..]);
            SHA256.HashData(combined, mix);
            for (int i = 0; i < hashed.Length; i++)
            {
                hashed[i] ^= mix[i];
            }

            return hashed.ToArray();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passwordBytes);
            CryptographicOperations.ZeroMemory(hashed);
            CryptographicOperations.ZeroMemory(combined);
        }
    }
}
