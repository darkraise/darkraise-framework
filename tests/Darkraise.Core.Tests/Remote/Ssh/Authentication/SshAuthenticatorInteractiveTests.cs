using Darkraise.Remote;
using Darkraise.Remote.Ssh.Authentication;
using static Darkraise.Tests.Remote.Ssh.Authentication.LoginWire;

namespace Darkraise.Tests.Remote.Ssh.Authentication;

// The keyboard-interactive method (RFC 4256).
public sealed class SshAuthenticatorInteractiveTests
{
    private const int Limit = 60_000;

    // The course of a login whose password has expired, as RFC 4256 section 4 gives it.
    [Fact(Timeout = Limit)]
    public async Task Each_request_of_the_server_is_answered_in_turn()
    {
        var application = new LoginApplication();
        await using var login = new ScriptedLogin();

        string method = await login.RunAsync(
            [application.Interactive(["password"], ["newpass", "newpass"], [])],
            message =>
                message.ToString() switch
                {
                    "none" => [Failure("keyboard-interactive")],
                    "interactive" => [Questions("Password Authentication", "", ("Password: ", false))],
                    "answer password" =>
                    [
                        Questions(
                            "Password Expired",
                            "Your password has expired.",
                            ("Enter new password: ", false),
                            ("Show it: ", true)
                        ),
                    ],
                    "answer newpass|newpass" => [Questions("Password changed", "Password successfully changed for user23.")],
                    _ => [Success],
                }
        );

        Assert.Equal("keyboard-interactive", method);
        Assert.Equal(["none", "interactive", "answer password", "answer newpass|newpass", "answer "], login.Heard);
        Assert.Equal(
            [
                "interactive 1: Password Authentication//[Password: ]",
                "interactive 1: Password Expired/Your password has expired./[Enter new password: ][Show it: +]",
                "interactive 1: Password changed/Password successfully changed for user23./",
            ],
            application.Asked
        );
        Assert.Equal(0, application.Undisposed);
        byte[] request =
        [
            50,
            .. Field("user"),
            .. Field("ssh-connection"),
            .. Field("keyboard-interactive"),
            .. Field(""),
            .. Field(""),
        ];
        byte[] answers = [61, .. Number(2), .. Field("newpass"), .. Field("newpass")];
        byte[] noAnswers = [61, .. Number(0)];
        Assert.Equal(request, login.Messages[2].Payload);
        Assert.Equal(answers, login.Messages[4].Payload);
        Assert.Equal(noAnswers, login.Messages[5].Payload);
    }

    // sshd ends every login through PAM with a request that asks nothing and says nothing. A dialog without a word in it would
    // be all that a user sees of it.
    [Fact(Timeout = Limit)]
    public async Task A_request_with_nothing_in_it_is_answered_without_the_application()
    {
        var application = new LoginApplication();
        await using var login = new ScriptedLogin();

        await login.RunAsync(
            [application.Interactive(["p"])],
            message =>
                message.ToString() switch
                {
                    "none" => [Failure("keyboard-interactive")],
                    "interactive" => [Questions("", "", ("Password: ", false))],
                    "answer p" => [Questions("", "")],
                    _ => [Success],
                }
        );

        Assert.Equal(["none", "interactive", "answer p", "answer "], login.Heard);
        Assert.Equal(["interactive 1: //[Password: ]"], application.Asked);
    }

