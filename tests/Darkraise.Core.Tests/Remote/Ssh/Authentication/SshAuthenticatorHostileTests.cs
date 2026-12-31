using Darkraise.Remote;
using Darkraise.Remote.Ssh.Authentication;
using static Darkraise.Tests.Remote.Ssh.Authentication.LoginWire;

namespace Darkraise.Tests.Remote.Ssh.Authentication;

// A server that breaks the protocol during a login. Each time the connection ends with a RemoteProtocolException, the login
// ends with that very exception, and the link was not handed on.
public sealed class SshAuthenticatorHostileTests
{
    private const int Limit = 60_000;

    private const string Everything = "password,publickey,keyboard-interactive";

    private static readonly byte[] Reply60 = [60, .. Field("ssh-ed25519"), .. Field([])];

    // The number 60 has the form of a PK_OK, whose content nobody comes to read here.
    public static TheoryData<string, byte[]> UnaskedAnswers =>
        new()
        {
            { "for the service", Failure("password") },
            { "for the service", Success },
            { "for the service", Reply60 },
            { "for none", ServiceAccept },
            { "for none", Reply60 },
            { "for a signature", Reply60 },
            { "for a signature", ServiceAccept },
            { "in a prompt", ServiceAccept },
            { "in a prompt", Failure("password") },
            { "in a prompt", Success },
            { "in a prompt", Reply60 },
        };

    // A success that nobody asked for must not hand the link on, and neither may any other answer reach a message it does not
    // belong to.
    [Theory(Timeout = Limit)]
    [MemberData(nameof(UnaskedAnswers))]
    public async Task An_answer_that_nothing_waits_for_ends_the_connection(string moment, byte[] answer)
    {
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var never = new TaskCompletionSource<RemoteSecret?>();
        SshAuthenticationMethod method =
            moment == "for a signature"
                ? new SshPublicKeyAuthentication(LoginKeys.Ed25519)
                : new SshPasswordAuthentication(
                    (_, _) =>
                    {
                        asked.SetResult();
                        return new ValueTask<RemoteSecret?>(never.Task);
                    }
                );
        await using var login = new ScriptedLogin();
        Task<string> running = login.Start([method]);
        await login.ReceiveAsync();
        if (moment != "for the service")
        {
            login.Send(ServiceAccept);
            await login.ReceiveAsync();
        }

        if (moment == "for a signature")
        {
            login.Send(Failure(Everything));
            login.Send(PublicKeyOk(await login.ReceiveAsync()));
            Assert.True((await login.ReceiveAsync()).IsFlagged);
        }
        else if (moment == "in a prompt")
        {
            login.Send(Failure(Everything));
            await asked.Task.WaitAsync(login.Token);
        }

        login.Send(answer);

        await AssertBreachAsync(login, running);
    }

    // Both answers are there before the client can say anything more.
    [Theory(Timeout = Limit)]
    [InlineData(new byte[] { 51, 0, 0, 0, 0, 0 })]
    [InlineData(new byte[] { 52 })]
    public async Task A_second_answer_to_one_message_ends_the_connection(byte[] second)
    {
        await using var login = new ScriptedLogin();
        Task<string> running = login.Start([new LoginApplication().Password("p")]);
        await login.ReceiveAsync();
        login.Send(ServiceAccept);
        await login.ReceiveAsync();

        login.Link.HoldsSends = true;
        login.Send(Failure("password"), second);

        await AssertBreachAsync(login, running);
    }

    // RFC 4252 section 6: these belong to the protocol behind the login.
    [Theory(Timeout = Limit)]
    [InlineData((byte)80)]
    [InlineData((byte)82)]
    [InlineData((byte)90)]
    [InlineData((byte)94)]
    [InlineData((byte)100)]
    [InlineData((byte)127)]
    public async Task A_message_of_the_connection_protocol_ends_the_connection(byte number)
    {
        await using var login = new ScriptedLogin();
        Task<string> running = login.Start([]);
        await login.ReceiveAsync();

        login.Send([number, 0, 0, 0, 0]);

        await AssertBreachAsync(login, running);
    }

