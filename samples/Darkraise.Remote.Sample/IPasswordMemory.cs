using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Authentication;

namespace Darkraise.Remote.Sample;

/// <summary>
/// What <c>connect</c> asks for the password of its host before it asks the person. This sample has none: the one for Windows has.
/// It serves one connect, and a failure of its own never ends that.
/// </summary>
internal interface IPasswordMemory
{
    /// <summary>Gives the password that is remembered, once, and for every further question the one that the person types.</summary>
    /// <returns>The password, which the login disposes, or null when there is none.</returns>
    ValueTask<RemoteSecret?> AskAsync(
        SshResolvedHost host,
        SshPasswordRequest request,
        Questions questions,
        CancellationToken cancellationToken
    );

    /// <summary>After a login that worked: remembers what was typed, if that is what the host has accepted.</summary>
    Task KeepAsync(
        SshResolvedHost host,
        IReadOnlyList<SshAuthenticationAttempt> attempts,
        Questions questions,
        CancellationToken cancellationToken
    );

    /// <summary>
    /// After a connect that failed or was given up, whatever ended it: forgets what was remembered, if the host has refused it.
    /// The attempts are what the login has tried, or none when it was not refused. Null stands for a cancel, which does not say it:
    /// what the host has judged may have been refused then.
    /// </summary>
    Task DropRefusedAsync(SshResolvedHost host, IReadOnlyList<SshAuthenticationAttempt>? attempts, Questions questions);
}