    // There is something to show and nothing to answer. What comes back does not matter, null included.
    [Theory(Timeout = Limit)]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(2)]
    public async Task What_a_callback_returns_for_a_request_without_prompts_is_not_used(int? count)
    {
        var application = new LoginApplication();
        await using var login = new ScriptedLogin();
        string[]? answers = count is { } number ? [.. Enumerable.Repeat("unused", number)] : null;

        await login.RunAsync(
            [application.Interactive(answers)],
            message =>
                message.ToString() switch
                {
                    "none" => [Failure("keyboard-interactive")],
                    "interactive" => [Questions("", "Approve the login on your phone.")],
                    _ => [Success],
                }
        );

        Assert.Equal(["none", "interactive", "answer "], login.Heard);
        Assert.Equal(["interactive 1: /Approve the login on your phone./"], application.Asked);
        Assert.Equal(0, application.Undisposed);
    }

    // Answers that do not fit the prompts could put a password into another field, which may be shown.
    [Theory(Timeout = Limit)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    public async Task Another_number_of_answers_than_prompts_ends_the_login_and_sends_none(int count)
    {
        var application = new LoginApplication();
        await using var login = new ScriptedLogin();
        string[] answers = [.. Enumerable.Repeat("a", count)];

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            login.RunAsync(
                [application.Interactive(answers)],
                message =>
                    message.Method == "none"
                        ? [Failure("keyboard-interactive")]
                        : [Questions("", "", ("User: ", true), ("Password: ", false))]
            )
        );

        Assert.Equal(["none", "interactive"], login.Heard);
        Assert.Equal(0, application.Undisposed);
    }

    [Fact(Timeout = Limit)]
    public async Task An_answer_that_is_null_ends_the_login_and_sends_none()
    {
        var application = new LoginApplication();
        await using var login = new ScriptedLogin();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            login.RunAsync(
                [
                    new SshKeyboardInteractiveAuthentication(
                        (_, _) => ValueTask.FromResult<IReadOnlyList<RemoteSecret>?>([application.Give("a")!, null!])
                    ),
                ],
                message =>
                    message.Method == "none"
                        ? [Failure("keyboard-interactive")]
                        : [Questions("", "", ("User: ", true), ("Password: ", false))]
            )
        );

        Assert.Equal(["none", "interactive"], login.Heard);
        Assert.Equal(0, application.Undisposed);
    }

    // An answer may be empty (RFC 4256 section 3.3).
    [Fact(Timeout = Limit)]
    public async Task An_empty_answer_is_sent()
    {
        var application = new LoginApplication();
        await using var login = new ScriptedLogin();

        await login.RunAsync(
            [application.Interactive(["", "b"])],
            message =>
                message.ToString() switch
                {
                    "none" => [Failure("keyboard-interactive")],
                    "interactive" => [Questions("", "", ("One: ", true), ("Two: ", true))],
                    _ => [Success],
                }
        );

        Assert.Equal(["none", "interactive", "answer |b"], login.Heard);
    }

    [Fact(Timeout = Limit)]
    public async Task Null_gives_the_method_up_and_the_next_one_is_tried()
    {
        var application = new LoginApplication();
        await using var login = new ScriptedLogin();

        SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            login.RunAsync(
                [application.Interactive((string[]?)null), application.Password("p", null)],
                message =>
                    message.Method == "keyboard-interactive"
                        ? [Questions("", "", ("Password: ", false))]
                        : [Failure("keyboard-interactive", "password")]
            )
        );

        Assert.Equal(["none", "interactive", "password p"], login.Heard);
        Assert.Equal(["interactive 1: //[Password: ]", "password 1", "password 2"], application.Asked);
        Assert.Equal(SshAuthenticationOutcome.NotTried, error.Attempts[0].Outcome);
        Assert.Equal("The server's questions were not answered.", error.Attempts[0].WhyNotTried);
        Assert.Equal(SshAuthenticationOutcome.Refused, error.Attempts[1].Outcome);
    }

    // The method is started again after a refusal, and each question of a run has the number of its start. The limit is 3 unless
    // the application sets another.
    [Theory(Timeout = Limit)]
    [InlineData(null, 3)]
    [InlineData(1, 1)]
    [InlineData(5, 5)]
    public async Task The_method_is_started_again_after_each_refusal_up_to_its_limit(int? maxAttempts, int starts)
    {
        var application = new LoginApplication();
        await using var login = new ScriptedLogin();
        SshKeyboardInteractiveAuthentication asked = maxAttempts is { } limit
            ? new(application.Answer(["a"])) { MaxAttempts = limit }
            : new(application.Answer(["a"]));

        SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            login.RunAsync(
                [asked],
                message =>
                    message.ToString() switch
                    {
                        "interactive" => [Questions("", "", ("Password: ", false))],
                        _ => [Failure("keyboard-interactive")],
                    }
            )
        );

        Assert.Equal(Enumerable.Range(1, starts).Select(attempt => $"interactive {attempt}: //[Password: ]"), application.Asked);
        Assert.Equal(starts, login.Heard.Count(sent => sent == "interactive"));
        Assert.Equal(starts, error.Attempts.Count);
        Assert.All(error.Attempts, attempt => Assert.Equal(SshAuthenticationOutcome.Refused, attempt.Outcome));
        Assert.Equal(0, application.Undisposed);
    }

    // sshd without PAM names the method and has nothing behind it. It counts every refusal, and the next method needs what is
    // left of them.
    [Fact(Timeout = Limit)]
    public async Task A_server_that_refuses_without_a_question_is_not_asked_again()
    {
        var application = new LoginApplication();
        await using var login = new ScriptedLogin();

        SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            login.RunAsync(
                [application.Interactive(["never"]), application.Password("p", null)],
                _ => [Failure("keyboard-interactive", "password")]
            )
        );

        Assert.Equal(["none", "interactive", "password p"], login.Heard);
        Assert.Equal(["password 1", "password 2"], application.Asked);
        Assert.Equal(
            new SshAuthenticationAttempt("keyboard-interactive", null, SshAuthenticationOutcome.Refused),
            error.Attempts[0]
        );
        Assert.Equal(2, error.Attempts.Count);
    }

    // The text of a server comes to the application as it was sent, for it is documented as untrusted, and bad UTF-8 does no
    // harm.
    [Fact(Timeout = Limit)]
    public async Task The_servers_words_reach_the_callback_as_they_are()
    {
        var application = new LoginApplication();
        await using var login = new ScriptedLogin();

        await login.RunAsync(
            [application.Interactive(["a"])],
            message =>
                message.ToString() switch
                {
                    "none" => [Failure("keyboard-interactive")],
                    "interactive" =>
                    [
                        [
                            60,
                            .. Field("\u001b[2J"),
                            .. Field([0x61, 0xFF]),
                            .. Field("en-US"),
                            .. Number(1),
                            .. Field("p\r\n"),
                            7,
                        ],
                    ],
                    _ => [Success],
                }
        );

        Assert.Equal(["interactive 1: \u001b[2J/a\uFFFD/[p\r\n+]"], application.Asked);
    }
}