    [Fact(Timeout = Limit)]
    public async Task A_number_that_the_login_does_not_know_is_left_to_the_link()
    {
        await using var login = new ScriptedLogin();
        byte[] numbers = [5, 50, 54, 59, 61, 79];

        string method = await login.RunAsync([], _ => [.. numbers.Select(number => (byte[])[number]), Success]);

        Assert.Equal("none", method);
        Assert.Equal(numbers.Length, login.Link.Unknown);
    }

    // What would be signed is a request that the client never thought of.
    [Fact(Timeout = Limit)]
    public async Task An_ok_for_another_key_ends_the_connection_and_nothing_is_signed()
    {
        await using var login = new ScriptedLogin();
        Task<string> running = login.Start([new SshPublicKeyAuthentication(LoginKeys.Ed25519, LoginKeys.Other)]);
        await login.GreetAsync("publickey");
        LoginMessage query = await login.ReceiveAsync();
        Assert.Equal("query ed25519 ssh-ed25519", query.ToString());

        login.Send([60, .. Field(query.Algorithm), .. Field(LoginKeys.Other.PublicKey.Blob.Span)]);

        await AssertBreachAsync(login, running);
        Assert.Equal(["none", "query ed25519 ssh-ed25519"], login.Heard);
    }

    public static TheoryData<string, byte[]> BrokenAnswers =>
        new()
        {
            { "service", [6, .. Field("ssh-connection")] },
            { "service", [.. ServiceAccept, 0] },
            { "none", [51] },
            { "none", [51, .. Field("password")] },
            { "none", [.. Failure("password"), 0] },
            { "none", [.. Success, 0] },
            { "none", [53, .. Field("no language")] },
            { "password", [60, .. Field("prompt")] },
            { "password", [.. PasswordChange("prompt"), 0] },
            { "publickey", [60, .. Field("ssh-ed25519")] },
            { "publickey", [60, .. Field("ssh-ed25519"), .. Field("a blob"), 0] },
            { "keyboard-interactive", [60, .. Field(""), .. Field(""), .. Field("")] },
            { "keyboard-interactive", [60, .. Field(""), .. Field(""), .. Field(""), .. Number(1)] },
            { "keyboard-interactive", [.. Questions("", "", ("Password: ", false)), 0] },
        };

    [Theory(Timeout = Limit)]
    [MemberData(nameof(BrokenAnswers))]
    public async Task An_answer_that_is_not_of_its_form_ends_the_connection(string to, byte[] answer)
    {
        var application = new LoginApplication();
        await using var login = new ScriptedLogin();
        SshAuthenticationMethod method = to switch
        {
            "publickey" => new SshPublicKeyAuthentication(LoginKeys.Ed25519),
            "keyboard-interactive" => application.Interactive(["never"]),
            _ => application.Password("p"),
        };

        Task<string> running = login.Start([method]);
        await login.ReceiveAsync();
        if (to != "service")
        {
            login.Send(ServiceAccept);
            await login.ReceiveAsync();
            if (to != "none")
            {
                login.Send(Failure(to));
                Assert.Equal(to, (await login.ReceiveAsync()).Method);
            }
        }

        login.Send(answer);

        await AssertBreachAsync(login, running);
    }

    [Theory(Timeout = Limit)]
    [InlineData(64, false)]
    [InlineData(65, true)]
    public async Task A_request_has_no_more_prompts_than_the_limit(int count, bool isTooMany)
    {
        (string, bool)[] prompts = [.. Enumerable.Range(0, count).Select(number => ($"{number}? ", false))];
        string[] answers = [.. Enumerable.Repeat("a", count)];

        await AssertLimitAsync(
            isTooMany ? nameof(RemoteLimits.MaxAuthenticationPrompts) : null,
            new LoginApplication().Interactive(answers),
            message => message.Number == 61 ? [Success] : [Questions("", "", prompts)]
        );
    }

