using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Sample;
using Darkraise.Remote.Sftp;
using Darkraise.Remote.Sftp.Protocol;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.KnownHosts;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Sample;

// The scenarios of darkraise-remote-sample against the scripted server on a loopback port. No two of these tests run at once: some
// look at the temporary folders that others make.
public sealed class ScenariosTests
{
    private const int Limit = 30_000;

    private const string ServerDirectory = "/tmp/darkraise-remote-sample-";

    private static readonly string[] Names =
    [
        "known-host",
        "new-host",
        "refused-host-key",
        "password",
        "keyboard-interactive",
        "agent",
        "command",
        "shell",
        "sftp",
        "forward",
        "jump",
    ];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static string[] Folders => Directory.GetDirectories(Path.GetTempPath(), "darkraise-remote-sample-*");

    // A server that wrote the text could otherwise add a line to the report or drive the terminal.
    [Fact]
    public void ScenarioFailure_ShowsOneLineOfWhatWasRead()
    {
        var forged = new ScenarioFailure("output", "out\n", "\u001B[2Jok known-host\r\nok new-host\u2028\u0085");
        var longer = new ScenarioFailure("output", "", new string('x', 201));

        Assert.Equal(@"output: expected ""out\n"", read ""\u001B[2Jok known-host\r\nok new-host\u2028\u0085""", forged.Message);
        Assert.Equal($"output: expected \"\", read \"{new string('x', 200)}\u2026(+1 chars)\"", longer.Message);
    }

    [Theory]
    [InlineData("password")]
    [InlineData("keyboard-interactive")]
    public async Task Scenario_WithoutAPassword_IsSkippedBeforeItConnects(string name)
    {
        // Nothing listens on port 1, and there is no such file.
        var server = new RemoteEndpoint("127.0.0.1", 1);
        var scenarios = new Scenarios(new SampleArguments(server, "u", "no-key", "no-hosts", server), password: null);
        (_, Func<CancellationToken, Task> runAsync) = Assert.Single(scenarios.All, scenario => scenario.Name == name);

        ScenarioSkipped skipped = await Assert.ThrowsAsync<ScenarioSkipped>(() =>
            runAsync(TestContext.Current.CancellationToken)
        );

        Assert.Equal("no password in DARKRAISE_REMOTE_SAMPLE_PASSWORD", skipped.Message);
    }

    [Fact(Timeout = Limit)]
    public async Task Every_scenario_goes_through()
    {
        string[] before = Folders;
        await using var server = new SampleServer();

        (int code, string[] lines) = await CheckAsync(await server.ScenariosAsync());

        Assert.Equal([.. Names.Select(static name => $"ok {name}"), "11 scenarios passed"], lines);
        Assert.Equal(0, code);
        Assert.DoesNotContain(server.Files.Paths, IsOfSample);
        Assert.Equal(before, Folders);
    }

    // A changed key is what an attack looks like, and a host with a problem should have shown a certificate.
    [Fact]
    public async Task The_question_about_a_host_is_answered_for_a_new_one_alone()
    {
        var context = new HostKeyContext(new RemoteEndpoint("peer.test", 22), PeerKeys.Ed25519Host.PublicKey);
        var unknown = new HostKeyPrompt(context, HostKeyStatus.Unknown, []);
        var question = new UnknownHostPrompt(HostKeyAnswer.AcceptAndRemember);

        Assert.Equal(HostKeyAnswer.AcceptAndRemember, await question.AskAsync(unknown, Token));
        Assert.Equal(
            HostKeyAnswer.Reject,
            await question.AskAsync(new HostKeyPrompt(context, HostKeyStatus.Changed, [PeerKeys.RsaHost.PublicKey]), Token)
        );
        foreach (HostCertificateProblem problem in Enum.GetValues<HostCertificateProblem>())
        {
            if (problem != HostCertificateProblem.None)
            {
                HostKeyAnswer answer = await question.AskAsync(unknown with { CertificateProblem = problem }, Token);
                Assert.Equal(HostKeyAnswer.Reject, answer);
            }
        }
    }

