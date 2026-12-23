using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Sftp.Protocol;

// The pflags of an OPEN (draft-ietf-secsh-filexfer-02 section 6.3). Truncate and Exclusive mean something beside Create alone.
[Experimental("DRREMOTE001")]
[Flags]
internal enum SftpOpenFlags : uint
{
    Read = 0x01,
    Write = 0x02,
    Append = 0x04,
    Create = 0x08,
    Truncate = 0x10,
    Exclusive = 0x20,
}
