using Darkraise.Remote;
using Darkraise.Remote.Ssh.Authentication;
using static Darkraise.Tests.Remote.Ssh.Authentication.LoginWire;

namespace Darkraise.Tests.Remote.Ssh.Authentication;

// How long a login waits: for each answer of the server as long as the options say, and for the application without end.
public sealed class SshAuthenticatorTimeTests
{
    private const int Limit = 60_000;

    private static readonly TimeSpan RoundTrip = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan Moment = TimeSpan.FromMilliseconds(1);

    // The server goes silent on one message after another: the service, the first request, a password, a key, its signature,
    // the start of keyboard-interactive and its answers. Once it has refused the password, its silence ends the login for good:
    // another try would send that password again.
    [Theory(Timeout = Limit)]
    [InlineData("service ssh-userauth", false)]
    [InlineData("none", false)]
    [InlineData("password p", false)]
    [InlineData("query ed25519 ssh-ed25519", true)]
    [InlineData("sign ed25519 ssh-ed25519", true)]
    [InlineData("interactive", true)]
    [InlineData("answer a", true)]
    public async Task Each_answer_of_the_server_has_a_limit(string last, bool isRefused)
    {
        var clock = new ManualClock();
        var application = new LoginApplication();
        await using var login = new ScriptedLogin(time: clock) { RoundTripTimeout = RoundTrip };
        Task<string> running = login.Start([
            application.Password("p", null),
            new SshPublicKeyAuthentication(LoginKeys.Ed25519),
            application.Interactive(["a"]),
        ]);
        LoginMessage message;
        while ((message = await login.ReceiveAsync()).ToString() != last)
        {
            // An answer that takes nearly as long as it may leaves the next one all of its time.
            clock.Advance(RoundTrip - Moment);
            login.Send(
                message.Method switch
                {
                    "" => ServiceAccept,
                    "publickey" when !message.IsFlagged => PublicKeyOk(message),
                    "keyboard-interactive" => Questions("", "", ("? ", false)),
                    _ => Failure("password", "publickey", "keyboard-interactive"),
                }
            );
        }

        clock.Advance(RoundTrip - Moment);
        Assert.False(running.IsCompleted);
        clock.Advance(Moment);

        Exception? thrown = await Record.ExceptionAsync(() => login.EndAsync(running));
        if (isRefused)
        {
            SshAuthenticationException refused = Assert.IsType<SshAuthenticationException>(thrown);
            Assert.Equal(new SshAuthenticationAttempt("password", null, SshAuthenticationOutcome.Refused), refused.Attempts[0]);
            // An answer that the server never judged was not refused: it may wait for an approval on another device.
            Assert.DoesNotContain(refused.Attempts, static attempt => attempt.Method == "keyboard-interactive");
            thrown = refused.InnerException;
        }

        RemoteTimeoutException error = Assert.IsType<RemoteTimeoutException>(thrown);
        Assert.Equal(RemotePhase.Authentication, error.Phase);
        Assert.Equal(login.Link.Endpoint, error.Endpoint);
        Assert.False(login.Next.WasAttached);
        Assert.Equal(0, application.Undisposed);
    }

    // A message that waits for a key exchange to end is a round trip too. When its time has run out it does not leave any more,
    // and with it stays the password in it.
    [Fact(Timeout = Limit)]
    public async Task A_message_that_has_not_left_in_time_never_does()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        var clock = new ManualClock();
        using RemoteSecret password = RemoteSecret.FromText("p");
        using var link = new ManualLink(clock);
        var options = new SshAuthenticationOptions
        {
            UserName = "user",
            Methods = [new SshPasswordAuthentication(password)],
            RoundTripTimeout = RoundTrip,
        };
        Task<SshAuthenticationResult> login = SshAuthenticator.AuthenticateAsync(link, options, new NextLayer(), token);
        await link.WaitForRequestAsync(token);
        Assert.Equal("service ssh-userauth", link.Take()?.ToString());
        Assert.Null(link.Take());
        link.Handler.OnPacket(ServiceAccept);
        await link.WaitForRequestAsync(token);
        Assert.Equal("none", link.Take()?.ToString());
        link.Handler.OnPacket(Failure("password"));
        await link.WaitForRequestAsync(token);

        clock.Advance(RoundTrip);

