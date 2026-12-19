using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;

namespace Darkraise.Data.Drivers.Postgres.Authentication;

// PostgreSQL's MD5 password response: "md5" + hex(md5(hex(md5(password + user)) + salt)).
[Experimental("DRDATA001")]
internal static class Md5Password
{
    [SuppressMessage(
        "Security",
        "CA5351:Do Not Use Broken Cryptographic Algorithms",
        Justification = "PostgreSQL's md5 authentication method is defined over MD5; a server configured for it accepts nothing else."
    )]
    public static string Compute(string user, string password, ReadOnlySpan<byte> salt)
    {
        byte[] encoded = Authenticator.Encode(password, "Password");
        byte[] secret = [];
        Span<byte> hash = stackalloc byte[MD5.HashSizeInBytes];
        try
        {
            secret = [.. encoded, .. Authenticator.Encode(user, "Username")];
            MD5.HashData(secret, hash);
            byte[] inner = [.. Encoding.ASCII.GetBytes(Convert.ToHexStringLower(hash)), .. salt];
            MD5.HashData(inner, hash);
            CryptographicOperations.ZeroMemory(inner);
            return "md5" + Convert.ToHexStringLower(hash);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(encoded);
            CryptographicOperations.ZeroMemory(secret);
            CryptographicOperations.ZeroMemory(hash);
        }
    }
}