    // The server writes the prompts, so it could have the password shown, or in place of anything else.
    [Theory(Timeout = Limit)]
    [InlineData("one with an echo", 0)]
    [InlineData("two at once", 0)]
    [InlineData("a code behind the password", 1)]
    public async Task The_password_answers_one_hidden_prompt_and_no_other(string asked, int answers)
    {
        await using var server = new SampleServer
        {
            Methods = ["keyboard-interactive"],
            Code = asked == "a code behind the password" ? "731" : null,
            Outgoing = payload =>
                payload.Span[0] != SshMessage.UserAuthReply60 ? [payload]
                : asked == "one with an echo" ? [Request(("Password: ", true))]
                : asked == "two at once" ? [Request(("Password: ", false), ("Password again: ", false))]
                : [payload],
        };

        ScenarioSkipped skipped = await Assert.ThrowsAsync<ScenarioSkipped>(async () =>
            await RunAsync(await server.ScenariosAsync(), "keyboard-interactive")
        );

        Assert.Equal("the server asks for something else than one hidden answer", skipped.Message);
        Assert.Equal(Enumerable.Repeat("password", answers), await server.AnswersAsync());
    }

    [Theory(Timeout = Limit)]
    [InlineData("keyboard-interactive", "the server asks no question")]
    [InlineData("publickey", "the server has no login by keyboard-interactive")]
    public async Task A_server_that_asks_nothing_gets_no_password(string method, string reason)
    {
        // The first server refuses the user before it asks anything.
        await using var server = new SampleServer
        {
            Methods = [method],
            Outgoing = payload => payload.Span[0] == SshMessage.UserAuthReply60 ? [Refusal(method)] : [payload],
        };

        ScenarioSkipped skipped = await Assert.ThrowsAsync<ScenarioSkipped>(async () =>
            await RunAsync(await server.ScenariosAsync(), "keyboard-interactive")
        );

        Assert.Equal(reason, skipped.Message);
        Assert.Empty(await server.AnswersAsync());
    }

    [Fact(Timeout = Limit)]
    public async Task A_refused_password_is_sent_by_no_other_method()
    {
        await using var server = new SampleServer();

        (int code, string[] lines) = await CheckAsync(await server.ScenariosAsync(password: "wrong"));

        Assert.Equal(1, code);
        Assert.StartsWith("FAIL password: SshAuthenticationException: ", lines[3]);
        Assert.Equal("skip keyboard-interactive: the server has refused the password", lines[4]);
        Assert.Equal("1 scenarios failed", lines[^1]);
        Assert.Empty(await server.AnswersAsync());
    }

