// CS0649: the fields exist for their declared types and nothing assigns them.
#pragma warning disable CS0649

using System.IO.Compression;
using System.Security.Cryptography;

namespace Darkraise.Tests.Remote.Guards.Fixtures.Framework;

// One type per framework type or namespace the module may not reference, each naming it as a field's type.
internal sealed class UsesDsa
{
    internal DSA? Value;
}

internal sealed class UsesMd5
{
    internal MD5? Value;
}

internal sealed class UsesHmacMd5
{
    internal HMACMD5? Value;
}

internal sealed class UsesTripleDes
{
    internal TripleDES? Value;
}

internal sealed class UsesDes
{
    internal DES? Value;
}

internal sealed class UsesRc2
{
    internal RC2? Value;
}

internal sealed class UsesDsaSubclass
{
    internal DSAOpenSsl? Value;
}

internal sealed class UsesCompression
{
    internal ZLibStream? Value;
}
