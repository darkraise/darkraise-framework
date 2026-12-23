using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Sftp.Transfers;

// What the walk of a tree keeps of a name until its turn comes. Attributes: what the server said about it, null in an upload.
// IsLink: the name is a link that was followed, and Type is that of what it leads to. MayBeLink: it can be one, because the
// server does not say what it is. IsPresent: a local folder had the name when a download came to it.
[Experimental("DRREMOTE001")]
internal readonly record struct SftpTreeEntry(
    string Name,
    SftpFileType Type,
    SftpAttributes? Attributes = null,
    bool IsLink = false,
    bool MayBeLink = false,
    bool IsPresent = false
);
