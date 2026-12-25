using Darkraise.Remote;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Ssh.Authentication;

// The public types of a login as an application meets them, which can also make each of them for a test of its own.
public sealed class SshAuthenticationContractTests
{
    private static readonly RemoteEndpoint Host = new("example.org", 22);

    private static readonly SshCertificate UserCertificate = Certify(role: 1);
    private static readonly SshCertificate HostCertificate = Certify(role: 2);

    private static SshPublicKey Key => LoginKeys.SkEd25519.PublicKey;

    [Fact]
    public void A_method_has_the_name_that_the_protocol_gives_it()
    {
        using RemoteSecret password = RemoteSecret.FromText("p");
        (SshAuthenticationMethod Method, string Name)[] rows =
        [
            (new SshPasswordAuthentication(password), "password"),
            (new SshPasswordAuthentication((_, _) => ValueTask.FromResult<RemoteSecret?>(null)), "password"),
            (new SshPublicKeyAuthentication(LoginKeys.Ed25519), "publickey"),
            (new SshPublicKeyAuthentication(["id_ed25519"]), "publickey"),
            (new SshAgentAuthentication(), "publickey"),
            (
                new SshKeyboardInteractiveAuthentication((_, _) => ValueTask.FromResult<IReadOnlyList<RemoteSecret>?>(null)),
                "keyboard-interactive"
            ),
        ];
        foreach ((SshAuthenticationMethod method, string name) in rows)
        {
            Assert.Equal(name, method.Name);
        }
    }

