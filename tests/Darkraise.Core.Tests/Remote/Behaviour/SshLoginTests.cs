using System.Collections.Concurrent;
using Darkraise.Remote;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Behaviour;

// The ways into the announced servers, and what a server that keeps the user out makes of it.
[Trait("Category", "RemoteServer")]
[Collection("RemoteServers")]
public sealed class SshLoginTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // Behind the port is the release that was announced, with a host key that was announced, and the key file is enough.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.AllIds), MemberType = typeof(AnnouncedServers))]
    public async Task A_key_file_logs_in_to_the_server_that_was_announced(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        RecordedOffer offer = RecordedOffer.Of(server);

        await using SshConnection connection = await SshConnection.ConnectAsync(announced.ConnectOptions(), Token);

        Assert.Equal(offer.Identification, connection.Info.ServerIdentification);
        Assert.Equal(offer.IsStrict, connection.Info.UsesStrictKeyExchange);
        Assert.Contains(connection.Info.HostKey.ToString(), announced.HostKeys);
        Assert.Equal("publickey", connection.Info.AuthenticationMethod);
        Assert.Equal(SshAuthenticationOutcome.Accepted, Assert.Single(connection.Info.AuthenticationAttempts).Outcome);
        Assert.Equal(announced.User, await connection.AskAsync("whoami"));
    }

    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.AllIds), MemberType = typeof(AnnouncedServers))]
    public async Task A_password_logs_in(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        using RemoteSecret password = RemoteSecret.FromText(announced.Password);
        SshConnectionOptions options = announced.ConnectOptions();
        options.Authentication = [new SshPasswordAuthentication(password)];

        await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);

        Assert.Equal("password", connection.Info.AuthenticationMethod);
        Assert.Equal(announced.User, await connection.AskAsync("whoami"));
    }

    // It is offered once, because servers count refusals, and the failure names what the server would have taken as well.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.AllIds), MemberType = typeof(AnnouncedServers))]
    public async Task A_wrong_password_is_refused(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        using RemoteSecret wrong = RemoteSecret.FromText($"not {announced.Password}");
        SshConnectionOptions options = announced.ConnectOptions();
        options.Authentication = [new SshPasswordAuthentication(wrong)];

        SshAuthenticationException refused = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            SshConnection.ConnectAsync(options, Token)
        );

        SshAuthenticationAttempt attempt = Assert.Single(refused.Attempts);
        Assert.Equal(new SshAuthenticationAttempt("password", null, SshAuthenticationOutcome.Refused), attempt);
        Assert.Contains("password", refused.AcceptedMethods);
        Assert.Contains("publickey", refused.AcceptedMethods);
        Assert.False(refused.IsTransient);
    }

    // OpenSSH passes on what PAM asks: the password, in one prompt that shows nothing of it. Dropbear is built without PAM and
    // does not name the method, so nobody is asked.
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.Ids), MemberType = typeof(AnnouncedServers))]
    public async Task A_server_that_asks_gets_its_answer(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);
        var asked = new ConcurrentQueue<SshInteractiveRequest>();
        SshConnectionOptions options = announced.ConnectOptions();
        options.Authentication =
        [
            new SshKeyboardInteractiveAuthentication(
                (request, _) =>
                {
                    asked.Enqueue(request);
                    RemoteSecret[] answers = [.. request.Prompts.Select(prompt => RemoteSecret.FromText(announced.Password))];
                    return ValueTask.FromResult<IReadOnlyList<RemoteSecret>?>(answers);
                }
            ),
        ];

        if (announced.Software != "openssh")
        {
            SshAuthenticationException failed = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
                SshConnection.ConnectAsync(options, Token)
            );
            Assert.Equal(SshAuthenticationOutcome.NotTried, Assert.Single(failed.Attempts).Outcome);
            Assert.Empty(asked);
            return;
        }

        await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);

        Assert.Equal("keyboard-interactive", connection.Info.AuthenticationMethod);
        SshInteractivePrompt question = Assert.Single(Assert.Single(asked).Prompts);
        Assert.False(question.Echo);
        Assert.Equal(announced.User, await connection.AskAsync("whoami"));
    }
}
