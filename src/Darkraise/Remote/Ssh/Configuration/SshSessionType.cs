using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Configuration;

/// <summary>What a connection is for, which <c>Match sessiontype</c> of an <c>ssh_config</c> file compares.</summary>
[Experimental("DRREMOTE001")]
public enum SshSessionType
{
    /// <summary>A shell, <c>shell</c> in the file.</summary>
    Shell,

    /// <summary>A command, <c>exec</c> in the file.</summary>
    Exec,

    /// <summary>A subsystem such as SFTP, <c>subsystem</c> in the file.</summary>
    Subsystem,

    /// <summary>No session: forwards alone, or a jump host. <c>none</c> in the file.</summary>
    None,
}
