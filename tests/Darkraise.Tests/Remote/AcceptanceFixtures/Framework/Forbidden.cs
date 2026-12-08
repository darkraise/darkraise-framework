#pragma warning disable CA5350, CA5351, SYSLIB0021, SYSLIB0022

using System.IO.Compression;
using System.Security.Cryptography;

namespace Darkraise.Tests.Remote.Acceptance.Framework;

internal static class UsesDsa
{
    internal static object? Run() => typeof(DSA);
}

internal static class UsesMd5
{
    internal static object? Run() => typeof(MD5);
}

internal static class UsesHmacMd5
{
    internal static object? Run() => typeof(HMACMD5);
}

internal static class UsesTripleDes
{
    internal static object? Run() => typeof(TripleDES);
}

internal static class UsesDes
{
    internal static object? Run() => typeof(DES);
}

internal static class UsesRc2
{
    internal static object? Run() => typeof(RC2);
}

internal static class UsesDsaSubclass
{
    internal static object? Run() => typeof(global::Darkraise.Tests.Remote.Acceptance.FrameworkSupport.FixtureDsa);
}

internal static class UsesZLibStream
{
    internal static object? Run() => typeof(ZLibStream);
}

internal static class UsesGZipStream
{
    internal static object? Run() => typeof(GZipStream);
}

internal static class UsesCompressionLevel
{
    internal static object? Run() => CompressionLevel.Optimal;
}
