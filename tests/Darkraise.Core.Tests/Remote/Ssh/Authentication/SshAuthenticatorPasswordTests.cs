using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Authentication;
using static Darkraise.Tests.Remote.Ssh.Authentication.LoginWire;

namespace Darkraise.Tests.Remote.Ssh.Authentication;

// The password method, and the change of a password that has expired (RFC 4252 section 8).
public sealed class SshAuthenticatorPasswordTests
{
    private const int Limit = 60_000;

    [Fact(Timeout = Limit)]
    public async Task A_password_is_sent_as_it_is_and_stays_the_callers()
    {
        // Neither the module nor the wire minds what is in it.
        using var password = new RemoteSecret([0x70, 0xC3, 0xA4, 0x00, 0xFF, 0x20]);
        await using var login = new ScriptedLogin();
        Task<string> running = login.Start([new SshPasswordAuthentication(password)]);
        await login.Link.ReceiveAsync(login.Token);
        login.Send(ServiceAccept);
        await login.Link.ReceiveAsync(login.Token);
        login.Send(Failure("password"));

        byte[] request = await login.Link.ReceiveAsync(login.Token);
        login.Send(Success);

        Assert.Equal("password", await login.EndAsync(running));
        byte[] expected =
        [
            50,
            .. Field("user"),
            .. Field("ssh-connection"),
            .. Field("password"),
            0,
            .. Field([0x70, 0xC3, 0xA4, 0x00, 0xFF, 0x20]),
        ];
        Assert.Equal(expected, request);
        Assert.False(LoginApplication.IsDisposed(password));
    }

    // One wrong password in a file of settings must not become as many refusals as the server allows.
    [Fact(Timeout = Limit)]
    public async Task A_given_password_is_offered_once()
    {
        using RemoteSecret password = RemoteSecret.FromText("p");
        await using var login = new ScriptedLogin();

        SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            login.RunAsync([new SshPasswordAuthentication(password)], _ => [Failure("password")])
        );

