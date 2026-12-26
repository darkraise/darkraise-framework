using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Remote.Ssh.KnownHosts;

/// <summary>
/// A key that was to be remembered could not be stored. The connect goes on with the key accepted once, so the next connect asks
/// about it again.
/// </summary>
/// <param name="Context">The host and its key.</param>
/// <param name="Failure">
/// Why the key was not stored: what the file system threw, or a <see cref="RemoteException"/> that names a limit.
/// </param>
/// <exception cref="ArgumentNullException"><paramref name="Context"/> or <paramref name="Failure"/> is null.</exception>
[Experimental("DRREMOTE001")]
public sealed record KnownHostsWriteFailure(HostKeyContext Context, Exception Failure)
{
    /// <summary>The host and its key.</summary>
    /// <exception cref="ArgumentNullException">The value is null.</exception>
    public HostKeyContext Context
    {
        get;
        init => field = Require(value, nameof(Context));
    } = Require(Context, nameof(Context));

    /// <summary>
    /// Why the key was not stored: what the file system threw, or a <see cref="RemoteException"/> that names a limit.
    /// </summary>
    /// <exception cref="ArgumentNullException">The value is null.</exception>
    public Exception Failure
    {
        get;
        init => field = Require(value, nameof(Failure));
    } = Require(Failure, nameof(Failure));

    private static T Require<T>(T value, string name)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(value, name);
        return value;
    }
}
