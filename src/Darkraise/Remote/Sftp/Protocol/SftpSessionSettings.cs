using System.Diagnostics.CodeAnalysis;
using Darkraise.Logging;

namespace Darkraise.Remote.Sftp.Protocol;

// What a session takes over from its connection. The endpoint is null only where there is none, as with a program on this
// machine. ServerIdentification is the server's first line, by which one tells the servers with habits of their own.
[Experimental("DRREMOTE001")]
internal sealed record SftpSessionSettings(
    RemoteEndpoint? Endpoint,
    string ServerIdentification,
    RemoteLimits Limits,
    ISimpleLogger? Logger,
    TimeProvider Time
);
