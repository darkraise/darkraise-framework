#pragma warning disable CA5350, CA5351

using System.Security.Cryptography;

namespace Darkraise.Tests.Remote.Acceptance.Framework;

internal static class ListedForMd5
{
    internal static object? Run() => typeof(MD5);

    internal static object? Other() => typeof(DES);
}

internal static class ListedForMd5Only
{
    internal static object? Run() => typeof(MD5);
}