    [Fact]
    public void A_wrong_argument_is_refused_by_its_name()
    {
        using RemoteSecret password = RemoteSecret.FromText("p");
        (string Name, Type Error, Func<object> Make)[] rows =
        [
            ("password", typeof(ArgumentNullException), () => new SshPasswordAuthentication((RemoteSecret)null!)),
            (
                "password",
                typeof(ArgumentNullException),
                () => new SshPasswordAuthentication((Func<SshPasswordRequest, CancellationToken, ValueTask<RemoteSecret?>>)null!)
            ),
            (
                "MaxAttempts",
                typeof(ArgumentOutOfRangeException),
                () => new SshPasswordAuthentication(password) { MaxAttempts = 0 }
            ),
            ("answer", typeof(ArgumentNullException), () => new SshKeyboardInteractiveAuthentication(null!)),
            (
                "MaxAttempts",
                typeof(ArgumentOutOfRangeException),
                () =>
                    new SshKeyboardInteractiveAuthentication((_, _) => ValueTask.FromResult<IReadOnlyList<RemoteSecret>?>(null))
                    {
                        MaxAttempts = 0,
                    }
            ),
            ("keys", typeof(ArgumentNullException), () => new SshPublicKeyAuthentication((IReadOnlyList<SshPrivateKey>)null!)),
            ("keys", typeof(ArgumentNullException), () => new SshPublicKeyAuthentication(LoginKeys.Ed25519, null!)),
            ("keyFiles", typeof(ArgumentNullException), () => new SshPublicKeyAuthentication((IReadOnlyList<string>)null!, null)),
            ("keyFiles", typeof(ArgumentNullException), () => new SshPublicKeyAuthentication(["id_ed25519", null!])),
            ("keyFiles", typeof(ArgumentException), () => new SshPublicKeyAuthentication(["id_ed25519", ""])),
            ("OnlyKeys", typeof(ArgumentNullException), () => new SshAgentAuthentication { OnlyKeys = [null!] }),
            ("Certificates", typeof(ArgumentNullException), () => new SshAgentAuthentication { Certificates = null! }),
            ("Certificates", typeof(ArgumentNullException), () => new SshAgentAuthentication { Certificates = [null!] }),
            (
                "Certificates",
                typeof(ArgumentException),
                () => new SshAgentAuthentication { Certificates = [UserCertificate, HostCertificate] }
            ),
            (
                "Certificates",
                typeof(ArgumentNullException),
                () => new SshPublicKeyAuthentication(LoginKeys.Ed25519) { Certificates = [null!] }
            ),
            (
                "Certificates",
                typeof(ArgumentException),
                () => new SshPublicKeyAuthentication(["id_ed25519"]) { Certificates = [UserCertificate, HostCertificate] }
            ),
            ("endpoint", typeof(ArgumentNullException), () => new SshSecurityKeyWait(null!, "user", Key, "", Task.CompletedTask)),
            ("userName", typeof(ArgumentNullException), () => new SshSecurityKeyWait(Host, null!, Key, "", Task.CompletedTask)),
            ("userName", typeof(ArgumentException), () => new SshSecurityKeyWait(Host, "", Key, "", Task.CompletedTask)),
            ("key", typeof(ArgumentNullException), () => new SshSecurityKeyWait(Host, "user", null!, "", Task.CompletedTask)),
            (
                "comment",
                typeof(ArgumentNullException),
                () => new SshSecurityKeyWait(Host, "user", Key, null!, Task.CompletedTask)
            ),
            ("completion", typeof(ArgumentNullException), () => new SshSecurityKeyWait(Host, "user", Key, "", null!)),
            ("Endpoint", typeof(ArgumentNullException), () => new SshPasswordRequest(null!, "user", 1)),
            ("UserName", typeof(ArgumentNullException), () => new SshPasswordRequest(Host, null!, 1)),
            ("UserName", typeof(ArgumentException), () => new SshPasswordRequest(Host, "", 1)),
            ("Attempt", typeof(ArgumentOutOfRangeException), () => new SshPasswordRequest(Host, "user", 0)),
            ("Attempt", typeof(ArgumentOutOfRangeException), () => new SshPasswordRequest(Host, "user", 1) with { Attempt = -1 }),
            ("endpoint", typeof(ArgumentNullException), () => new SshPasswordChangeRequest(null!, "user", 1, "")),
            ("userName", typeof(ArgumentException), () => new SshPasswordChangeRequest(Host, "", 1, "")),
            ("attempt", typeof(ArgumentOutOfRangeException), () => new SshPasswordChangeRequest(Host, "user", 0, "")),
            ("prompt", typeof(ArgumentNullException), () => new SshPasswordChangeRequest(Host, "user", 1, null!)),
            ("text", typeof(ArgumentNullException), () => new SshInteractivePrompt(null!, true)),
            ("endpoint", typeof(ArgumentNullException), () => new SshInteractiveRequest(null!, "user", 1, "", "", [])),
            ("userName", typeof(ArgumentException), () => new SshInteractiveRequest(Host, "", 1, "", "", [])),
            ("attempt", typeof(ArgumentOutOfRangeException), () => new SshInteractiveRequest(Host, "user", 0, "", "", [])),
            ("name", typeof(ArgumentNullException), () => new SshInteractiveRequest(Host, "user", 1, null!, "", [])),
            ("instruction", typeof(ArgumentNullException), () => new SshInteractiveRequest(Host, "user", 1, "", null!, [])),
            ("prompts", typeof(ArgumentNullException), () => new SshInteractiveRequest(Host, "user", 1, "", "", null!)),
            ("prompts", typeof(ArgumentNullException), () => new SshInteractiveRequest(Host, "user", 1, "", "", [null!])),
            (
                "Method",
                typeof(ArgumentNullException),
                () => new SshAuthenticationAttempt(null!, null, SshAuthenticationOutcome.Refused)
            ),
            ("Method", typeof(ArgumentException), () => new SshAuthenticationAttempt("", null, SshAuthenticationOutcome.Refused)),
            (
                "Outcome",
                typeof(ArgumentOutOfRangeException),
                () => new SshAuthenticationAttempt("password", null, (SshAuthenticationOutcome)5)
            ),
        ];
        List<string> wrong = [];
        for (int i = 0; i < rows.Length; i++)
        {
            (string name, Type type, Func<object> make) = rows[i];
            Exception? error = Record.Exception(make);
            if (error?.GetType() != type || (error as ArgumentException)?.ParamName != name)
            {
                wrong.Add($"row {i}, {name}: {error}");
            }
        }

        Assert.Empty(wrong);
    }

