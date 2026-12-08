using System.Security.Cryptography;

namespace Darkraise.Tests.Remote.Acceptance.Framework;

internal static class UsesSha256AesHmacSha1
{
    internal static object? Run() => new object[] { typeof(SHA256), typeof(Aes), typeof(HMACSHA1) };
}

internal static class UsesOtherAllowedAlgorithms
{
    internal static object? Run() =>
        new object[] { typeof(HMACSHA256), typeof(SHA512), typeof(RSA), typeof(ECDsa), typeof(CryptographicOperations) };
}
