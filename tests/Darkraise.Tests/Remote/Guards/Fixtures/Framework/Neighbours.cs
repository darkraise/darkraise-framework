// CS0649: the fields exist for their declared types and nothing assigns them.
#pragma warning disable CS0649

using System.Security.Cryptography;

namespace Darkraise.Tests.Remote.Guards.Fixtures.Framework;

// Framework types that sit next to a forbidden one and are allowed: none of these may be reported.
internal sealed class Neighbours
{
    internal SHA256? Hash;

    internal Aes? Cipher;

    internal HMACSHA1? Mac;
}
