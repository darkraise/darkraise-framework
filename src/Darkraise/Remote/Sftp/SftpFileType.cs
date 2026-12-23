using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Sftp;

/// <summary>What a name on the server stands for.</summary>
[Experimental("DRREMOTE001")]
public enum SftpFileType
{
    /// <summary>The server did not say.</summary>
    Unknown,

    /// <summary>A regular file.</summary>
    File,

    /// <summary>A directory.</summary>
    Directory,

    /// <summary>A symbolic link, whatever it leads to.</summary>
    SymbolicLink,

    /// <summary>Something else, such as a device, a socket or a pipe.</summary>
    Other,
}
