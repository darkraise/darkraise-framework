using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Sftp.Transfers;

// A name in a local folder that was free when a tree came to it, and that something has now. Another entry of the tree made it as
// a rule: the disk takes the two names for one. A tree reports it as SftpProblemKind.NameCollision.
[Experimental("DRREMOTE001")]
internal sealed class SftpNameTakenException(string message) : IOException(message);
