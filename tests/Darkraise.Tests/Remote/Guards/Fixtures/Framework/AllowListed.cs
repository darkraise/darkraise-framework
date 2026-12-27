// CS0649: the fields exist for their declared types and nothing assigns them.
#pragma warning disable CS0649

using System.Security.Cryptography;

namespace Darkraise.Tests.Remote.Guards.Fixtures.Framework;

// Two forbidden references of one owner, so that an allow-list entry is seen to excuse one of them only.
internal sealed class AllowListed
{
    internal MD5? Hash;

    internal DES? Cipher;
}
