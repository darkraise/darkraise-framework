using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Sftp;

namespace Darkraise.Remote.Testing;

// One name of a NAME message. The bytes may be any, those that no file system has included.
[Experimental("DRREMOTE001")]
internal readonly record struct SftpPeerName(ReadOnlyMemory<byte> Name, SftpAttributes? Attributes = null, string LongName = "")
{
    // The name as UTF-8, its lone surrogates U+DC80 to U+DCFF as the bytes they stand for.
    public SftpPeerName(string name, SftpAttributes? attributes = null, string longName = "")
        : this(SftpPeerText.Encode(name), attributes, longName) { }
}
