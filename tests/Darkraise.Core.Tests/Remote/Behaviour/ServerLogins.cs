using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Behaviour;

// Logins at an announced server with a method of the test's own in front of the key file that the server knows. So a method that
// the server refuses ends in a login all the same, and what it was refused for stands in the attempts.
internal static class ServerLogins
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static SshAuthenticationAttempt Attempt(
        SshPublicKey key,
        SshAuthenticationOutcome outcome,
        SshCertificate? certificate = null
    ) => new("publickey", key.Fingerprint, outcome) { CertificateId = certificate?.KeyId };

    // The attempts are these, the last of them lets the user in, and the key file is not needed.
    public static async Task AssertAcceptedAsync(
        this RemoteServer announced,
        SshAuthenticationMethod method,
        params SshAuthenticationAttempt[] expected
    )
    {
        SshAuthenticationAttempt[] attempts = await LogInAsync(announced, method);

        Assert.Equal(expected, attempts);
        Assert.Equal(SshAuthenticationOutcome.Accepted, attempts[^1].Outcome);
    }

    // The attempts of the method are these, none lets the user in, and the login goes on to the key file.
    public static async Task AssertRefusedAsync(
        this RemoteServer announced,
        SshAuthenticationMethod method,
        params SshAuthenticationAttempt[] expected
    )
    {
        SshAuthenticationAttempt[] attempts = await LogInAsync(announced, method);

        Assert.Equal(expected, attempts[..^1]);
        Assert.All(expected, static attempt => Assert.Equal(SshAuthenticationOutcome.Refused, attempt.Outcome));
        Assert.Equal(SshAuthenticationOutcome.Accepted, attempts[^1].Outcome);
    }

    private static async Task<SshAuthenticationAttempt[]> LogInAsync(RemoteServer announced, SshAuthenticationMethod method)
    {
        SshConnectionOptions options = announced.ConnectOptions();
        options.Authentication = [method, .. options.Authentication];

        await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);

        Assert.Equal(announced.User, await connection.AskAsync("whoami"));
        return [.. connection.Info.AuthenticationAttempts];
    }
}