        await Assert.ThrowsAsync<RemoteTimeoutException>(() => login.WaitAsync(token));
        Assert.Null(link.Take());
    }

    // The answer has crossed the client's good-bye. The server did nothing wrong, and a success that comes too late lets nobody
    // in.
    [Fact(Timeout = Limit)]
    public async Task An_answer_that_comes_after_the_end_of_the_login_changes_nothing()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        var clock = new ManualClock();
        var next = new NextLayer();
        using var link = new ManualLink(clock);
        var options = new SshAuthenticationOptions
        {
            UserName = "user",
            Methods = [],
            RoundTripTimeout = RoundTrip,
        };
        Task<SshAuthenticationResult> login = SshAuthenticator.AuthenticateAsync(link, options, next, token);
        await link.WaitForRequestAsync(token);
        Assert.Equal("service ssh-userauth", link.Take()?.ToString());
        link.Handler.OnPacket(ServiceAccept);
        await link.WaitForRequestAsync(token);
        Assert.Equal("none", link.Take()?.ToString());
        clock.Advance(RoundTrip);
        await Assert.ThrowsAsync<RemoteTimeoutException>(() => login.WaitAsync(token));

        Assert.True(link.Handler.OnPacket(Failure("password")));
        Assert.True(link.Handler.OnPacket(Success));
        Assert.True(link.Handler.OnPacket(Banner("late")));
        Assert.NotSame(next, link.Handler);
    }

    // The server has said why it hangs up, and the application shows it in a dialog that blocks its thread, say. The login does
    // not wait for the one who reads it, and without a limit for the server's answers neither.
    [Fact(Timeout = Limit)]
    public async Task A_banner_in_front_of_the_end_holds_the_login_up_for_a_moment_only()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        var clock = new ManualClock();
        var shown = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var read = new TaskCompletionSource();
        var cause = new RemoteConnectionException("The server is gone.", isTransient: true);
        using var link = new ManualLink(clock)
        {
            // Both are there before the login looks at either.
            Waiting = handler =>
            {
                handler.OnPacket(Banner("Closed for today"));
                handler.OnClosed(cause);
            },
        };
        var options = new SshAuthenticationOptions
        {
            UserName = "user",
            Methods = [],
            RoundTripTimeout = Timeout.InfiniteTimeSpan,
            Banner = text =>
            {
                shown.SetResult(text);
                read.Task.Wait(token);
            },
        };
        Task<SshAuthenticationResult> login = SshAuthenticator.AuthenticateAsync(link, options, new NextLayer(), token);
        Assert.Equal("Closed for today", await shown.Task.WaitAsync(token));

        clock.Advance(TimeSpan.FromSeconds(5) - Moment);
        Assert.False(login.IsCompleted);
        clock.Advance(Moment);

        Assert.Same(cause, await Record.ExceptionAsync(() => login.WaitAsync(token)));
        read.SetResult();
    }

    [Fact(Timeout = Limit)]
    public async Task Without_a_limit_nothing_runs_out()
    {
        var clock = new ManualClock();
        await using var login = new ScriptedLogin(time: clock) { RoundTripTimeout = Timeout.InfiniteTimeSpan };
        Task<string> running = login.Start([]);
        await login.ReceiveAsync();

        Assert.Equal(0, clock.Armed);
        clock.Advance(TimeSpan.FromDays(365));

        login.Send(ServiceAccept);
        await login.ReceiveAsync();
        login.Send(Success);
        Assert.Equal("none", await login.EndAsync(running));
    }

    // A person may fetch the password from another room. sshd itself gives a login two minutes, which is its own affair.
    [Fact(Timeout = Limit)]
    public async Task The_time_that_a_callback_takes_does_not_count()
    {
        var clock = new ManualClock();
        var application = new LoginApplication();
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var answer = new TaskCompletionSource<RemoteSecret?>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var login = new ScriptedLogin(time: clock) { RoundTripTimeout = RoundTrip };
        Task<string> running = login.Start([
            new SshPasswordAuthentication(
                (_, _) =>
                {
                    asked.SetResult();
                    return new ValueTask<RemoteSecret?>(answer.Task);
                }
            ),
        ]);
        await login.GreetAsync("password");
        await asked.Task.WaitAsync(login.Token);

        Assert.Equal(0, clock.Armed);
        clock.Advance(TimeSpan.FromHours(1));
        answer.SetResult(application.Give("p"));

        Assert.Equal("password p", (await login.ReceiveAsync()).ToString());
        login.Send(Success);
        Assert.Equal("password", await login.EndAsync(running));
        Assert.Equal(0, application.Undisposed);
    }

    // A server must not keep a login alive with banners. The time that the application takes to show one is not the server's,
    // though.
    [Fact(Timeout = Limit)]
    public async Task A_banner_does_not_start_the_clock_of_a_round_trip_again()
    {
        var clock = new ManualClock();
        var shown = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var seen = new ManualResetEventSlim();
        await using var login = new ScriptedLogin(time: clock)
        {
            RoundTripTimeout = RoundTrip,
            Banner = _ =>
            {
                shown.SetResult();
                seen.Wait(TestContext.Current.CancellationToken);
            },
        };
        Task<string> running = login.Start([]);
        await login.ReceiveAsync();
        clock.Advance(RoundTrip / 2);

        login.Send(Banner("Welcome"));
        await shown.Task.WaitAsync(login.Token);
        Assert.Equal(0, clock.Armed);
        clock.Advance(TimeSpan.FromHours(1));
        seen.Set();

        // The clock goes on with the half that was left.
        await clock.AdvanceWhenArmedAsync((RoundTrip / 2) - Moment);
        Assert.False(running.IsCompleted);
        clock.Advance(Moment);
        await Assert.ThrowsAsync<RemoteTimeoutException>(() => login.EndAsync(running));
    }
}