    [Fact]
    public void What_is_not_set_has_the_documented_default()
    {
        using RemoteSecret password = RemoteSecret.FromText("p");
        var byPassword = new SshPasswordAuthentication(password);

        Assert.Equal(3, byPassword.MaxAttempts);
        Assert.Null(byPassword.ChangePassword);
        Assert.Equal(
            3,
            new SshKeyboardInteractiveAuthentication(
                (_, _) => ValueTask.FromResult<IReadOnlyList<RemoteSecret>?>(null)
            ).MaxAttempts
        );
        Assert.Null(new SshAgentAuthentication().OnlyKeys);
        Assert.Empty(new SshAgentAuthentication().Certificates);
        Assert.Null(new SshAgentAuthentication().SecurityKeyWait);

        // None is not the same as an empty list here: it looks for a file beside each key file.
        Assert.Null(new SshPublicKeyAuthentication(["id_ed25519"]).Certificates);
        var attempt = new SshAuthenticationAttempt("password", null, SshAuthenticationOutcome.NotTried);
        Assert.Null(attempt.WhyNotTried);
        Assert.Null(attempt.CertificateId);
    }

    // A value that nobody set must not say that a login was good, and an application may have stored the numbers.
    [Fact]
    public void The_outcomes_keep_their_numbers()
    {
        SshAuthenticationOutcome[] outcomes =
        [
            SshAuthenticationOutcome.NotTried,
            SshAuthenticationOutcome.Refused,
            SshAuthenticationOutcome.PartiallyAccepted,
            SshAuthenticationOutcome.Accepted,
            SshAuthenticationOutcome.NotSigned,
        ];

        Assert.Equal([0, 1, 2, 3, 4], outcomes.Select(outcome => (int)outcome));
    }

    [Fact]
    public void A_wait_for_a_security_key_says_what_it_was_made_with()
    {
        var completion = new TaskCompletionSource();

        var wait = new SshSecurityKeyWait(Host, "user", Key, "a comment", completion.Task);

        Assert.Same(Host, wait.Endpoint);
        Assert.Equal("user", wait.UserName);
        Assert.Same(Key, wait.Key);
        Assert.Equal("a comment", wait.Comment);
        Assert.Same(completion.Task, wait.Completion);
    }

    [Fact]
    public void A_list_that_is_passed_in_is_copied()
    {
        List<SshInteractivePrompt> prompts = [new("one", true)];
        var request = new SshInteractiveRequest(Host, "user", 1, "", "", prompts);
        prompts.Clear();
        Assert.Equal("one", Assert.Single(request.Prompts).Text);

        List<SshPublicKey> keys = [LoginKeys.Ed25519.PublicKey];
        var agent = new SshAgentAuthentication { OnlyKeys = keys };
        keys.Clear();
        Assert.Equal(LoginKeys.Ed25519.PublicKey, Assert.Single(agent.OnlyKeys!));

        List<SshCertificate> certificates = [UserCertificate];
        var agentWithCertificate = new SshAgentAuthentication { Certificates = certificates };
        var fileWithCertificate = new SshPublicKeyAuthentication(["id_ed25519"]) { Certificates = certificates };
        certificates.Clear();
        Assert.Same(UserCertificate, Assert.Single(agentWithCertificate.Certificates));
        Assert.Same(UserCertificate, Assert.Single(fileWithCertificate.Certificates!));

        List<SshAuthenticationAttempt> attempts = [new("password", null, SshAuthenticationOutcome.Refused)];
        List<string> methods = ["password"];
        var error = new SshAuthenticationException("no", attempts, methods, Host);
        attempts.Clear();
        methods.Clear();
        Assert.Single(error.Attempts);
        Assert.Equal("password", Assert.Single(error.AcceptedMethods));
    }

    // A record prints its members, and a line of a log is made of that soon enough.
    [Fact]
    public void The_servers_words_are_not_in_the_text_of_a_request()
    {
        const string words = "\u001b]0;evil\u0007";
        object[] requests =
        [
            new SshPasswordChangeRequest(Host, "user", 1, words),
            new SshInteractivePrompt(words, true),
            new SshInteractiveRequest(Host, "user", 1, words, words, [new(words, true)]),
        ];

        Assert.All(requests, request => Assert.DoesNotContain("evil", request.ToString(), StringComparison.Ordinal));
    }

    private static SshCertificate Certify(uint role) =>
        new CertificateBuilder(LoginKeys.Ed25519.PublicKey, LoginKeys.Other) { Role = role }.Certificate();
}
