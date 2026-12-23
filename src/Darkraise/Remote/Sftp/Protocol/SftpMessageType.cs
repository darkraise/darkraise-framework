using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Sftp.Protocol;

// The type byte of a message in version 3 of SFTP (draft-ietf-secsh-filexfer-02 section 3). Version and the types from Status
// on, Extended aside, come from the server; the others are requests.
[Experimental("DRREMOTE001")]
internal enum SftpMessageType : byte
{
    Init = 1,
    Version = 2,
    Open = 3,
    Close = 4,
    Read = 5,
    Write = 6,
    LStat = 7,
    FStat = 8,
    SetStat = 9,
    FSetStat = 10,
    OpenDir = 11,
    ReadDir = 12,
    Remove = 13,
    MkDir = 14,
    RmDir = 15,
    RealPath = 16,
    Stat = 17,
    Rename = 18,
    ReadLink = 19,
    SymLink = 20,
    Status = 101,
    Handle = 102,
    Data = 103,
    Name = 104,
    Attributes = 105,
    Extended = 200,
    ExtendedReply = 201,
}
