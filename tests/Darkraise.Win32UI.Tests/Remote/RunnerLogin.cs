using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Connections;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Testing;

namespace Darkraise.Win32UI.Tests.Remote;

// A login at the scripted server with the real agents of the runner.
[Experimental("DRREMOTE001")]
internal static class RunnerLogin
{
    // The attempts of a login that worked. `key` is the one that the server lets in.
    public static async Task<IReadOnlyList<SshAuthenticationAttempt>> RunAsync(
        SshPublicKey key,
        CancellationToken cancellationToken,
        params SshAuthenticationMethod[] methods
    )
    {
        await using var peer = new SshServerPeer(new SshServerPeerOptions { UserKeys = [key] });
        var options = new SshConnectionOptions("host.example", "user")
        {
            Route = peer.Route,
            HostKeyVerifier = new AcceptAll(),
            Authentication = [.. methods],
        };
        await using SshConnection connection = await SshConnection.ConnectAsync(options, cancellationToken);
        return connection.Info.AuthenticationAttempts;
    }

    private sealed class AcceptAll : IHostKeyVerifier
    {
        public ValueTask<HostKeyDecision> VerifyAsync(HostKeyContext context, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(HostKeyDecision.Accept);
    }
}