        Assert.Equal(["none", "password p"], login.Heard);
        Assert.Equal(SshAuthenticationOutcome.Refused, Assert.Single(error.Attempts).Outcome);
    }

    [Theory(Timeout = Limit)]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(5)]
    public async Task A_callback_is_asked_again_after_each_refusal_up_to_its_limit(int maxAttempts)
    {
        var application = new LoginApplication();
        await using var login = new ScriptedLogin();

        SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            login.RunAsync(
                [
                    new SshPasswordAuthentication((request, _) => application.Password(request, ["p"]))
                    {
                        MaxAttempts = maxAttempts,
                    },
                ],
                _ => [Failure("password")]
            )
        );

        Assert.Equal(Enumerable.Range(1, maxAttempts).Select(attempt => $"password {attempt}"), application.Asked);
        Assert.Equal(maxAttempts, error.Attempts.Count);
        Assert.Equal(maxAttempts + 1, login.Heard.Count());
        Assert.Equal(0, application.Undisposed);
    }

    [Fact(Timeout = Limit)]
    public async Task A_callback_that_gives_nothing_is_an_attempt_that_was_not_made()
    {
        var application = new LoginApplication();
        await using var login = new ScriptedLogin();

        SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            login.RunAsync([application.Password((string?)null)], _ => [Failure("password")])
        );

        Assert.Equal(["none"], login.Heard);
        Assert.Equal(
            new SshAuthenticationAttempt("password", null, SshAuthenticationOutcome.NotTried)
            {
                WhyNotTried = "No password was given.",
            },
            Assert.Single(error.Attempts)
        );
    }

    [Fact(Timeout = Limit)]
    public async Task An_empty_password_is_sent()
    {
        var application = new LoginApplication();
        await using var login = new ScriptedLogin();

        await login.RunAsync(
            [application.Password("")],
            message => message.Method == "password" ? [Success] : [Failure("password")]
        );

        Assert.Equal(["none", "password "], login.Heard);
    }

    // The old password is the one that the server has just taken, however often it asks for a better new one.
    [Fact(Timeout = Limit)]
    public async Task An_expired_password_is_changed_with_what_the_callback_gives()
    {
        var application = new LoginApplication();
        using RemoteSecret password = RemoteSecret.FromText("old");
        await using var login = new ScriptedLogin();

        string method = await login.RunAsync(
            [new SshPasswordAuthentication(password) { ChangePassword = application.NewPassword("short", "long enough") }],
            message =>
                message.ToString() switch
                {
                    "none" => [Failure("password")],
                    "password old" => [PasswordChange("It has expired.")],
                    "password old > short" => [PasswordChange("Too short.")],
                    _ => [Success],
                }
        );

        Assert.Equal("password", method);
        Assert.Equal(["none", "password old", "password old > short", "password old > long enough"], login.Heard);
        Assert.Equal(["new password 1: It has expired.", "new password 2: Too short."], application.Asked);
        Assert.Equal(0, application.Undisposed);
        Assert.False(LoginApplication.IsDisposed(password));
        byte[] expected =
        [
            50,
            .. Field("user"),
            .. Field("ssh-connection"),
            .. Field("password"),
            1,
            .. Field("old"),
            .. Field("long enough"),
        ];
        Assert.Equal(expected, login.Messages[^1].Payload);
    }

    // Without a new password the server's question stays open, and the next request ends it (RFC 4252 section 5). The server has
    // not refused the old password, so nobody is asked for one again, and the failure says what is the matter with it.
    [Theory(Timeout = Limit)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Without_a_new_password_the_old_one_has_no_verdict(bool hasCallback)
    {
        var application = new LoginApplication();
        await using var login = new ScriptedLogin();

        SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            login.RunAsync(
                [
                    new SshPasswordAuthentication((request, _) => application.Password(request, ["one", "two"]))
                    {
                        ChangePassword = hasCallback ? application.NewPassword((string?)null) : null,
                    },
                    new SshPublicKeyAuthentication(LoginKeys.Ed25519),
                ],
                message => message.Method == "password" ? [PasswordChange("Expired.")] : [Failure("password", "publickey")]
            )
        );

        Assert.Equal(["none", "password one", "query ed25519 ssh-ed25519"], login.Heard);
        string[] asked = hasCallback ? ["password 1", "new password 1: Expired."] : ["password 1"];
        Assert.Equal(asked, application.Asked);
        Assert.Equal(
            new SshAuthenticationAttempt("password", null, SshAuthenticationOutcome.NotTried)
            {
                WhyNotTried = "The password has expired, and no new one was given.",
            },
            error.Attempts[0]
        );
        Assert.Equal(["NotTried", "Refused"], error.Attempts.Select(attempt => attempt.Outcome.ToString()));
        Assert.Contains("The password has expired", error.Message, StringComparison.Ordinal);
        Assert.Equal(0, application.Undisposed);
    }

    // A server that finds no new password good enough comes to an end, and nobody is asked for the old one again.
    [Fact(Timeout = Limit)]
    public async Task A_new_password_is_asked_for_as_often_as_the_limit_allows()
    {
        var application = new LoginApplication();
        await using var login = new ScriptedLogin();

        SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            login.RunAsync(
                [
                    new SshPasswordAuthentication((request, _) => application.Password(request, ["one", "two"]))
                    {
                        MaxAttempts = 2,
                        ChangePassword = application.NewPassword("n"),
                    },
                ],
                message => message.Method == "password" ? [PasswordChange("")] : [Failure("password")]
            )
        );

        Assert.Equal(["none", "password one", "password one > n", "password one > n"], login.Heard);
        Assert.Equal(["password 1", "new password 1: ", "new password 2: "], application.Asked);
        SshAuthenticationAttempt attempt = Assert.Single(error.Attempts);
        Assert.Equal(SshAuthenticationOutcome.NotTried, attempt.Outcome);
        Assert.Equal("The password has expired, and the server took no new one.", attempt.WhyNotTried);
        Assert.Equal(0, application.Undisposed);
    }

    // The limit holds for the whole login, not for each password.
    [Fact(Timeout = Limit)]
    public async Task The_limit_of_new_passwords_counts_over_partial_successes()
    {
        var application = new LoginApplication();
        await using var login = new ScriptedLogin();
        int changes = 0;

        SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            login.RunAsync(
                [
                    new SshPasswordAuthentication((request, _) => application.Password(request, ["one", "two"]))
                    {
                        MaxAttempts = 2,
                        ChangePassword = application.NewPassword("n"),
                    },
                ],
                message =>
                    message.Method != "password" ? [Failure("password")]
                    : message.IsFlagged && ++changes == 1 ? [Partial("password")]
                    : [PasswordChange("")]
            )
        );

        Assert.Equal(["none", "password one", "password one > n", "password two", "password two > n"], login.Heard);
        Assert.Equal(["password 1", "new password 1: ", "password 2", "new password 2: "], application.Asked);
        Assert.Equal(["PartiallyAccepted", "NotTried"], error.Attempts.Select(attempt => attempt.Outcome.ToString()));
        Assert.Equal(0, application.Undisposed);
    }

    // The new password was taken and there is more to come, or the old one was not changed.
    [Theory(Timeout = Limit)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task What_answers_a_change_is_a_verdict_on_the_password(bool isChanged)
    {
        var application = new LoginApplication();
        using RemoteSecret password = RemoteSecret.FromText("old");
        await using var login = new ScriptedLogin();
        string[] methods = ["password", "keyboard-interactive"];

        SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            login.RunAsync(
                [new SshPasswordAuthentication(password) { ChangePassword = application.NewPassword("new") }],
                message =>
                    message.ToString() switch
                    {
                        "password old" => [PasswordChange("Expired.")],
                        "password old > new" => [isChanged ? Partial(methods) : Failure(methods)],
                        _ => [Failure(methods)],
                    }
            )
        );

        Assert.Equal(["none", "password old", "password old > new"], login.Heard);
        Assert.Equal(
            isChanged ? SshAuthenticationOutcome.PartiallyAccepted : SshAuthenticationOutcome.Refused,
            Assert.Single(error.Attempts).Outcome
        );
    }

    // RFC 4253 section 6.1: a message of 32,768 bytes is the longest that every server takes. The rest of this request has 44.
    [Theory(Timeout = Limit)]
    [InlineData(32_768 - 44, true)]
    [InlineData(32_768 - 43, false)]
    public async Task A_password_too_long_for_a_message_ends_the_login_before_it_is_sent(int length, bool fits)
    {
        var application = new LoginApplication();
        await using var login = new ScriptedLogin();
        Task<string> running = login.RunAsync(
            [application.Password(new string('p', length))],
            message => message.Method == "password" ? [Success] : [Failure("password")]
        );

        if (fits)
        {
            Assert.Equal("password", await running);
            Assert.Equal(32_768, login.Messages[^1].Payload.Length);
        }
        else
        {
            ArgumentException error = await Assert.ThrowsAsync<ArgumentException>(() => running);
            Assert.DoesNotContain("ppp", error.Message, StringComparison.Ordinal);
            Assert.Equal(["none"], login.Heard);
        }

        Assert.Equal(0, application.Undisposed);
    }

    // The request lies in a buffer of the pool, which others use after the login. The password in it is gone as soon as the link
    // has taken the request, and at the end of a login whose request has never left.
    [Theory(Timeout = Limit)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task No_password_stays_in_the_buffer_of_its_request(bool leaves)
    {
        const string text = "a password that stands in no other test";
        CancellationToken token = TestContext.Current.CancellationToken;
        byte[] secret = Encoding.UTF8.GetBytes(text);
        using RemoteSecret password = RemoteSecret.FromText(text);
        var method = new WatchedMethod(new SshPasswordAuthentication(password));
        var clock = new ManualClock();
        using var link = new ManualLink(clock);
        var options = new SshAuthenticationOptions
        {
            UserName = "user",
            Methods = [method],
            RoundTripTimeout = TimeSpan.FromSeconds(10),
        };
        Task<SshAuthenticationResult> login = SshAuthenticator.AuthenticateAsync(link, options, new NextLayer(), token);
        await link.WaitForRequestAsync(token);
        Assert.Equal("service ssh-userauth", link.Take()?.ToString());
        link.Handler.OnPacket(ServiceAccept);
        await link.WaitForRequestAsync(token);
        Assert.Equal("none", link.Take()?.ToString());
        link.Handler.OnPacket(Failure("password"));
        await link.WaitForRequestAsync(token);
        ReadOnlyMemory<byte> request = method.Requests!.Memory;
        Assert.True(request.Span.IndexOf(secret) > 0);

        if (leaves)
        {
            Assert.Equal($"password {text}", link.Take()?.ToString());
            Assert.Equal(-1, request.Span.IndexOf(secret));
            link.Handler.OnPacket(Success);
            Assert.Equal("password", (await login.WaitAsync(token)).Method);
        }
        else
        {
            clock.Advance(options.RoundTripTimeout);
            await Assert.ThrowsAsync<RemoteTimeoutException>(() => login.WaitAsync(token));
            Assert.Equal(-1, request.Span.IndexOf(secret));
        }
    }

    // Whoever disposes of a password that a connect still needs gets no login with zeros in its place.
    [Fact(Timeout = Limit)]
    public async Task A_password_that_was_disposed_ends_the_login()
    {
        RemoteSecret password = RemoteSecret.FromText("p");
        await using var login = new ScriptedLogin();
        Task<string> running = login.Start([new SshPasswordAuthentication(password)]);
        password.Dispose();
        await login.GreetAsync("password");

        await Assert.ThrowsAsync<ObjectDisposedException>(() => login.EndAsync(running));

        Assert.Equal(["none"], login.Heard);
    }

    // The user's name is the options' alone, in every request.
    [Fact(Timeout = Limit)]
    public async Task Each_request_names_the_user_and_the_service()
    {
        var application = new LoginApplication();
        await using var login = new ScriptedLogin();

        await login.RunAsync(
            [application.Password("a", "b")],
            message => message.ToString() == "password b" ? [Success] : [Failure("password")]
        );

        Assert.All(login.Messages.Skip(1), message => Assert.Equal(("user", "ssh-connection"), (message.User, message.Service)));
    }

    // Shows the buffer that the login writes its requests into.
    private sealed class WatchedMethod(SshPasswordAuthentication method) : SshAuthenticationMethod
    {
        public WireBuffer? Requests { get; private set; }

        public override string Name => method.Name;

        internal override SshAuthenticatorMethod Begin(SshAuthenticatorWalk walk)
        {
            Requests = walk.Authenticator.NewMessage();
            return method.Begin(walk);
        }
    }
}
