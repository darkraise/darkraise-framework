// Origin: https://github.com/mysql-net/MySqlConnector/blob/3.0.0/src/MySqlConnector/Protocol/Serialization/AuthenticationUtility.cs
// Version: MySqlConnector 3.0.0, adapted for Darkraise.Data.
// Licence: MIT (THIRD-PARTY-NOTICES.md).

using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;

namespace Darkraise.Data.Drivers.MySql.Authentication;

// The mysql_native_password scramble: SHA1(password) XOR SHA1(nonce ‖ SHA1(SHA1(password))). SHA-1 is what the
// plugin defines.
[Experimental("DRDATA001")]
internal static class NativePassword
{
    public static byte[] Scramble(string? password, ReadOnlySpan<byte> nonce)
    {
        AuthenticationFlow.CheckNonce(nonce);
        if (string.IsNullOrEmpty(password))
        {
            return [];
        }

        byte[] passwordBytes = AuthenticationFlow.PasswordBytes(password, nulTerminated: false);
        Span<byte> hashed = stackalloc byte[SHA1.HashSizeInBytes];
        Span<byte> combined = stackalloc byte[AuthenticationFlow.NonceLength + SHA1.HashSizeInBytes];
        Span<byte> mix = stackalloc byte[SHA1.HashSizeInBytes];
        try
        {
#pragma warning disable CA5350 // the plugin's definition is SHA-1
            SHA1.HashData(passwordBytes, hashed);
            SHA1.HashData(hashed, combined[AuthenticationFlow.NonceLength..]);
            nonce.CopyTo(combined);
            SHA1.HashData(combined, mix);
#pragma warning restore CA5350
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
