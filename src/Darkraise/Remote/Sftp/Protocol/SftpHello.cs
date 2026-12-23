using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Sftp.Protocol;

// What the opening of a session has settled: what the server can do beyond version 3, and the most bytes that one READ asks
// for, one WRITE carries and one message to the server has, its length field included.
[Experimental("DRREMOTE001")]
internal sealed record SftpHello(SftpExtensions Extensions, int MaxReadLength, int MaxWriteLength, int MaxRequestLength);