    // A server that asks without end, which only the number of its requests can stop.
    [Theory(Timeout = Limit)]
    [InlineData(64, false)]
    [InlineData(65, true)]
    public async Task A_run_has_no_more_requests_than_the_limit(int count, bool isTooMany)
    {
        int asked = 0;
        var application = new LoginApplication();

        await AssertLimitAsync(
            isTooMany ? nameof(RemoteLimits.MaxAuthenticationRequests) : null,
            application.Interactive(["a"]),
            _ => asked++ == count ? [Success] : [Questions("", "", ("Again: ", false))]
        );

        Assert.Equal(64, application.Asked.Count());
    }

    // An empty banner has 9 bytes and counts with all of them, whether or not the application wants to see banners.
    [Theory(Timeout = Limit)]
    [InlineData(7, false, false)]
    [InlineData(7, true, false)]
    [InlineData(8, false, true)]
    [InlineData(8, true, true)]
    public async Task Banners_without_end_pass_the_limit(int count, bool isShown, bool isTooMany)
    {
        var application = new LoginApplication();
        await using var login = new ScriptedLogin(limits: new RemoteLimits { MaxBannerLength = 7 * 9 })
        {
            Banner = isShown ? application.Banner : null,
        };
        Task<string> running = login.Start([]);
        await login.ReceiveAsync();

        login.Send([.. Enumerable.Repeat(Banner(""), count), ServiceAccept]);

        if (isTooMany)
        {
            RemoteProtocolException error = await AssertBreachAsync(login, running);
            Assert.Equal(nameof(RemoteLimits.MaxBannerLength), error.Limit);
        }
        else
        {
            await login.ReceiveAsync();
            login.Send(Success);
            Assert.Equal("none", await login.EndAsync(running));
            Assert.Equal(isShown ? count : 0, application.Asked.Count());
        }
    }

    [Fact(Timeout = Limit)]
    public async Task A_list_of_methods_has_a_limit()
    {
        await using var login = new ScriptedLogin(limits: new RemoteLimits { MaxNameListLength = 16 });
        Task<string> running = login.Start([]);
        await login.ReceiveAsync();
        login.Send(ServiceAccept);
        await login.ReceiveAsync();

        login.Send(Failure("password", "publickey"));

        RemoteProtocolException error = await AssertBreachAsync(login, running);
        Assert.Equal(nameof(RemoteLimits.MaxNameListLength), error.Limit);
    }

    // Has the server answer keyboard-interactive, which passes the limit or logs in.
    private static async Task AssertLimitAsync(string? limit, SshAuthenticationMethod method, Func<LoginMessage, byte[][]> answer)
    {
        await using var login = new ScriptedLogin();
        Task<string> running = login.RunAsync(
            [method],
            message => message.Method == "none" ? [Failure("keyboard-interactive")] : answer(message)
        );
        if (limit is null)
        {
            Assert.Equal("keyboard-interactive", await running);
            return;
        }

        RemoteProtocolException error = await Assert.ThrowsAsync<RemoteProtocolException>(() => running);
        Assert.Equal(limit, error.Limit);
        Assert.False(login.Next.WasAttached);
    }

    // The link has ended with the exception that the login ends with, and told the login so: the next layer was never attached.
    private static async Task<RemoteProtocolException> AssertBreachAsync(ScriptedLogin login, Task<string> running)
    {
        RemoteProtocolException error = await Assert.ThrowsAsync<RemoteProtocolException>(() => login.EndAsync(running));
        Assert.Same(error, await Record.ExceptionAsync(() => login.Link.Closed));
        Assert.Equal(login.Link.Endpoint, error.Endpoint);
        Assert.False(login.Next.WasAttached);
        return error;
    }
}