    [Fact(Timeout = Limit)]
    public async Task A_cancel_within_sftp_leaves_nothing_on_the_server()
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);
        await using var server = new SampleServer { Script = request => CancelAtWrite(request, cancel) };

        (int code, string[] lines) = await CheckAsync(await server.ScenariosAsync(), cancel.Token);

        Assert.Equal(1, code);
        Assert.Equal(["ok shell", "FAIL sftp: it was cancelled", "cancelled"], lines[^3..]);
        Assert.Contains(server.Seen, static path => IsOfSample(path));
        Assert.DoesNotContain(server.Files.Paths, IsOfSample);
    }

    [Fact(Timeout = Limit)]
    public async Task What_the_server_does_not_remove_after_a_cancel_is_named()
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);
        await using var server = new SampleServer
        {
            Script = request =>
                request.Type == SftpMessageType.RmDir
                    ? new SftpPeerAnswer(SftpPeerMessages.Status(request.Id, SftpError.PermissionDenied))
                    : CancelAtWrite(request, cancel),
        };

        (int code, string[] lines) = await CheckAsync(await server.ScenariosAsync(), cancel.Token);

        Assert.Equal(1, code);
        string left = Assert.Single(server.Files.Paths, IsOfSample);
        Assert.Equal(["FAIL sftp: it was cancelled", $"left behind: {left} on the server", "cancelled"], lines[^3..]);
    }

    [Fact(Timeout = Limit)]
    public async Task A_cancel_within_a_scenario_with_a_folder_leaves_none_here()
    {
        string[] before = Folders;
        string[] during = [];
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);
        await using var server = new SampleServer
        {
            // The second connection is the first one of new-host, which has made its folder by then.
            Accepted = count =>
            {
                if (count == 2)
                {
                    during = Folders;
                    cancel.Cancel();
                }
            },
        };

        (int code, string[] lines) = await CheckAsync(await server.ScenariosAsync(), cancel.Token);

        Assert.Equal(1, code);
        Assert.Equal(["ok known-host", "FAIL new-host: it was cancelled", "cancelled"], lines);
        Assert.Single(during.Except(before));
        Assert.Equal(before, Folders);
    }

    [Fact(Timeout = Limit)]
    public async Task A_folder_that_cannot_be_removed_is_named()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows keeps a file that is open.");
        string[] before = Folders;
        FileStream? open = null;
        await using var server = new SampleServer
        {
            Accepted = count =>
            {
                if (count == 2)
                {
                    open = File.Create(Path.Combine(Assert.Single(Folders.Except(before)), "open"));
                }
            },
        };
        try
        {
            (int code, string[] lines) = await CheckAsync(await server.ScenariosAsync());

            Assert.Equal(0, code);
            string folder = Assert.Single(Folders.Except(before));
            Assert.Equal(["ok new-host", $"left behind: {folder} on this machine", "ok refused-host-key"], lines[1..4]);
        }
        finally
        {
            open?.Dispose();
            foreach (string folder in Folders.Except(before))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }

    [Fact(Timeout = Limit)]
    public async Task An_upload_that_fails_half_way_leaves_nothing_on_the_server()
    {
        await using var server = new SampleServer
        {
            Script = request =>
                request is { Type: SftpMessageType.Write, Offset: > 0 }
                    ? new SftpPeerAnswer(SftpPeerMessages.Status(request.Id, SftpError.Failure, "disk full"))
                    : null,
        };

        SftpException failure = await Assert.ThrowsAsync<SftpException>(async () =>
            await RunAsync(await server.ScenariosAsync(), "sftp")
        );

        Assert.Equal(SftpError.Failure, failure.Reason);
        Assert.Contains(server.Seen, static path => IsOfSample(path));
        Assert.DoesNotContain(server.Files.Paths, IsOfSample);
    }

    private static bool IsOfSample(string path) => path.StartsWith(ServerDirectory, StringComparison.Ordinal);

    private static SftpPeerAnswer? CancelAtWrite(SftpPeerRequest request, CancellationTokenSource cancel)
    {
        if (request.Type == SftpMessageType.Write)
        {
            cancel.Cancel();
        }

        return null;
    }

    private static Task RunAsync(Scenarios scenarios, string name) =>
        Assert.Single(scenarios.All, scenario => scenario.Name == name).RunAsync(Token);

    private static async Task<(int Code, string[] Lines)> CheckAsync(Scenarios scenarios, CancellationToken? cancel = null)
    {
        using var output = new StringWriter { NewLine = "\n" };
        int code = await Check.RunAsync(scenarios, output, cancel ?? Token);
        return (code, output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries));
    }

    // USERAUTH_INFO_REQUEST (RFC 4256 section 3.2).
    private static byte[] Request(params (string Text, bool Echo)[] prompts)
    {
        using var request = new WireBuffer();
        request.WriteByte(SshMessage.UserAuthReply60);
        request.WriteText("");
        request.WriteText("");
        request.WriteText("");
        request.WriteUInt32((uint)prompts.Length);
        foreach ((string text, bool echo) in prompts)
        {
            request.WriteText(text);
            request.WriteBoolean(echo);
        }

        return request.Span.ToArray();
    }

    private static byte[] Refusal(string method)
    {
        using var refusal = new WireBuffer();
        refusal.WriteByte(SshMessage.UserAuthFailure);
        refusal.WriteText(method);
        refusal.WriteBoolean(false);
        return refusal.Span.ToArray();
    }
}
