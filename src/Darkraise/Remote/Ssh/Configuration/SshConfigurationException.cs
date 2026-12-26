using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Configuration;

/// <summary>
/// An <c>ssh_config</c> file could not be read, holds what no such file may hold, or asks for something that is not applied and
/// must not be passed over. It is never transient.
/// </summary>
/// <remarks>
/// The message names the file, and the line where one is to blame. What it quotes of the file is escaped. Where the system
/// refused to read a file, its exception is the <see cref="Exception.InnerException"/>.
/// </remarks>
[Experimental("DRREMOTE001")]
public sealed class SshConfigurationException : RemoteException
{
    internal SshConfigurationException(
        string message,
        IReadOnlyList<SshUnappliedDirective> notApplied,
        Exception? innerException = null
    )
        : base(message, isTransient: false, endpoint: null, innerException) => NotApplied = notApplied;

    /// <summary>The lines that are not applied and must not be passed over. It is empty for every other failure.</summary>
    public IReadOnlyList<SshUnappliedDirective> NotApplied { get; }
}
